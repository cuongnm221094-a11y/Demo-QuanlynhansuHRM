using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BaoLai.Client;

public enum AiProvider
{
    Gemini,
    Groq,
    OpenAI,
    Claude,
    Custom
}

public sealed record AiChatMessage(string Role, string Content, DateTime Timestamp);

public sealed record AiProviderInfo(
    AiProvider Provider,
    string DisplayName,
    string ShortName,
    string DefaultBaseUrl,
    string DefaultModel,
    string[] PresetModels,
    string PortalUrl,
    string PortalLabel,
    string PricingNote,
    bool RequiresApiKey);

public sealed record AiProviderConfig(
    AiProvider Provider,
    string Model,
    string ApiKey,
    string BaseUrl,
    bool IncludeHrmContext = true,
    bool FastMode = true);

public sealed record AiReply(string Text, string Model, AiProvider Provider, TimeSpan Elapsed);

/// <summary>
/// Cross-platform multi-provider AI chatbot client supporting Google Gemini (Free Tier + fast thinkingConfig),
/// Groq (Free Tier · ultra-fast 1-2s LPU), OpenAI (ChatGPT), Anthropic (Claude), and custom OpenAI-compatible
/// endpoints (Ollama / OpenRouter), with real-time SSE streaming, strict HRM RBAC, and PII redaction.
/// </summary>
public sealed class AiAssistantService : IDisposable
{
    public const string AnthropicApiVersion = "2026-10-21";
    const int MaxHistoryMessages = 20;
    const int MaxEmployeesInContext = 60;
    const int MaxAlertsInContext = 25;

    static readonly IReadOnlyDictionary<AiProvider, AiProviderInfo> ProviderInfos = new Dictionary<AiProvider, AiProviderInfo>
    {
        [AiProvider.Gemini] = new(
            AiProvider.Gemini,
            "Google Gemini (Miễn phí · Khuyên dùng)",
            "Google Gemini",
            "https://generativelanguage.googleapis.com/v1beta",
            "gemini-3.5-flash-lite",
            ["gemini-3.5-flash-lite", "gemini-3.8-flash", "gemini-3.6-flash", "gemini-4-hydrogen", "gemini-2.5-flash"],
            "https://aistudio.google.com/apikey",
            "Lấy Gemini Key miễn phí",
            "Google AI Studio có gói Free Tier miễn phí (không cần thẻ tín dụng). Mặc định dùng gemini-3.5-flash-lite kết hợp chế độ Trả lời nhanh + Streaming để phản hồi trong ~2–4 giây.",
            RequiresApiKey: true),
        [AiProvider.Groq] = new(
            AiProvider.Groq,
            "Groq (Miễn phí · Siêu nhanh 1–2s)",
            "Groq",
            "https://api.groq.com/openai/v1",
            "openai/gpt-oss-20b",
            ["openai/gpt-oss-20b", "qwen/qwen3.8-27b", "openai/gpt-oss-120b", "llama-3.3-70b-versatile"],
            "https://console.groq.com/keys",
            "Lấy Groq Key miễn phí",
            "Groq chạy trên chip LPU siêu tốc (500–1.000 chữ/giây — trả lời chỉ 1–2 giây), miễn phí không cần thẻ tín dụng (~100 lượt/ngày). Gợi ý: openai/gpt-oss-20b (nhanh nhất) hoặc qwen/qwen3.8-27b (tiếng Việt mượt). Bấm '↻ Tải DS' để lấy model mới nhất.",
            RequiresApiKey: true),
        [AiProvider.OpenAI] = new(
            AiProvider.OpenAI,
            "OpenAI · ChatGPT (API trả phí)",
            "OpenAI (ChatGPT)",
            "https://api.openai.com/v1",
            "gpt-6-luna",
            ["gpt-6-luna", "gpt-6.1-terra", "gpt-6.2-sol", "gpt-6.3-astra", "gpt-4o-mini"],
            "https://platform.openai.com/api-keys",
            "Mở OpenAI API Keys",
            "OpenAI API tách biệt với gói ChatGPT web miễn phí và tính phí trả trước theo token (nạp tối thiểu ~5 USD). Model gpt-6-luna phản hồi nhanh và chi phí thấp nhất.",
            RequiresApiKey: true),
        [AiProvider.Claude] = new(
            AiProvider.Claude,
            "Anthropic · Claude (API trả phí)",
            "Anthropic (Claude)",
            "https://api.anthropic.com",
            "claude-haiku-5-5",
            ["claude-haiku-5-5", "claude-sonnet-5-5", "claude-opus-5-5"],
            "https://console.anthropic.com/settings/keys",
            "Mở Claude Console",
            "Anthropic API tách biệt với claude.ai miễn phí và tính phí trả trước theo token. Model claude-haiku-5-5 phản hồi nhanh và tiết kiệm chi phí nhất.",
            RequiresApiKey: true),
        [AiProvider.Custom] = new(
            AiProvider.Custom,
            "Tùy chỉnh (Ollama cục bộ / OpenRouter)",
            "AI Tùy chỉnh",
            "http://localhost:11434/v1",
            "qwen2.5:7b",
            ["qwen2.5:7b", "llama3.2", "google/gemini-2.0-flash-exp:free"],
            "https://ollama.com/",
            "Tải Ollama miễn phí",
            "Tương thích mọi API chuẩn OpenAI: chạy Ollama ngay trên máy Windows (miễn phí 100%, không cần API key, bảo mật dữ liệu tuyệt đối) hoặc OpenRouter (có model :free).",
            RequiresApiKey: false)
    };

    readonly HttpClient http;
    readonly bool ownsHttp;

    public AiAssistantService(HttpClient? httpClient = null)
    {
        if (httpClient != null)
        {
            http = httpClient;
            ownsHttp = false;
        }
        else
        {
            http = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
            ownsHttp = true;
        }
    }

    public static AiProviderInfo GetInfo(AiProvider provider) =>
        ProviderInfos.TryGetValue(provider, out var info) ? info : ProviderInfos[AiProvider.Gemini];

    public static IReadOnlyList<AiProviderInfo> AllProviders =>
        [ProviderInfos[AiProvider.Gemini], ProviderInfos[AiProvider.Groq], ProviderInfos[AiProvider.OpenAI], ProviderInfos[AiProvider.Claude], ProviderInfos[AiProvider.Custom]];

    public static string NormalizeBaseUrl(AiProvider provider, string? rawUrl)
    {
        var candidate = string.IsNullOrWhiteSpace(rawUrl) ? GetInfo(provider).DefaultBaseUrl : rawUrl.Trim();
        candidate = candidate.TrimEnd('/');
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))
            throw new InvalidOperationException("Địa chỉ API không hợp lệ. URL phải bắt đầu bằng https:// (hoặc http:// cho localhost).");
        if (uri.Scheme == "http" && !uri.IsLoopback)
            throw new InvalidOperationException("Chỉ cho phép kết nối HTTP không mã hóa tới máy cục bộ (localhost / 127.0.0.1). Máy chủ từ xa bắt buộc dùng HTTPS.");
        return candidate;
    }

    public static void ValidateConfig(AiProviderConfig config)
    {
        var info = GetInfo(config.Provider);
        var baseUrl = NormalizeBaseUrl(config.Provider, config.BaseUrl);
        if (string.IsNullOrWhiteSpace(config.Model))
            throw new InvalidOperationException("Vui lòng chọn hoặc nhập tên model AI.");
        var key = (config.ApiKey ?? "").Trim();
        if (info.RequiresApiKey && key.Length == 0)
            throw new InvalidOperationException($"Chưa nhập API Key cho {info.ShortName}. Mở mục Cấu hình API để dán khóa của bạn.");
        if (config.Provider == AiProvider.Custom && key.Length == 0)
        {
            var uri = new Uri(baseUrl);
            if (!uri.IsLoopback)
                throw new InvalidOperationException("API từ xa (OpenRouter / máy chủ ngoài) cần nhập API Key.");
        }
    }

    /// <summary>Builds optimal Gemini thinkingConfig when FastMode is enabled to prevent 45-60s hidden reasoning delays.</summary>
    internal static JsonObject? BuildGeminiThinkingConfig(string model, bool fastMode)
    {
        if (!fastMode || string.IsNullOrWhiteSpace(model)) return null;
        var m = model.Trim().ToLowerInvariant();
        if (m.StartsWith("models/", StringComparison.Ordinal)) m = m["models/".Length..];

        if (m.Contains("gemini-2.5", StringComparison.Ordinal))
            return new JsonObject { ["thinkingBudget"] = 0 };
        if (m.Contains("flash-lite", StringComparison.Ordinal) || m.Contains("gemini-3.6", StringComparison.Ordinal) || m.Contains("gemini-3.5", StringComparison.Ordinal) || m.Contains("gemini-3.7", StringComparison.Ordinal))
            return new JsonObject { ["thinkingLevel"] = "minimal" };
        if (m.Contains("gemini-3", StringComparison.Ordinal) || m.Contains("gemini-4", StringComparison.Ordinal))
            return new JsonObject { ["thinkingLevel"] = "low" };
        return null;
    }

    public async Task<AiReply> SendChatAsync(
        AiProviderConfig config,
        string systemPrompt,
        IReadOnlyList<AiChatMessage> history,
        CancellationToken ct = default)
    {
        ValidateConfig(config);
        var model = config.Model.Trim();
        var apiKey = (config.ApiKey ?? "").Trim();
        var baseUrl = NormalizeBaseUrl(config.Provider, config.BaseUrl);
        var trimmedHistory = TrimHistory(history);
        if (trimmedHistory.Count == 0)
            throw new InvalidOperationException("Vui lòng nhập nội dung câu hỏi.");

        var started = DateTime.UtcNow;
        var text = config.Provider switch
        {
            AiProvider.Gemini => await SendGeminiAsync(baseUrl, model, apiKey, systemPrompt, trimmedHistory, config.FastMode, ct),
            AiProvider.Claude => await SendClaudeAsync(baseUrl, model, apiKey, systemPrompt, trimmedHistory, ct),
            _ => await SendOpenAiCompatibleAsync(baseUrl, model, apiKey, systemPrompt, trimmedHistory, config.Provider, ct)
        };
        return new AiReply(text.Trim(), model, config.Provider, DateTime.UtcNow - started);
    }

    /// <summary>
    /// Streams response deltas in real time via SSE across Gemini, Groq, OpenAI, Claude, and Custom/Ollama endpoints,
    /// falling back cleanly if a proxy or mock returns a single non-streamed JSON response.
    /// </summary>
    public async Task<AiReply> SendChatStreamAsync(
        AiProviderConfig config,
        string systemPrompt,
        IReadOnlyList<AiChatMessage> history,
        Action<string> onDelta,
        CancellationToken ct = default)
    {
        ValidateConfig(config);
        var model = config.Model.Trim();
        var apiKey = (config.ApiKey ?? "").Trim();
        var baseUrl = NormalizeBaseUrl(config.Provider, config.BaseUrl);
        var trimmedHistory = TrimHistory(history);
        if (trimmedHistory.Count == 0)
            throw new InvalidOperationException("Vui lòng nhập nội dung câu hỏi.");

        var started = DateTime.UtcNow;
        var text = config.Provider switch
        {
            AiProvider.Gemini => await StreamGeminiAsync(baseUrl, model, apiKey, systemPrompt, trimmedHistory, config.FastMode, onDelta, ct),
            AiProvider.Claude => await StreamClaudeAsync(baseUrl, model, apiKey, systemPrompt, trimmedHistory, onDelta, ct),
            _ => await StreamOpenAiCompatibleAsync(baseUrl, model, apiKey, systemPrompt, trimmedHistory, config.Provider, onDelta, ct)
        };
        return new AiReply(text.Trim(), model, config.Provider, DateTime.UtcNow - started);
    }

    public async Task<AiReply> TestConnectionAsync(AiProviderConfig config, CancellationToken ct = default) =>
        await SendChatAsync(
            config,
            "Bạn là trợ lý kiểm tra kết nối. Hãy trả lời cực ngắn gọn bằng tiếng Việt trong 1 câu: 'Kết nối thành công!' kèm tên model nếu biết.",
            [new AiChatMessage("user", "Kiểm tra kết nối API.", DateTime.UtcNow)],
            ct);

    public async Task<List<string>> ListModelsAsync(AiProviderConfig config, CancellationToken ct = default)
    {
        var baseUrl = NormalizeBaseUrl(config.Provider, config.BaseUrl);
        var apiKey = (config.ApiKey ?? "").Trim();
        var info = GetInfo(config.Provider);
        if (info.RequiresApiKey && apiKey.Length == 0)
            throw new InvalidOperationException($"Cần nhập API Key của {info.ShortName} trước khi tải danh sách model.");

        using var req = new HttpRequestMessage(HttpMethod.Get, config.Provider switch
        {
            AiProvider.Gemini => $"{baseUrl}/models",
            AiProvider.Claude => baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) ? $"{baseUrl}/models" : $"{baseUrl}/v1/models",
            _ => $"{baseUrl}/models"
        });

        if (config.Provider == AiProvider.Gemini)
            req.Headers.Add("x-goog-api-key", apiKey);
        else if (config.Provider == AiProvider.Claude)
        {
            req.Headers.Add("x-api-key", apiKey);
            req.Headers.Add("anthropic-version", AnthropicApiVersion);
        }
        else if (apiKey.Length > 0)
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        using var res = await http.SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
            throw new HttpRequestException(FormatHttpError(config.Provider, config.Model, res.StatusCode, body, apiKey), null, res.StatusCode);

        var root = JsonNode.Parse(body)?.AsObject() ?? new JsonObject();
        var models = new List<string>();
        if (config.Provider == AiProvider.Gemini)
        {
            if (root["models"] is JsonArray arr)
            {
                foreach (var item in arr.OfType<JsonObject>())
                {
                    var methods = item["supportedGenerationMethods"] as JsonArray;
                    var supportsGen = methods == null || methods.Any(m => string.Equals(m?.ToString(), "generateContent", StringComparison.OrdinalIgnoreCase));
                    if (!supportsGen) continue;
                    var name = item["name"]?.ToString() ?? "";
                    if (name.StartsWith("models/", StringComparison.Ordinal)) name = name["models/".Length..];
                    if (name.Length > 0 && !name.Contains("embedding", StringComparison.OrdinalIgnoreCase) && !name.Contains("imagen", StringComparison.OrdinalIgnoreCase) && !name.Contains("tts", StringComparison.OrdinalIgnoreCase))
                        models.Add(name);
                }
            }
            models = models
                .OrderByDescending(m => m.Contains("flash-lite", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(m => m.Contains("flash", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(m => m, StringComparer.OrdinalIgnoreCase)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        else
        {
            if (root["data"] is JsonArray arr)
            {
                foreach (var item in arr.OfType<JsonObject>())
                {
                    var id = item["id"]?.ToString()?.Trim() ?? "";
                    if (id.Length == 0) continue;
                    if (config.Provider == AiProvider.Groq && (id.Contains("whisper", StringComparison.OrdinalIgnoreCase) || id.Contains("guard", StringComparison.OrdinalIgnoreCase) || id.Contains("tts", StringComparison.OrdinalIgnoreCase)))
                        continue;
                    models.Add(id);
                }
            }
            models = models.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(m => m, StringComparer.OrdinalIgnoreCase).ToList();
        }
        return models;
    }

    static JsonObject BuildGeminiPayload(string model, string systemPrompt, IReadOnlyList<AiChatMessage> history, bool includeThinkingConfig)
    {
        var contents = new JsonArray();
        foreach (var msg in NormalizeAlternating(history, assistantRole: "model"))
        {
            contents.Add(new JsonObject
            {
                ["role"] = msg.Role,
                ["parts"] = new JsonArray { new JsonObject { ["text"] = msg.Content } }
            });
        }

        var payload = new JsonObject { ["contents"] = contents };
        if (!string.IsNullOrWhiteSpace(systemPrompt))
        {
            payload["systemInstruction"] = new JsonObject
            {
                ["parts"] = new JsonArray { new JsonObject { ["text"] = systemPrompt } }
            };
        }

        var thinking = BuildGeminiThinkingConfig(model, includeThinkingConfig);
        if (thinking != null)
        {
            payload["generationConfig"] = new JsonObject { ["thinkingConfig"] = thinking };
        }
        return payload;
    }

    static bool IsThinkingConfigRejection(HttpStatusCode status, string body) =>
        status == HttpStatusCode.BadRequest &&
        (body.Contains("thinking", StringComparison.OrdinalIgnoreCase) || body.Contains("thinkingConfig", StringComparison.OrdinalIgnoreCase) || body.Contains("thinkingLevel", StringComparison.OrdinalIgnoreCase));

    async Task<string> SendGeminiAsync(
        string baseUrl,
        string model,
        string apiKey,
        string systemPrompt,
        IReadOnlyList<AiChatMessage> history,
        bool fastMode,
        CancellationToken ct)
    {
        var modelPath = model.StartsWith("models/", StringComparison.Ordinal) ? model["models/".Length..] : model;
        var endpoint = $"{baseUrl}/models/{Uri.EscapeDataString(modelPath)}:generateContent";

        async Task<(HttpStatusCode Status, string Body)> PostOnce(bool useThinkingConfig)
        {
            var payload = BuildGeminiPayload(modelPath, systemPrompt, history, useThinkingConfig);
            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json")
            };
            req.Headers.Add("x-goog-api-key", apiKey);
            using var res = await http.SendAsync(req, ct);
            return (res.StatusCode, await res.Content.ReadAsStringAsync(ct));
        }

        var (status, body) = await PostOnce(fastMode);
        if (fastMode && IsThinkingConfigRejection(status, body))
            (status, body) = await PostOnce(false);

        if ((int)status < 200 || (int)status >= 300)
            throw new HttpRequestException(FormatHttpError(AiProvider.Gemini, model, status, body, apiKey), null, status);

        return ExtractGeminiText(body);
    }

    async Task<string> StreamGeminiAsync(
        string baseUrl,
        string model,
        string apiKey,
        string systemPrompt,
        IReadOnlyList<AiChatMessage> history,
        bool fastMode,
        Action<string> onDelta,
        CancellationToken ct)
    {
        var modelPath = model.StartsWith("models/", StringComparison.Ordinal) ? model["models/".Length..] : model;
        var endpoint = $"{baseUrl}/models/{Uri.EscapeDataString(modelPath)}:streamGenerateContent?alt=sse";

        async Task<HttpResponseMessage> OpenStream(bool useThinkingConfig)
        {
            var payload = BuildGeminiPayload(modelPath, systemPrompt, history, useThinkingConfig);
            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json")
            };
            req.Headers.Add("x-goog-api-key", apiKey);
            return await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        }

        var res = await OpenStream(fastMode);
        if (fastMode && res.StatusCode == HttpStatusCode.BadRequest)
        {
            var errBody = await res.Content.ReadAsStringAsync(ct);
            res.Dispose();
            if (IsThinkingConfigRejection(HttpStatusCode.BadRequest, errBody))
                res = await OpenStream(false);
            else
                throw new HttpRequestException(FormatHttpError(AiProvider.Gemini, model, HttpStatusCode.BadRequest, errBody, apiKey), null, HttpStatusCode.BadRequest);
        }

        using (res)
        {
            if (!res.IsSuccessStatusCode)
            {
                var err = await res.Content.ReadAsStringAsync(ct);
                throw new HttpRequestException(FormatHttpError(AiProvider.Gemini, model, res.StatusCode, err, apiKey), null, res.StatusCode);
            }

            var mediaType = res.Content.Headers.ContentType?.MediaType ?? "";
            if (mediaType.Contains("json", StringComparison.OrdinalIgnoreCase) && !mediaType.Contains("event-stream", StringComparison.OrdinalIgnoreCase))
            {
                var singleBody = await res.Content.ReadAsStringAsync(ct);
                var singleText = ExtractGeminiText(singleBody);
                if (singleText.Length > 0) onDelta(singleText);
                return singleText;
            }

            var sb = new StringBuilder();
            string? blockReason = null;
            await using var stream = await res.Content.ReadAsStreamAsync(ct);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var line = await reader.ReadLineAsync(ct);
                if (line == null) break;
                if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                var json = line["data:".Length..].Trim();
                if (json.Length == 0 || json == "[DONE]") continue;
                try
                {
                    var node = JsonNode.Parse(json)?.AsObject();
                    if (node == null) continue;
                    var delta = ExtractGeminiVisibleChunk(node);
                    if (delta.Length > 0)
                    {
                        sb.Append(delta);
                        onDelta(delta);
                    }
                    blockReason ??= node["promptFeedback"]?["blockReason"]?.ToString();
                }
                catch (JsonException) { }
            }

            if (sb.Length > 0) return sb.ToString();
            if (!string.IsNullOrWhiteSpace(blockReason))
                throw new InvalidOperationException($"Gemini từ chối xử lý yêu cầu ({blockReason}). Hãy diễn đạt lại câu hỏi.");
            throw new InvalidOperationException("Gemini không trả về nội dung văn bản.");
        }
    }

    static string ExtractGeminiVisibleChunk(JsonObject root)
    {
        if (root["candidates"] is not JsonArray candidates || candidates.Count == 0 || candidates[0] is not JsonObject first)
            return "";
        if (first["content"]?["parts"] is not JsonArray parts)
            return "";
        var sb = new StringBuilder();
        foreach (var part in parts.OfType<JsonObject>())
        {
            if (part["thought"]?.GetValue<bool>() == true) continue;
            var text = part["text"]?.ToString();
            if (!string.IsNullOrEmpty(text)) sb.Append(text);
        }
        return sb.ToString();
    }

    static string ExtractGeminiText(string body)
    {
        var root = JsonNode.Parse(body)?.AsObject() ?? throw new InvalidOperationException("Gemini trả về phản hồi trống.");
        if (root["candidates"] is JsonArray candidates && candidates.Count > 0 && candidates[0] is JsonObject first)
        {
            if (first["content"]?["parts"] is JsonArray parts)
            {
                var visibleParts = parts.OfType<JsonObject>()
                    .Where(p => !(p["thought"]?.GetValue<bool>() ?? false))
                    .Select(p => p["text"]?.ToString())
                    .Where(t => !string.IsNullOrEmpty(t))
                    .ToList();
                if (visibleParts.Count == 0)
                {
                    visibleParts = parts.OfType<JsonObject>()
                        .Select(p => p["text"]?.ToString())
                        .Where(t => !string.IsNullOrEmpty(t))
                        .ToList();
                }
                if (visibleParts.Count > 0) return string.Join("\n", visibleParts);
            }
            var finishReason = first["finishReason"]?.ToString();
            if (!string.IsNullOrWhiteSpace(finishReason) && !string.Equals(finishReason, "STOP", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Gemini dừng phản hồi với lý do: {finishReason}.");
        }
        var blockReason = root["promptFeedback"]?["blockReason"]?.ToString();
        if (!string.IsNullOrWhiteSpace(blockReason))
            throw new InvalidOperationException($"Gemini từ chối xử lý yêu cầu ({blockReason}). Hãy diễn đạt lại câu hỏi.");
        throw new InvalidOperationException("Gemini không trả về nội dung văn bản.");
    }

    static JsonObject BuildOpenAiPayload(string model, string systemPrompt, IReadOnlyList<AiChatMessage> history, bool stream)
    {
        var messages = new JsonArray();
        if (!string.IsNullOrWhiteSpace(systemPrompt))
        {
            messages.Add(new JsonObject
            {
                ["role"] = "system",
                ["content"] = systemPrompt
            });
        }
        foreach (var msg in history)
        {
            var role = string.Equals(msg.Role, "assistant", StringComparison.OrdinalIgnoreCase) ? "assistant" : "user";
            messages.Add(new JsonObject
            {
                ["role"] = role,
                ["content"] = msg.Content
            });
        }

        var payload = new JsonObject
        {
            ["model"] = model,
            ["messages"] = messages
        };
        if (stream) payload["stream"] = true;
        return payload;
    }

    async Task<string> SendOpenAiCompatibleAsync(
        string baseUrl,
        string model,
        string apiKey,
        string systemPrompt,
        IReadOnlyList<AiChatMessage> history,
        AiProvider provider,
        CancellationToken ct)
    {
        var endpoint = baseUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
            ? baseUrl
            : $"{baseUrl}/chat/completions";

        var payload = BuildOpenAiPayload(model, systemPrompt, history, stream: false);
        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json")
        };
        if (apiKey.Length > 0)
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        using var res = await http.SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
            throw new HttpRequestException(FormatHttpError(provider, model, res.StatusCode, body, apiKey), null, res.StatusCode);

        return ExtractOpenAiText(body);
    }

    async Task<string> StreamOpenAiCompatibleAsync(
        string baseUrl,
        string model,
        string apiKey,
        string systemPrompt,
        IReadOnlyList<AiChatMessage> history,
        AiProvider provider,
        Action<string> onDelta,
        CancellationToken ct)
    {
        var endpoint = baseUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
            ? baseUrl
            : $"{baseUrl}/chat/completions";

        var payload = BuildOpenAiPayload(model, systemPrompt, history, stream: true);
        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json")
        };
        if (apiKey.Length > 0)
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!res.IsSuccessStatusCode)
        {
            var err = await res.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException(FormatHttpError(provider, model, res.StatusCode, err, apiKey), null, res.StatusCode);
        }

        var mediaType = res.Content.Headers.ContentType?.MediaType ?? "";
        if (mediaType.Contains("json", StringComparison.OrdinalIgnoreCase) && !mediaType.Contains("event-stream", StringComparison.OrdinalIgnoreCase))
        {
            var singleBody = await res.Content.ReadAsStringAsync(ct);
            var singleText = ExtractOpenAiText(singleBody);
            if (singleText.Length > 0) onDelta(singleText);
            return singleText;
        }

        var sb = new StringBuilder();
        await using var stream = await res.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var line = await reader.ReadLineAsync(ct);
            if (line == null) break;
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var json = line["data:".Length..].Trim();
            if (json.Length == 0 || json == "[DONE]") break;
            try
            {
                var node = JsonNode.Parse(json)?.AsObject();
                var delta = node?["choices"]?[0]?["delta"]?["content"]?.ToString();
                if (!string.IsNullOrEmpty(delta))
                {
                    sb.Append(delta);
                    onDelta(delta);
                }
            }
            catch (JsonException) { }
        }

        if (sb.Length > 0) return sb.ToString();
        throw new InvalidOperationException("API không trả về nội dung văn bản.");
    }

    static string ExtractOpenAiText(string body)
    {
        var root = JsonNode.Parse(body)?.AsObject() ?? throw new InvalidOperationException("API trả về phản hồi trống.");
        if (root["choices"] is JsonArray choices && choices.Count > 0 && choices[0] is JsonObject first)
        {
            var contentNode = first["message"]?["content"];
            if (contentNode is JsonValue val && val.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text))
                return text;
            if (contentNode is JsonArray parts)
            {
                var joined = string.Join("\n", parts.OfType<JsonObject>()
                    .Select(p => p["text"]?.ToString())
                    .Where(t => !string.IsNullOrWhiteSpace(t)));
                if (joined.Length > 0) return joined;
            }
        }
        throw new InvalidOperationException("API không trả về nội dung văn bản.");
    }

    static JsonObject BuildClaudePayload(string model, string systemPrompt, IReadOnlyList<AiChatMessage> history, bool stream)
    {
        var messages = new JsonArray();
        foreach (var msg in NormalizeAlternating(history, assistantRole: "assistant"))
        {
            messages.Add(new JsonObject
            {
                ["role"] = msg.Role,
                ["content"] = msg.Content
            });
        }

        // Anthropic API 2026-10-21 rejects temperature/top_p/top_k parameters -> strictly omit them.
        var payload = new JsonObject
        {
            ["model"] = model,
            ["max_tokens"] = 2048,
            ["messages"] = messages
        };
        if (!string.IsNullOrWhiteSpace(systemPrompt))
            payload["system"] = systemPrompt;
        if (stream) payload["stream"] = true;
        return payload;
    }

    async Task<string> SendClaudeAsync(
        string baseUrl,
        string model,
        string apiKey,
        string systemPrompt,
        IReadOnlyList<AiChatMessage> history,
        CancellationToken ct)
    {
        var endpoint = baseUrl.EndsWith("/messages", StringComparison.OrdinalIgnoreCase)
            ? baseUrl
            : baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
                ? $"{baseUrl}/messages"
                : $"{baseUrl}/v1/messages";

        var payload = BuildClaudePayload(model, systemPrompt, history, stream: false);
        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json")
        };
        req.Headers.Add("x-api-key", apiKey);
        req.Headers.Add("anthropic-version", AnthropicApiVersion);

        using var res = await http.SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
            throw new HttpRequestException(FormatHttpError(AiProvider.Claude, model, res.StatusCode, body, apiKey), null, res.StatusCode);

        return ExtractClaudeText(body);
    }

    async Task<string> StreamClaudeAsync(
        string baseUrl,
        string model,
        string apiKey,
        string systemPrompt,
        IReadOnlyList<AiChatMessage> history,
        Action<string> onDelta,
        CancellationToken ct)
    {
        var endpoint = baseUrl.EndsWith("/messages", StringComparison.OrdinalIgnoreCase)
            ? baseUrl
            : baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
                ? $"{baseUrl}/messages"
                : $"{baseUrl}/v1/messages";

        var payload = BuildClaudePayload(model, systemPrompt, history, stream: true);
        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json")
        };
        req.Headers.Add("x-api-key", apiKey);
        req.Headers.Add("anthropic-version", AnthropicApiVersion);

        using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!res.IsSuccessStatusCode)
        {
            var err = await res.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException(FormatHttpError(AiProvider.Claude, model, res.StatusCode, err, apiKey), null, res.StatusCode);
        }

        var mediaType = res.Content.Headers.ContentType?.MediaType ?? "";
        if (mediaType.Contains("json", StringComparison.OrdinalIgnoreCase) && !mediaType.Contains("event-stream", StringComparison.OrdinalIgnoreCase))
        {
            var singleBody = await res.Content.ReadAsStringAsync(ct);
            var singleText = ExtractClaudeText(singleBody);
            if (singleText.Length > 0) onDelta(singleText);
            return singleText;
        }

        var sb = new StringBuilder();
        await using var stream = await res.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var line = await reader.ReadLineAsync(ct);
            if (line == null) break;
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var json = line["data:".Length..].Trim();
            if (json.Length == 0 || json == "[DONE]") continue;
            try
            {
                var node = JsonNode.Parse(json)?.AsObject();
                if (node == null) continue;
                var type = node["type"]?.ToString();
                if (type == "content_block_delta" && node["delta"] is JsonObject deltaObj &&
                    string.Equals(deltaObj["type"]?.ToString(), "text_delta", StringComparison.OrdinalIgnoreCase))
                {
                    var text = deltaObj["text"]?.ToString();
                    if (!string.IsNullOrEmpty(text))
                    {
                        sb.Append(text);
                        onDelta(text);
                    }
                }
            }
            catch (JsonException) { }
        }

        if (sb.Length > 0) return sb.ToString();
        throw new InvalidOperationException("Claude không trả về nội dung văn bản.");
    }

    static string ExtractClaudeText(string body)
    {
        var root = JsonNode.Parse(body)?.AsObject() ?? throw new InvalidOperationException("Claude trả về phản hồi trống.");
        if (root["content"] is JsonArray blocks)
        {
            var texts = blocks.OfType<JsonObject>()
                .Where(b => string.Equals(b["type"]?.ToString(), "text", StringComparison.OrdinalIgnoreCase))
                .Select(b => b["text"]?.ToString())
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .ToList();
            if (texts.Count > 0) return string.Join("\n", texts);
        }
        throw new InvalidOperationException("Claude không trả về nội dung văn bản.");
    }

    static List<AiChatMessage> TrimHistory(IReadOnlyList<AiChatMessage> history)
    {
        var clean = history
            .Where(m => !string.IsNullOrWhiteSpace(m.Content))
            .ToList();
        if (clean.Count > MaxHistoryMessages)
            clean = clean.Skip(clean.Count - MaxHistoryMessages).ToList();
        return clean;
    }

    static List<(string Role, string Content)> NormalizeAlternating(IReadOnlyList<AiChatMessage> history, string assistantRole)
    {
        var result = new List<(string Role, string Content)>();
        foreach (var msg in history)
        {
            var mapped = string.Equals(msg.Role, "assistant", StringComparison.OrdinalIgnoreCase) ? assistantRole : "user";
            if (result.Count == 0 && mapped != "user") continue;
            if (result.Count > 0 && result[^1].Role == mapped)
                result[^1] = (mapped, result[^1].Content + "\n\n" + msg.Content.Trim());
            else
                result.Add((mapped, msg.Content.Trim()));
        }
        return result;
    }

    internal static string FormatHttpError(AiProvider provider, string model, HttpStatusCode status, string body, string secretToRedact)
    {
        var detail = ExtractProviderErrorMessage(body);
        if (!string.IsNullOrEmpty(secretToRedact))
            detail = detail.Replace(secretToRedact, "***", StringComparison.Ordinal);
        if (detail.Length > 260) detail = detail[..260] + "…";

        var info = GetInfo(provider);
        var lower = detail.ToLowerInvariant();
        string guidance;
        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            guidance = $"API Key của {info.ShortName} không hợp lệ hoặc chưa được cấp quyền.";
        else if (status == (HttpStatusCode)402 || lower.Contains("credit") || lower.Contains("billing") || lower.Contains("balance") || lower.Contains("insufficient_quota"))
            guidance = $"Tài khoản {info.ShortName} chưa nạp credit hoặc đã hết số dư API. Bạn có thể chuyển sang Groq (Miễn phí · Siêu nhanh) hoặc Google Gemini (Miễn phí).";
        else if (status == HttpStatusCode.TooManyRequests)
            guidance = $"{info.ShortName} đang chạm giới hạn lượt gọi (429). Hãy chờ khoảng 30–60 giây rồi thử lại hoặc đổi model/nhà cung cấp khác.";
        else if (status == HttpStatusCode.NotFound)
            guidance = $"Không tìm thấy model '{model}' hoặc địa chỉ API không đúng. Hãy bấm '↻ Tải DS' để chọn model đang hoạt động.";
        else
            guidance = $"{info.ShortName} trả về lỗi HTTP {(int)status}.";

        return string.IsNullOrWhiteSpace(detail) ? guidance : $"{guidance}\nChi tiết: {detail}";
    }

    static string ExtractProviderErrorMessage(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return "";
        try
        {
            var node = JsonNode.Parse(body);
            if (node is JsonObject obj)
            {
                if (obj["error"] is JsonObject errObj && errObj["message"] != null)
                    return errObj["message"]!.ToString();
                if (obj["error"] is JsonValue errVal)
                    return errVal.ToString();
                if (obj["message"] != null)
                    return obj["message"]!.ToString();
            }
        }
        catch (JsonException) { }
        return body.Trim();
    }

    /// <summary>Converts Markdown response to clean readable plain text suitable for pasting into Word, Email, or Zalo.</summary>
    public static string StripMarkdownForCopy(string markdown)
    {
        if (string.IsNullOrEmpty(markdown)) return "";
        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        var sb = new StringBuilder(markdown.Length);
        var inFence = false;
        foreach (var raw in lines)
        {
            var trimmed = raw.Trim();
            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                inFence = !inFence;
                continue;
            }
            if (inFence)
            {
                sb.AppendLine(raw);
                continue;
            }
            if (trimmed is "---" or "***" or "___")
            {
                sb.AppendLine();
                continue;
            }
            var line = raw;
            var hashCount = 0;
            while (hashCount < trimmed.Length && trimmed[hashCount] == '#') hashCount++;
            if (hashCount is >= 1 and <= 6 && hashCount < trimmed.Length && trimmed[hashCount] == ' ')
                line = trimmed[(hashCount + 1)..].Trim();
            else if (trimmed.StartsWith("* ", StringComparison.Ordinal) || trimmed.StartsWith("- ", StringComparison.Ordinal))
            {
                var indent = raw.Length - raw.TrimStart().Length;
                line = new string(' ', indent) + "• " + trimmed[2..];
            }
            line = line.Replace("**", "").Replace("__", "").Replace("`", "");
            sb.AppendLine(line);
        }
        return sb.ToString().Trim();
    }

    /// <summary>
    /// Builds a Vietnamese HRM system prompt strictly enforcing role visibility (viewer cannot receive sensitive HR/payroll data)
    /// and redacting all personal PII (CCCD, bank accounts, tax codes, social insurance numbers, phone, email, home address).
    /// </summary>
    public static string BuildSystemPrompt(
        string appName,
        string role,
        string username,
        bool includeHrmContext,
        JsonObject? dashboard,
        IReadOnlyList<JsonObject>? employees,
        string currentPage = "")
    {
        var safeApp = string.IsNullOrWhiteSpace(appName) ? "Demo Quản lý nhân sự" : appName.Trim();
        var privileged = !string.Equals(role, "viewer", StringComparison.OrdinalIgnoreCase);
        var roleLabel = role switch
        {
            "admin" => "Quản trị viên (admin)",
            "hr" => "Chuyên viên nhân sự (hr)",
            _ => "Chỉ xem (viewer)"
        };

        var sb = new StringBuilder();
        sb.AppendLine($"Bạn là Trợ lý AI chuyên gia Quản trị Nhân sự (HRM) Việt Nam tích hợp trong phần mềm \"{safeApp}\".");
        sb.AppendLine($"Người dùng hiện tại: {username} · Vai trò: {roleLabel} · Ngày hôm nay: {DateTime.Now:dd/MM/yyyy}.");
        sb.AppendLine("Nguyên tắc trả lời:");
        sb.AppendLine("- Luôn trả lời bằng tiếng Việt rõ ràng, chuyên nghiệp, súc tích, đi thẳng vào trọng tâm.");
        sb.AppendLine("- Chỉ dựa trên số liệu được cung cấp bên dưới khi phân tích dữ liệu công ty; không tự bịa số liệu nếu không có trong ngữ cảnh.");
        sb.AppendLine("- Khi soạn mẫu văn bản (thư mời, JD, thông báo, quyết định), trình bày sẵn mẫu hoàn chỉnh để người dùng sao chép dùng ngay.");
        sb.AppendLine("- Nếu câu hỏi liên quan pháp luật lao động Việt Nam, đưa ra hướng dẫn tham khảo rõ ràng theo Bộ luật Lao động 2019 và lưu ý đối chiếu quy chế công ty.");
        if (!privileged)
            sb.AppendLine("- Người dùng có vai trò CHỈ XEM (viewer): tuyệt đối không suy đoán hay cung cấp thông tin lương, quỹ lương, đánh giá, kỷ luật hay dữ liệu cá nhân nhạy cảm.");

        if (!includeHrmContext)
        {
            sb.AppendLine();
            sb.AppendLine("[CHẾ ĐỘ BẢO MẬT: KHÔNG ĐÍNH KÈM DỮ LIỆU CÔNG TY — chỉ trả lời nghiệp vụ HRM chung và soạn thảo mẫu.]");
            return sb.ToString();
        }

        sb.AppendLine();
        sb.AppendLine("=== DỮ LIỆU TỔNG HỢP HRM HIỆN TẠI (ĐÃ ẨN CCCD / STK NGÂN HÀNG / MST / BHXH / SĐT / EMAIL) ===");
        if (!string.IsNullOrWhiteSpace(currentPage))
            sb.AppendLine($"Màn hình người dùng đang mở: {currentPage}");

        var staff = employees ?? [];
        sb.AppendLine($"Tổng hồ sơ nhân sự trong danh sách: {staff.Count}");

        if (dashboard != null)
        {
            sb.AppendLine($"- Đang làm: {Val(dashboard, "active")} | Thử việc: {Val(dashboard, "probation")} | Tạm nghỉ: {Val(dashboard, "leave")}");
            if (privileged)
            {
                sb.AppendLine($"- Biến động tháng: Tuyển mới {Val(dashboard, "hiredThisMonth")}, Nghỉ việc {Val(dashboard, "leftThisMonth")}, Tỷ lệ biến động {Val(dashboard, "turnoverRate")}%");
                sb.AppendLine($"- Quỹ lương hiện hành: {Money(dashboard["totalPayroll"])} | Tổng chi phí NS DN (gồm 21.5% BH DN): {Money(dashboard["totalEmployerCost"])}");
                sb.AppendLine($"- Độ hoàn thiện hồ sơ trung bình: {Val(dashboard, "averageProfileCompleteness")}% | Ứng viên: {Val(dashboard, "candidateCount")} | Tài sản đang giao: {Val(dashboard, "activeAssetsCount")}");
                sb.AppendLine($"- Chờ duyệt: Nghỉ phép {Val(dashboard, "pendingLeaveCount")} | Tăng ca OT {Val(dashboard, "pendingOvertimeCount")} | Tạm ứng {Val(dashboard, "pendingAdvanceCount")}");
            }

            if (dashboard["departments"] is JsonArray depts && depts.Count > 0)
            {
                var deptSummary = depts.OfType<JsonObject>()
                    .Select(d => $"{S(d, "name")}: {Val(d, "count")} NV")
                    .Where(x => !x.StartsWith(":", StringComparison.Ordinal));
                sb.AppendLine("- Phân bổ phòng ban: " + string.Join("; ", deptSummary));
            }

            if (privileged && dashboard["payrollByDepartment"] is JsonArray payDepts && payDepts.Count > 0)
            {
                var paySummary = payDepts.OfType<JsonObject>()
                    .Select(d => $"{S(d, "name")}: {Money(d["total"])}");
                sb.AppendLine("- Quỹ lương theo phòng ban: " + string.Join("; ", paySummary));
            }

            if (privileged && dashboard["contractTypes"] is JsonArray ctypes && ctypes.Count > 0)
            {
                var ctSummary = ctypes.OfType<JsonObject>()
                    .Select(c => $"{S(c, "name")}: {Val(c, "count")}");
                sb.AppendLine("- Cơ cấu hợp đồng: " + string.Join("; ", ctSummary));
            }

            if (privileged && dashboard["tasks"] is JsonArray alerts && alerts.Count > 0)
            {
                sb.AppendLine($"- Nhắc việc & cảnh báo ưu tiên ({alerts.Count} mục, hiển thị tối đa {MaxAlertsInContext}):");
                foreach (var alert in alerts.OfType<JsonObject>().Take(MaxAlertsInContext))
                {
                    var cat = S(alert, "category");
                    var title = S(alert, "title");
                    var emp = S(alert, "employeeName");
                    var dt = S(alert, "date");
                    sb.AppendLine($"  * [{cat}] {title}{(emp.Length > 0 ? $" · {emp}" : "")}{(dt.Length > 0 ? $" (hạn {dt})" : "")}");
                }
            }
        }

        if (staff.Count > 0)
        {
            sb.AppendLine($"- Danh sách nhân sự rút gọn (hiển thị {Math.Min(staff.Count, MaxEmployeesInContext)}/{staff.Count}, đã lược bỏ thông tin cá nhân nhạy cảm):");
            foreach (var e in staff.Take(MaxEmployeesInContext))
            {
                var line = $"  * {S(e, "code")} - {S(e, "name")} | {S(e, "department")} | {S(e, "position")} | {S(e, "status")}";
                var joinDate = S(e, "joinDate");
                if (joinDate.Length > 0) line += $" | Vào làm: {joinDate}";
                if (privileged)
                {
                    var leaveRem = S(e, "annualLeaveRemaining");
                    var rating = S(e, "latestReviewRating");
                    var comp = S(e, "profileCompleteness");
                    if (leaveRem.Length > 0) line += $" | Phép còn: {leaveRem}";
                    if (rating.Length > 0) line += $" | Đánh giá: {rating}";
                    if (comp.Length > 0) line += $" | HS: {comp}%";
                }
                sb.AppendLine(line);
            }
        }

        return sb.ToString();
    }

    static string S(JsonObject obj, string key) => obj[key]?.ToString()?.Trim() ?? "";
    static string Val(JsonObject obj, string key) => obj[key]?.ToString()?.Trim() is { Length: > 0 } v ? v : "0";
    static string Money(JsonNode? node)
    {
        if (node == null || !decimal.TryParse(node.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var amount))
            return "0 VNĐ";
        return amount.ToString("#,0", CultureInfo.GetCultureInfo("vi-VN")) + " VNĐ";
    }

    public void Dispose()
    {
        if (ownsHttp) http.Dispose();
    }
}
