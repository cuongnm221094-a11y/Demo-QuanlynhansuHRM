using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BaoLai.Client;

/// <summary>
/// Persists per-Windows-user AI chatbot settings locally inside %LOCALAPPDATA%\DemoQuanLyNhanSu\ai-assistant.json
/// with Windows DPAPI encryption for API keys. Never bundled in source or synced to SQLite/Google Sheets.
/// </summary>
public sealed class AiSettingsStore
{
    readonly string filePath;

    public AiProvider ActiveProvider { get; set; } = AiProvider.Gemini;
    public bool IncludeHrmContext { get; set; } = true;
    public bool FastMode { get; set; } = true;
    public Dictionary<AiProvider, string> Models { get; } = new();
    public Dictionary<AiProvider, string> ApiKeys { get; } = new();
    public Dictionary<AiProvider, string> BaseUrls { get; } = new();

    public AiSettingsStore(string configFolder)
    {
        filePath = Path.Combine(configFolder, "ai-assistant.json");
        ResetDefaults();
        Load();
    }

    void ResetDefaults()
    {
        ActiveProvider = AiProvider.Gemini;
        IncludeHrmContext = true;
        FastMode = true;
        Models.Clear();
        ApiKeys.Clear();
        BaseUrls.Clear();
        foreach (var info in AiAssistantService.AllProviders)
        {
            Models[info.Provider] = info.DefaultModel;
            ApiKeys[info.Provider] = "";
            BaseUrls[info.Provider] = info.DefaultBaseUrl;
        }
    }

    public AiProviderConfig GetConfig(AiProvider? provider = null)
    {
        var p = provider ?? ActiveProvider;
        var info = AiAssistantService.GetInfo(p);
        var model = Models.TryGetValue(p, out var m) && !string.IsNullOrWhiteSpace(m) ? m.Trim() : info.DefaultModel;
        var key = ApiKeys.TryGetValue(p, out var k) ? k.Trim() : "";
        var baseUrl = BaseUrls.TryGetValue(p, out var u) && !string.IsNullOrWhiteSpace(u) ? u.Trim() : info.DefaultBaseUrl;
        return new AiProviderConfig(p, model, key, baseUrl, IncludeHrmContext, FastMode);
    }

    public bool HasReadyProvider(AiProvider? provider = null)
    {
        var cfg = GetConfig(provider);
        var info = AiAssistantService.GetInfo(cfg.Provider);
        if (!info.RequiresApiKey)
        {
            if (Uri.TryCreate(cfg.BaseUrl, UriKind.Absolute, out var uri) && uri.IsLoopback) return true;
            return !string.IsNullOrWhiteSpace(cfg.ApiKey);
        }
        return !string.IsNullOrWhiteSpace(cfg.ApiKey);
    }

    public void UpdateProvider(AiProvider provider, string model, string? newApiKey, string baseUrl, bool includeHrmContext, bool fastMode = true)
    {
        ActiveProvider = provider;
        IncludeHrmContext = includeHrmContext;
        FastMode = fastMode;
        var info = AiAssistantService.GetInfo(provider);
        Models[provider] = string.IsNullOrWhiteSpace(model) ? info.DefaultModel : model.Trim();
        BaseUrls[provider] = string.IsNullOrWhiteSpace(baseUrl) ? info.DefaultBaseUrl : baseUrl.Trim();
        if (newApiKey != null)
            ApiKeys[provider] = newApiKey.Trim();
        Save();
    }

    public void ClearProviderKey(AiProvider provider)
    {
        ApiKeys[provider] = "";
        Save();
    }

    public void ClearAllKeys()
    {
        foreach (var info in AiAssistantService.AllProviders)
            ApiKeys[info.Provider] = "";
        Save();
    }

    public void Load()
    {
        try
        {
            if (!File.Exists(filePath)) return;
            var root = JsonNode.Parse(File.ReadAllText(filePath))?.AsObject();
            if (root == null) return;

            if (Enum.TryParse<AiProvider>(root["activeProvider"]?.ToString(), true, out var savedProvider) && Enum.IsDefined(savedProvider))
                ActiveProvider = savedProvider;
            if (root["includeHrmContext"] is JsonValue ctxVal && ctxVal.TryGetValue<bool>(out var include))
                IncludeHrmContext = include;
            if (root["fastMode"] is JsonValue fastVal && fastVal.TryGetValue<bool>(out var fast))
                FastMode = fast;

            if (root["providers"] is JsonObject providers)
            {
                foreach (var info in AiAssistantService.AllProviders)
                {
                    if (providers[info.Provider.ToString()] is not JsonObject item) continue;
                    if (item["model"]?.ToString() is { Length: > 0 } model)
                        Models[info.Provider] = model.Trim();
                    if (item["baseUrl"]?.ToString() is { Length: > 0 } url)
                        BaseUrls[info.Provider] = url.Trim();
                    if (item["apiKeyProtected"]?.ToString() is { Length: > 0 } encrypted)
                    {
                        try { ApiKeys[info.Provider] = GoogleConnection.Unprotect(encrypted); }
                        catch (Exception ex) when (ex is FormatException or CryptographicException) { ApiKeys[info.Provider] = ""; }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { }
    }

    public void Save()
    {
        var providersObj = new JsonObject();
        foreach (var info in AiAssistantService.AllProviders)
        {
            var key = ApiKeys.GetValueOrDefault(info.Provider, "").Trim();
            providersObj[info.Provider.ToString()] = new JsonObject
            {
                ["model"] = Models.GetValueOrDefault(info.Provider, info.DefaultModel),
                ["baseUrl"] = BaseUrls.GetValueOrDefault(info.Provider, info.DefaultBaseUrl),
                ["apiKeyProtected"] = key.Length > 0 ? GoogleConnection.Protect(key) : ""
            };
        }

        var root = new JsonObject
        {
            ["activeProvider"] = ActiveProvider.ToString(),
            ["includeHrmContext"] = IncludeHrmContext,
            ["fastMode"] = FastMode,
            ["providers"] = providersObj
        };
        ClientPreferences.WriteFile(filePath, Encoding.UTF8.GetBytes(root.ToJsonString(new JsonSerializerOptions { WriteIndented = true })));
    }
}
