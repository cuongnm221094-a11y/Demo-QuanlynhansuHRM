using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using BaoLai.Client;
using Xunit;

namespace ServerTests;

public class AiAssistantTests
{
    sealed class StubHandler(Func<HttpRequestMessage, string?, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }
        public int CallCount { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            LastRequest = request;
            LastBody = request.Content != null ? await request.Content.ReadAsStringAsync(cancellationToken) : null;
            return responder(request, LastBody);
        }
    }

    static HttpResponseMessage JsonResponse(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    static HttpResponseMessage SseResponse(string ssePayload) =>
        new(HttpStatusCode.OK) { Content = new StringContent(ssePayload, Encoding.UTF8, "text/event-stream") };

    [Fact]
    public async Task Gemini_UsesHeaderAuth_FastThinkingConfig_MapsModelRole_AndFiltersThoughtParts()
    {
        var handler = new StubHandler((_, _) => JsonResponse("""
        {
          "candidates": [{
            "content": {
              "parts": [
                { "text": "internal chain of thought", "thought": true },
                { "text": "Xin chào từ Gemini!" }
              ]
            },
            "finishReason": "STOP"
          }]
        }
        """));
        using var ai = new AiAssistantService(new HttpClient(handler));
        var cfg = new AiProviderConfig(AiProvider.Gemini, "gemini-3.8-flash", "AIza-test-secret-key", "https://generativelanguage.googleapis.com/v1beta", FastMode: true);
        var reply = await ai.SendChatAsync(cfg, "Hệ thống HRM", [
            new AiChatMessage("user", "Xin chào", DateTime.UtcNow),
            new AiChatMessage("assistant", "Chào bạn", DateTime.UtcNow),
            new AiChatMessage("user", "Tóm tắt nhân sự", DateTime.UtcNow)
        ]);

        Assert.Equal("Xin chào từ Gemini!", reply.Text);
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models/gemini-3.8-flash:generateContent", handler.LastRequest!.RequestUri!.ToString());
        Assert.DoesNotContain("AIza-test-secret-key", handler.LastRequest.RequestUri.ToString());
        Assert.Equal("AIza-test-secret-key", handler.LastRequest.Headers.GetValues("x-goog-api-key").Single());

        var sent = JsonNode.Parse(handler.LastBody!)!.AsObject();
        Assert.Equal("Hệ thống HRM", sent["systemInstruction"]!["parts"]![0]!["text"]!.ToString());
        Assert.Equal("low", sent["generationConfig"]!["thinkingConfig"]!["thinkingLevel"]!.ToString());
        var contents = sent["contents"]!.AsArray();
        Assert.Equal(3, contents.Count);
        Assert.Equal("model", contents[1]!["role"]!.ToString());

        // Verify per-model thinkingConfig rules
        Assert.Equal("minimal", AiAssistantService.BuildGeminiThinkingConfig("gemini-3.5-flash-lite", true)!["thinkingLevel"]!.ToString());
        Assert.Equal("low", AiAssistantService.BuildGeminiThinkingConfig("gemini-4-hydrogen", true)!["thinkingLevel"]!.ToString());
        Assert.Equal(0, AiAssistantService.BuildGeminiThinkingConfig("gemini-2.5-flash", true)!["thinkingBudget"]!.GetValue<int>());
        Assert.Null(AiAssistantService.BuildGeminiThinkingConfig("gemini-3.5-flash-lite", false));
    }

    [Fact]
    public async Task Gemini_StreamAndThinkingFallback_WorkCleanly()
    {
        var handler = new StubHandler((_, body) =>
        {
            if (body != null && body.Contains("thinkingConfig", StringComparison.Ordinal))
                return JsonResponse("""{"error":{"message":"thinkingConfig is not supported by this model"}}""", HttpStatusCode.BadRequest);
            return SseResponse(
                "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"hidden\",\"thought\":true}]}}]}\n\n" +
                "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"Chào \"}]}}]}\n\n" +
                "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"bạn!\"}]}}]}\n\n");
        });

        using var ai = new AiAssistantService(new HttpClient(handler));
        var cfg = new AiProviderConfig(AiProvider.Gemini, "gemini-3.5-flash-lite", "AIza-stream-key", "https://generativelanguage.googleapis.com/v1beta", FastMode: true);
        var chunks = new List<string>();
        var reply = await ai.SendChatStreamAsync(cfg, "System", [new AiChatMessage("user", "Xin chào", DateTime.UtcNow)], c => chunks.Add(c));

        Assert.Equal(2, handler.CallCount); // 1st rejected thinkingConfig -> auto-retried cleanly without it
        Assert.Contains(":streamGenerateContent?alt=sse", handler.LastRequest!.RequestUri!.ToString());
        Assert.Equal(["Chào ", "bạn!"], chunks);
        Assert.Equal("Chào bạn!", reply.Text);
    }

    [Fact]
    public async Task Groq_FirstClassProvider_StreamsSseAndFiltersAudioModels()
    {
        var handler = new StubHandler((req, _) =>
        {
            if (req.RequestUri!.ToString().EndsWith("/models", StringComparison.Ordinal))
            {
                return JsonResponse("""
                {
                  "data": [
                    { "id": "openai/gpt-oss-20b" },
                    { "id": "whisper-large-v3" },
                    { "id": "qwen/qwen3.8-27b" },
                    { "id": "gpt-oss-safeguard-20b" }
                  ]
                }
                """);
            }
            return SseResponse(
                "data: {\"choices\":[{\"delta\":{\"content\":\"Siêu \"}}]}\n\n" +
                "data: {\"choices\":[{\"delta\":{\"content\":\"nhanh!\"}}]}\n\n" +
                "data: [DONE]\n\n");
        });

        using var ai = new AiAssistantService(new HttpClient(handler));
        var info = AiAssistantService.GetInfo(AiProvider.Groq);
        Assert.Equal("https://api.groq.com/openai/v1", info.DefaultBaseUrl);
        Assert.Equal("openai/gpt-oss-20b", info.DefaultModel);

        var cfg = new AiProviderConfig(AiProvider.Groq, info.DefaultModel, "gsk-secret-key", info.DefaultBaseUrl);
        var models = await ai.ListModelsAsync(cfg);
        Assert.Equal(["openai/gpt-oss-20b", "qwen/qwen3.8-27b"], models);

        var chunks = new List<string>();
        var reply = await ai.SendChatStreamAsync(cfg, "System", [new AiChatMessage("user", "Test", DateTime.UtcNow)], c => chunks.Add(c));
        Assert.Equal(["Siêu ", "nhanh!"], chunks);
        Assert.Equal("Siêu nhanh!", reply.Text);
        Assert.Equal("Bearer", handler.LastRequest!.Headers.Authorization!.Scheme);
        Assert.Equal("gsk-secret-key", handler.LastRequest.Headers.Authorization.Parameter);
    }

    [Fact]
    public async Task OpenAi_UsesBearerAuth_OmitsTemperature_AndParsesReply()
    {
        var handler = new StubHandler((_, _) => JsonResponse("""
        {
          "choices": [{
            "message": { "role": "assistant", "content": "Phản hồi từ OpenAI GPT." }
          }]
        }
        """));
        using var ai = new AiAssistantService(new HttpClient(handler));
        var cfg = new AiProviderConfig(AiProvider.OpenAI, "gpt-6-luna", "sk-openai-secret", "https://api.openai.com/v1");
        var reply = await ai.SendChatAsync(cfg, "System HRM", [new AiChatMessage("user", "Soạn JD", DateTime.UtcNow)]);

        Assert.Equal("Phản hồi từ OpenAI GPT.", reply.Text);
        Assert.Equal("https://api.openai.com/v1/chat/completions", handler.LastRequest!.RequestUri!.ToString());
        Assert.Equal("Bearer", handler.LastRequest.Headers.Authorization!.Scheme);
        Assert.Equal("sk-openai-secret", handler.LastRequest.Headers.Authorization.Parameter);

        var sent = JsonNode.Parse(handler.LastBody!)!.AsObject();
        Assert.Equal("gpt-6-luna", sent["model"]!.ToString());
        Assert.Null(sent["temperature"]);
        Assert.Equal("system", sent["messages"]![0]!["role"]!.ToString());
        Assert.Equal("user", sent["messages"]![1]!["role"]!.ToString());
    }

    [Fact]
    public async Task Claude_Uses2026ApiVersion_OmitsSamplingParams_StreamsTextDeltas_AndNormalizesAlternation()
    {
        var handler = new StubHandler((_, body) =>
        {
            if (body != null && body.Contains("\"stream\":true", StringComparison.Ordinal))
            {
                return SseResponse(
                    "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"delta\":{\"type\":\"thinking_delta\",\"thinking\":\"secret\"}}\n\n" +
                    "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"delta\":{\"type\":\"text_delta\",\"text\":\"Xin chào \"}}\n\n" +
                    "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"delta\":{\"type\":\"text_delta\",\"text\":\"Claude!\"}}\n\n");
            }
            return JsonResponse("""
            {
              "content": [
                { "type": "thinking", "thinking": "hidden" },
                { "type": "text", "text": "Phản hồi từ Claude 5.5." }
              ]
            }
            """);
        });
        using var ai = new AiAssistantService(new HttpClient(handler));
        var cfg = new AiProviderConfig(AiProvider.Claude, "claude-haiku-5-5", "sk-ant-secret", "https://api.anthropic.com");
        var reply = await ai.SendChatAsync(cfg, "System HRM", [
            new AiChatMessage("assistant", "Leading assistant message should be dropped", DateTime.UtcNow),
            new AiChatMessage("user", "Câu 1", DateTime.UtcNow),
            new AiChatMessage("user", "Câu 2", DateTime.UtcNow)
        ]);

        Assert.Equal("Phản hồi từ Claude 5.5.", reply.Text);
        Assert.Equal("https://api.anthropic.com/v1/messages", handler.LastRequest!.RequestUri!.ToString());
        Assert.Equal("sk-ant-secret", handler.LastRequest.Headers.GetValues("x-api-key").Single());
        Assert.Equal(AiAssistantService.AnthropicApiVersion, handler.LastRequest.Headers.GetValues("anthropic-version").Single());

        var sent = JsonNode.Parse(handler.LastBody!)!.AsObject();
        Assert.Null(sent["temperature"]);
        Assert.Null(sent["top_p"]);
        Assert.Null(sent["top_k"]);
        Assert.Equal("System HRM", sent["system"]!.ToString());
        var messages = sent["messages"]!.AsArray();
        Assert.Single(messages);
        Assert.Equal("user", messages[0]!["role"]!.ToString());
        Assert.Contains("Câu 1", messages[0]!["content"]!.ToString());
        Assert.Contains("Câu 2", messages[0]!["content"]!.ToString());

        var streamChunks = new List<string>();
        var streamed = await ai.SendChatStreamAsync(cfg, "System HRM", [new AiChatMessage("user", "Chào", DateTime.UtcNow)], c => streamChunks.Add(c));
        Assert.Equal(["Xin chào ", "Claude!"], streamChunks);
        Assert.Equal("Xin chào Claude!", streamed.Text);
    }

    [Fact]
    public async Task CustomOllamaLocal_WorksWithoutApiKey_WhileRemoteHttpOrMissingKeyIsBlocked()
    {
        var handler = new StubHandler((_, _) => JsonResponse("""{"choices":[{"message":{"content":"Xin chào từ Ollama cục bộ!"}}]}"""));
        using var ai = new AiAssistantService(new HttpClient(handler));

        var localCfg = new AiProviderConfig(AiProvider.Custom, "qwen2.5:7b", "", "http://localhost:11434/v1");
        var reply = await ai.SendChatAsync(localCfg, "System", [new AiChatMessage("user", "Chào", DateTime.UtcNow)]);
        Assert.Equal("Xin chào từ Ollama cục bộ!", reply.Text);
        Assert.Null(handler.LastRequest!.Headers.Authorization);

        var remoteHttpCfg = new AiProviderConfig(AiProvider.Custom, "llama3", "key", "http://example.com/v1");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ai.SendChatAsync(remoteHttpCfg, "System", [new AiChatMessage("user", "Chào", DateTime.UtcNow)]));

        var remoteNoKeyCfg = new AiProviderConfig(AiProvider.Custom, "google/gemini-2.0-flash-exp:free", "", "https://openrouter.ai/api/v1");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ai.SendChatAsync(remoteNoKeyCfg, "System", [new AiChatMessage("user", "Chào", DateTime.UtcNow)]));
    }

    [Fact]
    public async Task ListModels_ErrorRedaction_AndMarkdownStrip_WorkCleanly()
    {
        var handler = new StubHandler((req, _) =>
        {
            if (req.RequestUri!.ToString().EndsWith("/models", StringComparison.Ordinal))
            {
                return JsonResponse("""
                {
                  "models": [
                    { "name": "models/gemini-3.8-flash", "supportedGenerationMethods": ["generateContent"] },
                    { "name": "models/text-embedding-004", "supportedGenerationMethods": ["embedContent"] },
                    { "name": "models/gemini-3.5-flash-lite", "supportedGenerationMethods": ["generateContent"] }
                  ]
                }
                """);
            }
            return JsonResponse("""{"error":{"message":"Quota exceeded for key AIza-SUPER-SECRET"}}""", HttpStatusCode.TooManyRequests);
        });

        using var ai = new AiAssistantService(new HttpClient(handler));
        var cfg = new AiProviderConfig(AiProvider.Gemini, "gemini-3.5-flash-lite", "AIza-SUPER-SECRET", "https://generativelanguage.googleapis.com/v1beta");
        var models = await ai.ListModelsAsync(cfg);
        Assert.Equal(["gemini-3.5-flash-lite", "gemini-3.8-flash"], models);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            ai.SendChatAsync(cfg, "System", [new AiChatMessage("user", "Test", DateTime.UtcNow)]));
        Assert.Contains("429", ex.Message);
        Assert.DoesNotContain("AIza-SUPER-SECRET", ex.Message);

        var cleaned = AiAssistantService.StripMarkdownForCopy("# BẢN MÔ TẢ\n---\n### THÔNG TIN\n* **Vị trí:** Nhân viên `B2B`");
        Assert.DoesNotContain("###", cleaned);
        Assert.DoesNotContain("**", cleaned);
        Assert.Contains("BẢN MÔ TẢ", cleaned);
        Assert.Contains("• Vị trí: Nhân viên B2B", cleaned);
    }

    [Fact]
    public void BuildSystemPrompt_EnforcesRbacAndRedactsAllSensitivePii()
    {
        var dashboard = new JsonObject
        {
            ["active"] = 12,
            ["probation"] = 2,
            ["leave"] = 1,
            ["hiredThisMonth"] = 3,
            ["leftThisMonth"] = 1,
            ["turnoverRate"] = 7.1m,
            ["totalPayroll"] = 350_000_000m,
            ["totalEmployerCost"] = 425_250_000m,
            ["averageProfileCompleteness"] = 88,
            ["candidateCount"] = 5,
            ["activeAssetsCount"] = 9,
            ["pendingLeaveCount"] = 2,
            ["pendingOvertimeCount"] = 1,
            ["pendingAdvanceCount"] = 1,
            ["departments"] = new JsonArray { new JsonObject { ["name"] = "Kỹ thuật", ["count"] = 8 } },
            ["payrollByDepartment"] = new JsonArray { new JsonObject { ["name"] = "Kỹ thuật", ["total"] = 240_000_000m } },
            ["tasks"] = new JsonArray { new JsonObject { ["category"] = "Sắp hết hạn", ["title"] = "HĐLĐ sắp hết hạn", ["employeeName"] = "NV001 — Nguyễn Văn A", ["date"] = "2026-12-30" } }
        };

        var employees = new List<JsonObject>
        {
            new()
            {
                ["code"] = "NV001",
                ["name"] = "Nguyễn Văn A",
                ["department"] = "Kỹ thuật",
                ["position"] = "Kỹ sư",
                ["status"] = "Đang làm",
                ["joinDate"] = "2024-01-15",
                ["annualLeaveRemaining"] = "10",
                ["latestReviewRating"] = "Xuất sắc",
                ["profileCompleteness"] = "94",
                ["idNumber"] = "001094012345",
                ["bankAccount"] = "19001234567890",
                ["taxCode"] = "8012345678",
                ["socialInsuranceNo"] = "0123456789",
                ["phone"] = "0987654321",
                ["email"] = "secret.nv001@company.vn",
                ["address"] = "123 Pho Hue, Ha Noi"
            }
        };

        var adminPrompt = AiAssistantService.BuildSystemPrompt("Công ty ABC", "admin", "cuong", true, dashboard, employees, "Tổng quan điều hành");
        Assert.Contains("Công ty ABC", adminPrompt);
        Assert.Contains("350.000.000", adminPrompt);
        Assert.Contains("HĐLĐ sắp hết hạn", adminPrompt);
        Assert.Contains("NV001 - Nguyễn Văn A", adminPrompt);
        Assert.Contains("Xuất sắc", adminPrompt);
        foreach (var forbiddenPii in new[] { "001094012345", "19001234567890", "8012345678", "0123456789", "0987654321", "secret.nv001@company.vn", "123 Pho Hue" })
            Assert.DoesNotContain(forbiddenPii, adminPrompt);

        var viewerPrompt = AiAssistantService.BuildSystemPrompt("Công ty ABC", "viewer", "xem", true, dashboard, employees, "Hồ sơ nhân sự");
        Assert.Contains("NV001 - Nguyễn Văn A", viewerPrompt);
        Assert.Contains("Kỹ thuật: 8 NV", viewerPrompt);
        Assert.DoesNotContain("350.000.000", viewerPrompt);
        Assert.DoesNotContain("425.250.000", viewerPrompt);
        Assert.DoesNotContain("HĐLĐ sắp hết hạn", viewerPrompt);
        Assert.DoesNotContain("Xuất sắc", viewerPrompt);
        foreach (var forbiddenPii in new[] { "001094012345", "19001234567890", "8012345678", "0123456789", "0987654321", "secret.nv001@company.vn" })
            Assert.DoesNotContain(forbiddenPii, viewerPrompt);

        var generalOnlyPrompt = AiAssistantService.BuildSystemPrompt("Công ty ABC", "admin", "cuong", false, dashboard, employees);
        Assert.DoesNotContain("Nguyễn Văn A", generalOnlyPrompt);
        Assert.DoesNotContain("350.000.000", generalOnlyPrompt);
        Assert.Contains("KHÔNG ĐÍNH KÈM DỮ LIỆU CÔNG TY", generalOnlyPrompt);
    }
}
