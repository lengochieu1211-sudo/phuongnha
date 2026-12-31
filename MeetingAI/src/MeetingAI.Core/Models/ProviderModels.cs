using System.Text.Json.Serialization;

namespace MeetingAI.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LlmProviderType
{
    OfflineBuiltIn,
    OpenAI,
    Gemini,
    Claude,
    Groq,
    DeepSeek,
    OpenRouter,
    Ollama,
    CustomOpenAI
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SttProviderType
{
    OpenAIWhisper,
    GroqWhisper,
    GeminiAudio,
    LocalWhisper,
    CustomOpenAIWhisper
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RecordingMode
{
    Both,
    SystemOnly,
    MicOnly
}

public sealed class AudioDeviceInfo
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsDefault { get; set; }
    public bool IsLoopback { get; set; }
}

public sealed class ModelInfo
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? ContextInfo { get; set; }
}

public sealed class ProviderConfig
{
    public LlmProviderType Provider { get; set; }
    public string ApiKey { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = string.Empty;
    public string SelectedModel { get; set; } = string.Empty;
    public List<ModelInfo> CachedModels { get; set; } = new();

    public static bool IsLocalProvider(LlmProviderType provider) =>
        provider is LlmProviderType.OfflineBuiltIn or LlmProviderType.Ollama or LlmProviderType.CustomOpenAI;

    public static string GetDefaultBaseUrl(LlmProviderType provider) => provider switch
    {
        LlmProviderType.OfflineBuiltIn => "local://builtin",
        LlmProviderType.OpenAI => "https://api.openai.com/v1",
        LlmProviderType.Gemini => "https://generativelanguage.googleapis.com/v1beta",
        LlmProviderType.Claude => "https://api.anthropic.com/v1",
        LlmProviderType.Groq => "https://api.groq.com/openai/v1",
        LlmProviderType.DeepSeek => "https://api.deepseek.com/v1",
        LlmProviderType.OpenRouter => "https://openrouter.ai/api/v1",
        LlmProviderType.Ollama => "http://localhost:11434/v1",
        LlmProviderType.CustomOpenAI => "http://localhost:1234/v1",
        _ => "https://api.openai.com/v1"
    };

    public static string GetDefaultModel(LlmProviderType provider) => provider switch
    {
        LlmProviderType.OfflineBuiltIn => "offline-vietnamese-nlp-v1",
        LlmProviderType.OpenAI => "gpt-4o-mini",
        LlmProviderType.Gemini => "gemini-3.5-flash-lite",
        LlmProviderType.Claude => "claude-sonnet-4-20250514",
        LlmProviderType.Groq => "llama-3.3-70b-versatile",
        LlmProviderType.DeepSeek => "deepseek-chat",
        LlmProviderType.OpenRouter => "openai/gpt-4o-mini",
        LlmProviderType.Ollama => "llama3.1",
        LlmProviderType.CustomOpenAI => "local-model",
        _ => "gpt-4o-mini"
    };

    public static string GetDisplayName(LlmProviderType provider) => provider switch
    {
        LlmProviderType.OfflineBuiltIn => "Nội bộ Offline (Không cần API)",
        LlmProviderType.OpenAI => "OpenAI (ChatGPT)",
        LlmProviderType.Gemini => "Google Gemini",
        LlmProviderType.Claude => "Anthropic Claude",
        LlmProviderType.Groq => "Groq Cloud",
        LlmProviderType.DeepSeek => "DeepSeek",
        LlmProviderType.OpenRouter => "OpenRouter",
        LlmProviderType.Ollama => "Ollama (Local LLM)",
        LlmProviderType.CustomOpenAI => "LM Studio / Custom OpenAI",
        _ => provider.ToString()
    };
}

public sealed class LocalWhisperModelCatalogItem
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string SizeLabel { get; set; } = string.Empty;
    public string QualityNote { get; set; } = string.Empty;
    public string DownloadUrl { get; set; } = string.Empty;
    public bool IsDownloaded { get; set; }
    public string? LocalPath { get; set; }
}
