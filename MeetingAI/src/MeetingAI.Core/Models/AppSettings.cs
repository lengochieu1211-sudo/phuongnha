namespace MeetingAI.Core.Models;

public sealed class AppSettings
{
    public LlmProviderType ActiveLlmProvider { get; set; } = LlmProviderType.OfflineBuiltIn;
    public Dictionary<LlmProviderType, ProviderConfig> Providers { get; set; } = CreateDefaultProviders();

    // Speech-to-Text settings
    public SttProviderType ActiveSttProvider { get; set; } = SttProviderType.LocalWhisper;
    public string SttModel { get; set; } = "whisper-1";
    public string SttLanguage { get; set; } = "auto";
    public string CustomSttBaseUrl { get; set; } = "http://localhost:8000/v1";
    public string CustomSttApiKey { get; set; } = string.Empty;
    public string LocalWhisperModelPath { get; set; } = string.Empty;
    public string SttInitialPrompt { get; set; } = string.Empty;

    // Audio settings
    public RecordingMode RecordingMode { get; set; } = RecordingMode.Both;
    public string? SelectedOutputDeviceId { get; set; }
    public string? SelectedMicDeviceId { get; set; }
    public float SystemGain { get; set; } = 1.0f;
    public float MicGain { get; set; } = 1.15f;

    // Summary settings
    public string DefaultTemplateId { get; set; } = "phanvu";
    public string CustomSummaryPrompt { get; set; } = string.Empty;
    public string SummaryLanguage { get; set; } = "vi";
    public double Temperature { get; set; } = 0.2;

    // App behavior
    public string Theme { get; set; } = "dark";
    public bool QuickGuideCompleted { get; set; }
    public bool AssistantEnabled { get; set; } = true;
    public bool AssistantAlertsEnabled { get; set; } = true;
    public bool AssistantVoiceEnabled { get; set; }
    public bool AutoSummarizeAfterTranscribe { get; set; } = true;
    public bool MinimizeToTray { get; set; } = true;

    public ProviderConfig GetProviderConfig(LlmProviderType provider)
    {
        if (!Providers.TryGetValue(provider, out var cfg) || cfg == null)
        {
            cfg = new ProviderConfig
            {
                Provider = provider,
                BaseUrl = ProviderConfig.GetDefaultBaseUrl(provider),
                SelectedModel = ProviderConfig.GetDefaultModel(provider)
            };
            Providers[provider] = cfg;
        }
        if (string.IsNullOrWhiteSpace(cfg.BaseUrl))
        {
            cfg.BaseUrl = ProviderConfig.GetDefaultBaseUrl(provider);
        }
        if (string.IsNullOrWhiteSpace(cfg.SelectedModel))
        {
            cfg.SelectedModel = ProviderConfig.GetDefaultModel(provider);
        }
        return cfg;
    }

    public static Dictionary<LlmProviderType, ProviderConfig> CreateDefaultProviders()
    {
        var dict = new Dictionary<LlmProviderType, ProviderConfig>();
        foreach (LlmProviderType provider in Enum.GetValues<LlmProviderType>())
        {
            dict[provider] = new ProviderConfig
            {
                Provider = provider,
                BaseUrl = ProviderConfig.GetDefaultBaseUrl(provider),
                SelectedModel = ProviderConfig.GetDefaultModel(provider)
            };
        }
        return dict;
    }

    public void EnsureAllProvidersExist()
    {
        Providers ??= new Dictionary<LlmProviderType, ProviderConfig>();
        foreach (LlmProviderType provider in Enum.GetValues<LlmProviderType>())
        {
            _ = GetProviderConfig(provider);
        }
    }
}
