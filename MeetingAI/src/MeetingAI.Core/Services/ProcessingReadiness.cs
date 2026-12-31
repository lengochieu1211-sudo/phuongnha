using MeetingAI.Core.Models;

namespace MeetingAI.Core.Services;

/// <summary>Preflight checks only configuration already saved locally. Never calls a provider or changes settings.</summary>
public static class ProcessingReadiness
{
    public static string SpeechName(SttProviderType speech)=>speech switch
    {
        SttProviderType.LocalWhisper=>"Whisper Offline",
        SttProviderType.GeminiAudio=>"Google Gemini Audio",
        SttProviderType.OpenAIWhisper=>"OpenAI STT",
        SttProviderType.GroqWhisper=>"Groq STT",
        _=>"Custom STT API"
    };
    public static string? Check(AppSettings settings,SttProviderType speech,LlmProviderType summary,bool transcribe,bool summarize)
    {
        if(transcribe)
        {
            LlmProviderType? source=speech switch
            {
                SttProviderType.GeminiAudio=>LlmProviderType.Gemini,
                SttProviderType.OpenAIWhisper=>LlmProviderType.OpenAI,
                SttProviderType.GroqWhisper=>LlmProviderType.Groq,
                _=>null
            };
            if(source is LlmProviderType p&&string.IsNullOrWhiteSpace(settings.GetProviderConfig(p).ApiKey))
                return $"Chưa có API Key {SpeechName(speech)}. Vào Cài đặt AI & API Key, nhập khóa đúng nhà cung cấp rồi Lưu.";
            if(speech==SttProviderType.CustomOpenAIWhisper&&!IsHttpEndpoint(settings.CustomSttBaseUrl))
                return "Địa chỉ Custom STT chưa hợp lệ. Kiểm tra URL trong Cài đặt → Lời thoại & Whisper.";
        }
        if(summarize&&summary!=LlmProviderType.OfflineBuiltIn)
        {
            var cfg=settings.GetProviderConfig(summary);
            if(!ProviderConfig.IsLocalProvider(summary)&&string.IsNullOrWhiteSpace(cfg.ApiKey))
                return $"Chưa có API Key {ProviderConfig.GetDisplayName(summary)}. Nhập khóa và Lưu trước khi phân tích.";
            if(!IsHttpEndpoint(cfg.BaseUrl))return $"Địa chỉ API {ProviderConfig.GetDisplayName(summary)} chưa hợp lệ. Kiểm tra trong Cài đặt.";
        }
        return null;
    }
    private static bool IsHttpEndpoint(string? value)=>Uri.TryCreate(value,UriKind.Absolute,out var uri)&&
        (uri.Scheme==Uri.UriSchemeHttps||uri.Scheme==Uri.UriSchemeHttp)&&string.IsNullOrEmpty(uri.UserInfo);
}
