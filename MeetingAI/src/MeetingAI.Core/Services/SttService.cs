using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MeetingAI.Core.Interfaces;
using MeetingAI.Core.Models;
using Whisper.net;

namespace MeetingAI.Core.Services;

/// <summary>Estimates recognition time from measured work in this run, excluding resumed chunks.</summary>
public sealed class RecognitionEta
{
    private readonly System.Diagnostics.Stopwatch _clock=System.Diagnostics.Stopwatch.StartNew();
    private readonly double _total,_resumed;
    private double _maxPosition;
    public RecognitionEta(IReadOnlyList<AudioChunkInfo> chunks,int completed)
    {
        _total=chunks.Sum(c=>c.DurationSeconds);
        _resumed=chunks.Take(completed).Sum(c=>c.DurationSeconds);_maxPosition=_resumed;
    }
    public string At(double position)
    {
        if(double.IsFinite(position))_maxPosition=Math.Max(_maxPosition,Math.Min(position,_total));
        return Describe(_total,_resumed,_maxPosition,_clock.Elapsed.TotalSeconds);
    }
    public static string Describe(double total,double resumed,double position,double elapsed)
    {
        if(!double.IsFinite(total)||!double.IsFinite(resumed)||!double.IsFinite(position)||!double.IsFinite(elapsed)||
           total<=0||resumed<0||position<resumed||position>total+.01||elapsed<0)return "";
        position=Math.Min(position,total);
        int percent=(int)Math.Floor(position/total*100);
        if(position>=total-.001)return " · Nhận diện 100% · đang hoàn tất";
        double processed=position-resumed;
        if(elapsed<5||processed<10)return $" · Nhận diện {percent}% · đang đo tốc độ";
        double seconds=(total-position)*elapsed/processed;
        if(!double.IsFinite(seconds)||seconds>86400*7)return $" · Nhận diện {percent}% · chưa đủ dữ liệu ước tính";
        return $" · Nhận diện {percent}% · còn khoảng {Math.Max(1,Math.Ceiling(seconds/60)):0} phút (ước tính STT)";
    }
}

public sealed class TranscriptionResult
{
    public List<TranscriptSegment> Segments { get; set; } = new();
    public string FullText { get; set; } = string.Empty;
    public string EngineDescription { get; set; } = string.Empty;
    public string Language { get; set; } = "vi";
}

public sealed class SttService
{
    private static readonly Regex TimestampLineRegex = new(
        @"^\s*\[?(\d{1,2}):(\d{2})(?::(\d{2}))?\]?\s*[-–:]?\s*(.+)$",
        RegexOptions.Compiled);

    private readonly HttpClient _http;
    private readonly IWhisperChunkRunner? _localRunner;

    public SttService(HttpClient? httpClient = null, IWhisperChunkRunner? localRunner = null)
    {
        _http = httpClient ?? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(15) };
        _localRunner = localRunner;
    }

    public async Task<TranscriptionResult> TranscribeAsync(
        string audioFilePath,
        AppSettings settings,
        IAudioRecorder? audioConverter = null,
        Action<string>? onProgress = null,
        CancellationToken ct = default,
        string? checkpointPath = null)
    {
        if (string.IsNullOrWhiteSpace(audioFilePath) || !File.Exists(audioFilePath))
            throw new FileNotFoundException("Không tìm thấy file âm thanh để chuyển sang văn bản.", audioFilePath);

        return settings.ActiveSttProvider switch
        {
            SttProviderType.OpenAIWhisper => await TranscribeOpenAiCompatibleAsync(
                audioFilePath,
                baseUrl: settings.GetProviderConfig(LlmProviderType.OpenAI).BaseUrl,
                apiKey: settings.GetProviderConfig(LlmProviderType.OpenAI).ApiKey,
                model: ResolveOpenAiSttModel(settings.SttModel),
                language: settings.SttLanguage,
                initialPrompt: settings.SttInitialPrompt,
                providerLabel: "OpenAI Speech-to-Text",
                audioConverter: audioConverter,
                onProgress: onProgress,
                ct: ct, checkpointPath: checkpointPath),

            SttProviderType.GroqWhisper => await TranscribeOpenAiCompatibleAsync(
                audioFilePath,
                baseUrl: settings.GetProviderConfig(LlmProviderType.Groq).BaseUrl,
                apiKey: settings.GetProviderConfig(LlmProviderType.Groq).ApiKey,
                model: ResolveGroqSttModel(settings.SttModel),
                language: settings.SttLanguage,
                initialPrompt: settings.SttInitialPrompt,
                providerLabel: "Groq Whisper",
                audioConverter: audioConverter,
                onProgress: onProgress,
                ct: ct, checkpointPath: checkpointPath),

            SttProviderType.CustomOpenAIWhisper => await TranscribeOpenAiCompatibleAsync(
                audioFilePath,
                baseUrl: settings.CustomSttBaseUrl,
                apiKey: settings.CustomSttApiKey,
                model: string.IsNullOrWhiteSpace(settings.SttModel) ? "whisper-1" : settings.SttModel.Trim(),
                language: settings.SttLanguage,
                initialPrompt: settings.SttInitialPrompt,
                providerLabel: "Custom STT API",
                audioConverter: audioConverter,
                onProgress: onProgress,
                ct: ct, checkpointPath: checkpointPath),

            SttProviderType.GeminiAudio => await TranscribeWithGeminiAudioAsync(
                audioFilePath,
                settings,
                audioConverter,
                onProgress,
                ct, checkpointPath),

            SttProviderType.LocalWhisper => await TranscribeWithLocalWhisperAsync(
                audioFilePath,
                settings,
                audioConverter,
                onProgress,
                ct,
                checkpointPath),

            _ => throw new NotSupportedException($"STT provider '{settings.ActiveSttProvider}' không được hỗ trợ.")
        };
    }

    private static string ResolveOpenAiSttModel(string? configured)
    {
        var m = configured?.Trim();
        if (string.IsNullOrWhiteSpace(m) ||
            m.Contains("gemini", StringComparison.OrdinalIgnoreCase) ||
            m.Contains("large-v3", StringComparison.OrdinalIgnoreCase))
        {
            return "whisper-1";
        }
        return m;
    }

    private static string ResolveGroqSttModel(string? configured)
    {
        var m = configured?.Trim();
        if (string.IsNullOrWhiteSpace(m) ||
            m.Equals("whisper-1", StringComparison.OrdinalIgnoreCase) ||
            !m.Contains("whisper", StringComparison.OrdinalIgnoreCase))
        {
            return "whisper-large-v3-turbo";
        }
        return m;
    }

    private async Task<TranscriptionResult> TranscribeOpenAiCompatibleAsync(
        string audioFilePath,
        string baseUrl,
        string apiKey,
        string model,
        string language,
        string? initialPrompt,
        string providerLabel,
        IAudioRecorder? audioConverter,
        Action<string>? onProgress,
        CancellationToken ct, string? checkpointPath)
    {
        if (providerLabel != "Custom STT API" && string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException($"Vui lòng nhập API Key cho {providerLabel} trong phần Cài đặt.");

        var tempDir = Path.Combine(Path.GetTempPath(), "MeetingAI_stt_" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var (source, chunks) = PrepareChunksForUpload(audioFilePath, tempDir, maxChunkBytes: 18 * 1024 * 1024, audioConverter, onProgress, ct);
            var fullParts = new List<string>();
            var endpoint = $"{baseUrl.TrimEnd('/')}/audio/transcriptions";
            var checkpoint = await LoadCloudCheckpointAsync(checkpointPath,audioFilePath,source,chunks,providerLabel,endpoint,model,language,initialPrompt,ct);
            var allSegments = checkpoint.Segments;
            var eta=new RecognitionEta(chunks,checkpoint.CompletedChunks);
            bool supportsVerboseJson = model.Contains("whisper", StringComparison.OrdinalIgnoreCase);

            for (int i = checkpoint.CompletedChunks; i < chunks.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var chunk = chunks[i];
                var first = allSegments.Count;
                WavUtils.MaterializeWhisperChunk(source,chunk,ct);
                onProgress?.Invoke($"Đang chuyển tiếng sang text phần {i + 1}/{chunks.Count} ({providerLabel} - {model})"+eta.At(chunk.StartOffsetSeconds));

                var fileBytes = await File.ReadAllBytesAsync(chunk.FilePath, ct);
                var fileName = Path.GetFileName(chunk.FilePath);
                var mimeType = GetMimeType(chunk.FilePath);

                var body = await SendCloudRequestAsync(() =>
                {
                    var form = new MultipartFormDataContent();
                    var fileContent = new ByteArrayContent(fileBytes);
                    fileContent.Headers.ContentType = new MediaTypeHeaderValue(mimeType);
                    form.Add(fileContent, "file", fileName);
                    form.Add(new StringContent(model), "model");
                    form.Add(new StringContent(supportsVerboseJson ? "verbose_json" : "json"), "response_format");

                    if (!string.IsNullOrWhiteSpace(language) && !string.Equals(language, "auto", StringComparison.OrdinalIgnoreCase))
                    {
                        form.Add(new StringContent(language.Trim()), "language");
                    }
                    if (!string.IsNullOrWhiteSpace(initialPrompt))
                    {
                        form.Add(new StringContent(initialPrompt.Trim()), "prompt");
                    }

                    var req = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = form };
                    if (!string.IsNullOrWhiteSpace(apiKey))
                    {
                        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
                    }
                    return req;
                }, providerLabel, onProgress, ct);

                using var doc = ParseCloudJson(body);
                if (doc.RootElement.TryGetProperty("segments", out var segArr) && segArr.ValueKind == JsonValueKind.Array && segArr.GetArrayLength() > 0)
                {
                    foreach (var s in segArr.EnumerateArray())
                    {
                        var start = (s.TryGetProperty("start", out var st) ? st.GetDouble() : 0) + chunk.StartOffsetSeconds;
                        var end = (s.TryGetProperty("end", out var en) ? en.GetDouble() : 0) + chunk.StartOffsetSeconds;
                        var txt = (s.TryGetProperty("text", out var tx) ? tx.GetString() : "")?.Trim() ?? string.Empty;
                        if (!string.IsNullOrWhiteSpace(txt))
                        {
                            allSegments.Add(new TranscriptSegment { StartSeconds = start, EndSeconds = Math.Max(end, start + 0.5), Text = txt });
                        }
                    }
                }
                else if (doc.RootElement.TryGetProperty("text", out var textProp))
                {
                    var txt = textProp.GetString()?.Trim() ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(txt))
                    {
                        allSegments.Add(new TranscriptSegment
                        {
                            StartSeconds = chunk.StartOffsetSeconds,
                            EndSeconds = chunk.StartOffsetSeconds + Math.Max(1, chunk.DurationSeconds),
                            Text = txt
                        });
                        fullParts.Add(txt);
                    }
                }
                else if (!doc.RootElement.TryGetProperty("segments", out var emptySegments) || emptySegments.ValueKind != JsonValueKind.Array)
                    throw new InvalidOperationException("API nhận diện không trả về lời thoại hợp lệ.");
                CompleteCloudChunk(checkpoint,checkpointPath,chunk,chunks.Count,first,i);
                onProgress?.Invoke($"Đã lưu phần {i + 1}/{chunks.Count}"+eta.At(chunk.StartOffsetSeconds+chunk.DurationSeconds));
            }

            ct.ThrowIfCancellationRequested();
            NormalizeSegmentEndTimes(allSegments);
            var formatted = FormatSegmentsToTranscript(allSegments, fullParts);
            return new TranscriptionResult
            {
                Segments = allSegments,
                FullText = formatted,
                EngineDescription = $"{providerLabel} ({model})",
                Language = language
            };
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    private async Task<TranscriptionResult> TranscribeWithGeminiAudioAsync(
        string audioFilePath,
        AppSettings settings,
        IAudioRecorder? audioConverter,
        Action<string>? onProgress,
        CancellationToken ct, string? checkpointPath)
    {
        var geminiCfg = settings.GetProviderConfig(LlmProviderType.Gemini);
        if (string.IsNullOrWhiteSpace(geminiCfg.ApiKey))
            throw new InvalidOperationException("Vui lòng nhập Google Gemini API Key trong phần Cài đặt để dùng Gemini chuyển tiếng sang text.");

        var model = !string.IsNullOrWhiteSpace(settings.SttModel) && settings.SttModel.Contains("gemini", StringComparison.OrdinalIgnoreCase)
            ? settings.SttModel.Trim()
            : (!string.IsNullOrWhiteSpace(geminiCfg.SelectedModel) ? geminiCfg.SelectedModel.Trim() : ProviderConfig.GetDefaultModel(LlmProviderType.Gemini));

        var cleanModel = model.StartsWith("models/", StringComparison.OrdinalIgnoreCase)
            ? model["models/".Length..]
            : model;

        var baseUrl = (string.IsNullOrWhiteSpace(geminiCfg.BaseUrl)
            ? ProviderConfig.GetDefaultBaseUrl(LlmProviderType.Gemini)
            : geminiCfg.BaseUrl).TrimEnd('/');

        var tempDir = Path.Combine(Path.GetTempPath(), "MeetingAI_gemini_stt_" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var (source, chunks) = PrepareChunksForUpload(audioFilePath, tempDir, maxChunkBytes: 11 * 1024 * 1024, audioConverter, onProgress, ct);
            var checkpoint = await LoadCloudCheckpointAsync(checkpointPath,audioFilePath,source,chunks,"Gemini Audio",baseUrl,cleanModel,settings.SttLanguage,settings.SttInitialPrompt,ct);
            var allSegments = checkpoint.Segments;
            var eta=new RecognitionEta(chunks,checkpoint.CompletedChunks);
            var fallbackParts = new List<string>();

            var langHint = settings.SttLanguage switch
            {
                "vi" => "tiếng Việt (giữ nguyên các thuật ngữ tiếng Anh chuyên ngành nếu có)",
                "en" => "English",
                "ja" => "Japanese",
                "ko" => "Korean",
                "zh" => "Chinese",
                "auto" or "" => "nguyên văn ngôn ngữ từng câu người nói sử dụng (Việt, Anh, Nhật, Trung, Hàn hoặc ngôn ngữ khác), không dịch",
                _ => $"ngôn ngữ mã {settings.SttLanguage}, giữ nguyên lời nói, không dịch"
            };

            for (int i = checkpoint.CompletedChunks; i < chunks.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var chunk = chunks[i];
                var first = allSegments.Count;
                WavUtils.MaterializeWhisperChunk(source,chunk,ct);
                onProgress?.Invoke($"Đang chuyển âm thanh bằng Gemini ({cleanModel}) - phần {i + 1}/{chunks.Count}"+eta.At(chunk.StartOffsetSeconds));

                var audioBytes = await File.ReadAllBytesAsync(chunk.FilePath, ct);
                var b64 = Convert.ToBase64String(audioBytes);
                var mimeType = GetMimeType(chunk.FilePath);

                var prompt = $"""
                    Hãy chuyển đổi toàn bộ nội dung lời nói trong file ghi âm cuộc họp này thành văn bản chính xác theo ngôn ngữ {langHint}.
                    Yêu cầu:
                    - Ghi chép đầy đủ, trung thực, không tóm tắt, không thêm lời mở đầu hay giải thích.
                    - Nếu phân biệt được nhiều người nói, ghi nhãn ngắn gọn như "Người nói 1:", "Người nói 2:".
                    - Ghi mốc thời gian ở đầu mỗi đoạn theo định dạng [MM:SS] Nội dung lời nói.
                    - Nếu không chắc chữ nào, ghi [nghe không rõ]; không tự đoán tên riêng, số liệu.
                    - Nhãn người nói chỉ khi phân biệt được giọng, không suy đoán danh tính.
                    Từ khóa gợi ý (chỉ dùng khi thật sự nghe thấy): {settings.SttInitialPrompt}
                    """;

                var payload = new JsonObject
                {
                    ["contents"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["role"] = "user",
                            ["parts"] = new JsonArray
                            {
                                new JsonObject { ["text"] = prompt },
                                new JsonObject
                                {
                                    ["inlineData"] = new JsonObject
                                    {
                                        ["mimeType"] = mimeType,
                                        ["data"] = b64
                                    }
                                }
                            }
                        }
                    },
                    ["generationConfig"] = new JsonObject
                    {
                        ["temperature"] = 0.0
                    }
                };

                var payloadJson = payload.ToJsonString();
                var url = $"{baseUrl}/models/{Uri.EscapeDataString(cleanModel)}:generateContent";

                var body = await SendCloudRequestAsync(() =>
                {
                    var req = new HttpRequestMessage(HttpMethod.Post, url)
                    {
                        Content = new StringContent(payloadJson, Encoding.UTF8, "application/json")
                    };
                    req.Headers.TryAddWithoutValidation("x-goog-api-key", geminiCfg.ApiKey.Trim());
                    return req;
                }, "Gemini Audio", onProgress, ct);

                using var doc = ParseCloudJson(body);
                if (!doc.RootElement.TryGetProperty("candidates", out var candidates) || candidates.GetArrayLength() == 0)
                    throw new InvalidOperationException("Gemini Audio không trả về kết quả (có thể do bộ lọc nội dung hoặc file âm thanh bị lỗi).");

                var firstCandidate = candidates[0];
                // A non-STOP finish can return partial text with HTTP 200. Never
                // silently save that as the complete meeting transcript.
                if (firstCandidate.TryGetProperty("finishReason", out var finish) &&
                    finish.ValueKind == JsonValueKind.String &&
                    finish.GetString() is string reasonCode &&
                    reasonCode is not ("STOP" or "FINISH_REASON_UNSPECIFIED"))
                    throw new InvalidOperationException($"Gemini Audio chưa hoàn tất nhận diện phần {i + 1}/{chunks.Count} (Lý do: {SafeFinishReason(reasonCode)}). Hãy thử lại hoặc chọn model khác. Bản ghi gốc vẫn được giữ.");
                if (!firstCandidate.TryGetProperty("content", out var contentEl) ||
                    !contentEl.TryGetProperty("parts", out var parts) ||
                    parts.ValueKind != JsonValueKind.Array)
                {
                    var reason = firstCandidate.TryGetProperty("finishReason", out var fr) && fr.ValueKind==JsonValueKind.String ? SafeFinishReason(fr.GetString()) : "UNKNOWN";
                    throw new InvalidOperationException($"Gemini Audio không thể chuyển âm thanh đoạn này (Lý do: {reason}).");
                }

                var textOut = new StringBuilder();
                foreach (var p in parts.EnumerateArray())
                {
                    if (p.TryGetProperty("thought", out var isThought) && isThought.ValueKind == JsonValueKind.True)
                        continue;
                    if (p.TryGetProperty("text", out var t))
                        textOut.Append(t.GetString());
                }

                var rawText = textOut.ToString().Trim();
                ParseTimestampedLines(rawText, chunk.StartOffsetSeconds, chunk.DurationSeconds, allSegments, fallbackParts);
                foreach (var segment in allSegments.Skip(first))
                {
                    var speaker = Regex.Match(segment.Text, @"^(Người nói|Speaker)\s*(\d+)\s*:\s*(.+)$", RegexOptions.IgnoreCase);
                    if (speaker.Success)
                    {
                        segment.Speaker = $"Người nói {speaker.Groups[2].Value}" + (chunks.Count > 1 ? $" (phần {i + 1})" : "");
                        segment.SpeakerInferred = true;
                        segment.Text = speaker.Groups[3].Value.Trim();
                    }
                    segment.NeedsReview = segment.NeedsReview || Regex.IsMatch(segment.Text, @"\[(nghe không rõ|inaudible|unclear)\]", RegexOptions.IgnoreCase)
                        || chunks.Count > 1 && segment.SpeakerInferred;
                }
                CompleteCloudChunk(checkpoint,checkpointPath,chunk,chunks.Count,first,i);
                onProgress?.Invoke($"Đã lưu phần {i + 1}/{chunks.Count}"+eta.At(chunk.StartOffsetSeconds+chunk.DurationSeconds));
            }

            ct.ThrowIfCancellationRequested();
            NormalizeSegmentEndTimes(allSegments);
            return new TranscriptionResult
            {
                Segments = allSegments,
                FullText = FormatSegmentsToTranscript(allSegments, fallbackParts),
                EngineDescription = $"Google Gemini Audio ({cleanModel})",
                Language = settings.SttLanguage
            };
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    private async Task<TranscriptionResult> TranscribeWithLocalWhisperAsync(
        string audioFilePath,
        AppSettings settings,
        IAudioRecorder? audioConverter,
        Action<string>? onProgress,
        CancellationToken ct,
        string? checkpointPath)
    {
        var modelPath = settings.LocalWhisperModelPath;
        if (string.IsNullOrWhiteSpace(modelPath) || !File.Exists(modelPath))
            throw new InvalidOperationException("Chưa chọn hoặc chưa tải model Whisper Offline (.bin). Vui lòng vào Cài đặt -> Speech-to-Text để tải hoặc chọn file model.");

        if (Path.GetFileName(modelPath).Contains(".en", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(settings.SttLanguage, "en", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Model .en chỉ hỗ trợ tiếng Anh; hãy chọn model Whisper đa ngôn ngữ cho tiếng Việt, Nhật, Trung, Hàn hoặc chế độ tự động.");
        onProgress?.Invoke("Đang kiểm tra model Whisper cục bộ...");
        await LocalWhisperManager.VerifyOfficialModelAsync(modelPath, ct: ct);
        var tempDir = Path.Combine(Path.GetTempPath(), "MeetingAI_whisper_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var wav16k = Path.Combine(tempDir, "input_16k.wav");
            onProgress?.Invoke("Đang chuẩn hóa âm thanh 16kHz cho Whisper Offline...");

            // Already normalized native WAV: avoid creating a second multi-hour full file.
            // Validate the full PCM payload, never bypass conversion of other WAV formats.
            if (CanUseNativePcmDirectly(audioFilePath))
                wav16k = audioFilePath;
            else
                NormalizeInputWav(audioFilePath, wav16k, audioConverter, ct);

            var legacyFingerprint = await SpeechCheckpoint.GetFingerprintAsync(audioFilePath, modelPath, settings.SttLanguage, settings.SttInitialPrompt, ct);
            var legacyPlan = WavUtils.PlanWhisperChunks(wav16k,tempDir,300,ct);
            var legacyCheckpoint = SpeechCheckpoint.Load(checkpointPath,legacyFingerprint,legacyPlan.Count,legacyPlan);
            // Keep in-flight five-minute checkpoints compatible. New recordings
            // longer than 15 minutes use two-minute parts for earlier recovery.
            int chunkSeconds = WavUtils.GetDurationSeconds(wav16k)>900 && legacyCheckpoint.CompletedChunks==0 ? 120 : 300;
            var chunks = chunkSeconds==300?legacyPlan:WavUtils.PlanWhisperChunks(wav16k,tempDir,chunkSeconds,ct);
            var fingerprint = SpeechCheckpoint.ForChunkDuration(legacyFingerprint,chunkSeconds);
            var checkpoint = chunkSeconds==300?legacyCheckpoint:SpeechCheckpoint.Load(checkpointPath,fingerprint,chunks.Count,chunks);
            if(chunks.Count>1)onProgress?.Invoke($"Whisper Offline: tự chia {chunks.Count} phần, tối đa {chunkSeconds/60} phút/phần. Giữ nguyên bản ghi gốc.");
            var segments = checkpoint.Segments;
            var detectedLanguages = new HashSet<string>(checkpoint.Languages, StringComparer.OrdinalIgnoreCase);
            if (checkpoint.CompletedChunks == chunks.Count)
                onProgress?.Invoke($"Đã nhận diện đủ {chunks.Count}/{chunks.Count} phần; đang khôi phục kết quả đã lưu.");
            else if (checkpoint.CompletedChunks > 0)
                onProgress?.Invoke($"Tiếp tục từ phần {checkpoint.CompletedChunks + 1}/{chunks.Count}; các phần đã lưu được giữ nguyên.");
            if (checkpoint.CompletedChunks < chunks.Count)
                onProgress?.Invoke($"Đang nạp model Whisper Offline ({Path.GetFileName(modelPath)})...");
            using var factory = _localRunner == null && checkpoint.CompletedChunks < chunks.Count ? WhisperFactory.FromPath(modelPath) : null;
            int threads = Math.Clamp(Environment.ProcessorCount - 1, 2, 8);
            var eta=new RecognitionEta(chunks,checkpoint.CompletedChunks);
            for (int i = checkpoint.CompletedChunks; i < chunks.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var chunk = chunks[i];
                onProgress?.Invoke($"Whisper Offline: bắt đầu phần {i + 1}/{chunks.Count}"+eta.At(chunk.StartOffsetSeconds));
                ct.ThrowIfCancellationRequested();
                WavUtils.MaterializeWhisperChunk(wav16k,chunk,ct);
                var recognitionPath = WavUtils.PrepareQuietSpeechChunk(chunk.FilePath, Path.Combine(tempDir, $"speech_boost_{i:D3}.wav"), out var quality, ct);
                if (quality.IsQuiet)
                {
                    onProgress?.Invoke($"Âm thanh nhỏ: tăng {20 * Math.Log10(quality.Gain):F1} dB trên bản nhận diện tạm (giữ file gốc).");
                    AppLogger.Info($"Whisper quiet chunk {i + 1}: boost {20 * Math.Log10(quality.Gain):F1} dB.");
                }
                var chunkSegments = new List<TranscriptSegment>();
                void AddSegment(WhisperChunkSegment seg)
                {
                    var txt = seg.Text.Trim();
                    if (string.IsNullOrWhiteSpace(txt) ||
                        txt.Equals("[BLANK_AUDIO]", StringComparison.OrdinalIgnoreCase) ||
                        txt.Equals("(BLANK_AUDIO)", StringComparison.OrdinalIgnoreCase)) return;
                    double start = Math.Clamp(seg.Start, 0, chunk.DurationSeconds);
                    double end = Math.Clamp(seg.End, start, chunk.DurationSeconds);
                    if (!double.IsFinite(start) || !double.IsFinite(end) || end <= start) return;
                    if (!string.IsNullOrWhiteSpace(seg.Language)) detectedLanguages.Add(seg.Language);
                    chunkSegments.Add(new TranscriptSegment
                    {
                        StartSeconds = chunk.StartOffsetSeconds + start,
                        EndSeconds = chunk.StartOffsetSeconds + end,
                        Text = txt,
                        NeedsReview = seg.NeedsReview || WavUtils.HasConstantPcmInterval(chunk.FilePath, start, end, ct) || Regex.IsMatch(txt, @"\[(inaudible|unclear|nghe không rõ)\]", RegexOptions.IgnoreCase)
                    });
                    onProgress?.Invoke($"Whisper Offline: phần {i + 1}/{chunks.Count} · {FormatTimestamp(chunk.StartOffsetSeconds + seg.End)}"+eta.At(chunk.StartOffsetSeconds+Math.Clamp(seg.End,0,chunk.DurationSeconds)));
                }
                if (_localRunner != null)
                {
                    onProgress?.Invoke($"Whisper Offline: xử lý phần {i + 1}/{chunks.Count} trong tiến trình độc lập...");
                    var request = new WhisperChunkRequest(modelPath, recognitionPath, settings.SttLanguage, settings.SttInitialPrompt, threads);
                    var result = _localRunner is WhisperProcessRunner processRunner
                        ? await processRunner.RunAsync(request, ct, progress =>
                        {
                            var status = progress.Percent is int percent ? $"{percent}%" : "đang nạp model / chờ tiến độ";
                            onProgress?.Invoke($"Whisper Offline: phần {i + 1}/{chunks.Count} · {status} · {progress.Elapsed:hh\\:mm\\:ss}"+eta.At(chunk.StartOffsetSeconds+chunk.DurationSeconds*Math.Clamp(progress.Percent??0,0,99)/100d));
                        })
                        : await _localRunner.RunAsync(request, ct);
                    foreach (var seg in result) AddSegment(seg);
                }
                else
                {
                    var builder = factory!.CreateBuilder().WithThreads(threads).WithProbabilities();
                    if (!string.IsNullOrWhiteSpace(settings.SttLanguage) &&
                        !string.Equals(settings.SttLanguage, "auto", StringComparison.OrdinalIgnoreCase))
                        builder.WithLanguage(settings.SttLanguage.Trim());
                    else builder.WithLanguageDetection();
                    if (!string.IsNullOrWhiteSpace(settings.SttInitialPrompt))
                        builder.WithPrompt(settings.SttInitialPrompt.Trim());
                    using var processor = builder.Build();
                    await using var wavStream = File.OpenRead(recognitionPath);
                    await foreach (var seg in processor.ProcessAsync(wavStream, ct))
                        AddSegment(new(seg.Start.TotalSeconds, seg.End.TotalSeconds, seg.Text ?? "", seg.Language ?? "", LiveCaptionService.IsSuspectSegment(seg.Text, seg.Probability, seg.NoSpeechProbability)));
                }
                ct.ThrowIfCancellationRequested();
                segments.AddRange(chunkSegments);
                checkpoint.CompletedChunks = i + 1;
                checkpoint.Languages = detectedLanguages.ToList();
                checkpoint.Save(checkpointPath);
                onProgress?.Invoke($"Whisper Offline: đã lưu phần {i + 1}/{chunks.Count}"+eta.At(chunk.StartOffsetSeconds+chunk.DurationSeconds));
                if (recognitionPath != chunk.FilePath)
                {
                    try { File.Delete(recognitionPath); } catch (IOException) { }
                }
                if(chunk.IsTemporary) { try { File.Delete(chunk.FilePath); } catch(IOException) { } }
            }

            ct.ThrowIfCancellationRequested();
            NormalizeSegmentEndTimes(segments);
            return new TranscriptionResult
            {
                Segments = segments,
                FullText = FormatSegmentsToTranscript(segments, new List<string>()),
                EngineDescription = $"Whisper Offline ({Path.GetFileName(modelPath)})",
                Language = string.Equals(settings.SttLanguage, "auto", StringComparison.OrdinalIgnoreCase) && detectedLanguages.Count > 0
                    ? string.Join(", ", detectedLanguages.OrderBy(x => x)) : settings.SttLanguage
            };
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    private async Task<string> SendCloudRequestAsync(
        Func<HttpRequestMessage> requestFactory,
        string providerLabel,
        Action<string>? onProgress,
        CancellationToken ct)
    {
        // A speech POST may have been billed even if the response is lost. Retry only
        // after explicit user action; a valid checkpoint skips acknowledged chunks.
        const int maxBytes = 8 * 1024 * 1024;
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromMinutes(15));
        var token=deadline.Token;
        try
        {
            using var req=requestFactory();
            using var resp=await _http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,token);
            if(!resp.IsSuccessStatusCode)
            {
                string hint=(int)resp.StatusCode switch
                {
                    401=>"API Key không hợp lệ hoặc không đúng nhà cung cấp. Kiểm tra API Key và Base URL.",
                    403=>"API Key chưa được cấp quyền sử dụng model hoặc Speech-to-Text.",
                    404=>"Model hoặc phiên bản API không khả dụng. Tải danh sách model, chọn model hỗ trợ âm thanh và lưu.",
                    429=>"Hết hạn mức hoặc API đang quá tải. Kiểm tra quota trước khi bấm xử lý lại.",
                    413=>"Đoạn âm thanh vượt giới hạn API.",
                    400=>"Kiểm tra model, định dạng âm thanh và cấu hình API.",
                    502 or 503 or 504=>"API tạm lỗi. Chỉ xử lý lại khi sẵn sàng.",
                    _=>"Kiểm tra kết nối và cấu hình API."
                };
                throw new CloudSttHttpException($"[{providerLabel}] HTTP {(int)resp.StatusCode}: {hint} Không tự gửi lại; phần đã lưu được giữ.",resp.StatusCode);
            }
            if(resp.Content.Headers.ContentLength is > maxBytes)throw new InvalidDataException($"[{providerLabel}] Phản hồi vượt giới hạn 8 MiB.");
            await using var input=await resp.Content.ReadAsStreamAsync(token);
            using var buffer=new MemoryStream();var block=new byte[64*1024];
            while(true)
            {
                int n=await input.ReadAsync(block.AsMemory(),token);if(n==0)break;
                if(buffer.Length+n>maxBytes)throw new InvalidDataException($"[{providerLabel}] Phản hồi vượt giới hạn 8 MiB.");
                buffer.Write(block,0,n);
            }
            return Encoding.UTF8.GetString(buffer.ToArray());
        }
        catch(CloudSttHttpException ex){throw new HttpRequestException(ex.Message,null,ex.StatusCode);}
        catch(HttpRequestException){throw new HttpRequestException($"[{providerLabel}] Lỗi kết nối; chưa xác nhận kết quả phần đang gửi. Không tự gửi lại.");}
        catch(OperationCanceledException) when(!ct.IsCancellationRequested)
        {throw new HttpRequestException($"[{providerLabel}] Quá thời gian chờ; chưa xác nhận kết quả phần đang gửi. Không tự gửi lại.");}
    }

    private sealed class CloudSttHttpException : HttpRequestException
    {
        public CloudSttHttpException(string message,HttpStatusCode status):base(message,null,status){}
    }
    private static JsonDocument ParseCloudJson(string body)
    {
        try
        {
            var doc=JsonDocument.Parse(body);
            if(doc.RootElement.ValueKind==JsonValueKind.Object)return doc;
            doc.Dispose();throw new InvalidDataException("API nhận diện trả JSON không đúng cấu trúc.");
        }
        catch(JsonException){throw new InvalidDataException("API nhận diện trả JSON không hợp lệ. Bản ghi và phần đã lưu được giữ.");}
    }


    public static bool CanUseNativePcmDirectly(string path)
    {
        if (!string.Equals(Path.GetExtension(path), ".wav", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            var h = WavUtils.ReadHeader(path);
            if (h == null || h.AudioFormat != 1 || h.Channels != 1 ||
                h.SampleRate != 16000 || h.BitsPerSample != 16 ||
                h.DataLength <= 0 || h.DataLength % 2 != 0 ||
                h.DataOffset + h.DataLength != new FileInfo(path).Length) return false;
            using var fs = File.OpenRead(path);
            using var reader = new BinaryReader(fs);
            fs.Position = 4;
            if (reader.ReadUInt32() != fs.Length - 8) return false;
            fs.Position = h.DataOffset - 4;
            return reader.ReadUInt32() == h.DataLength;
        }
        catch (IOException) { return false; }
    }

    private static void NormalizeInputWav(string audioFilePath, string outputPath, IAudioRecorder? audioConverter, CancellationToken ct)
    {
        if (string.Equals(Path.GetExtension(audioFilePath), ".wav", StringComparison.OrdinalIgnoreCase))
        {
            try { WavUtils.ConvertWavTo16kMono(audioFilePath, outputPath, ct); return; }
            catch (InvalidDataException) when (audioConverter != null)
            {
                // Let Windows handle other supported WAV layouts, e.g. WAVE_FORMAT_EXTENSIBLE.
            }
        }

        ct.ThrowIfCancellationRequested();
        if (audioConverter != null)
        {
            if (audioConverter.TryConvertToWhisperWav(audioFilePath, outputPath, out var error, ct)) return;
            throw new InvalidDataException($"Không chuẩn hóa được âm thanh: {error ?? "Định dạng chưa được hỗ trợ."}");
        }

        throw new InvalidOperationException("Whisper Offline yêu cầu WAV PCM hoặc bộ chuyển đổi âm thanh của Windows. Vui lòng chọn file WAV/MP3/M4A hợp lệ.");
    }

    private static async Task<SpeechCheckpoint> LoadCloudCheckpointAsync(string? path,string original,string source,
        List<AudioChunkInfo> chunks,string provider,string endpoint,string model,string language,string? prompt,CancellationToken ct)
    {
        var fingerprint = string.IsNullOrWhiteSpace(path) ? "" :
            await SpeechCheckpoint.GetCloudFingerprintAsync(original,source,provider,endpoint,model,language,prompt,ct);
        return SpeechCheckpoint.Load(path,fingerprint,chunks.Count,chunks.All(c=>c.DurationSeconds>0) ? chunks : null);
    }

    private static void CompleteCloudChunk(SpeechCheckpoint checkpoint,string? path,AudioChunkInfo chunk,int count,int first,int index)
    {
        foreach (var segment in checkpoint.Segments.Skip(first))
        {
            if (!double.IsFinite(segment.StartSeconds) || !double.IsFinite(segment.EndSeconds))
                throw new InvalidDataException("API trả về mốc thời gian không hợp lệ.");
            if (chunk.DurationSeconds>0)
            {
                double end = chunk.StartOffsetSeconds + chunk.DurationSeconds;
                double start = Math.Clamp(segment.StartSeconds,chunk.StartOffsetSeconds,Math.Max(chunk.StartOffsetSeconds,end-0.01));
                double stop = Math.Clamp(segment.EndSeconds,Math.Min(end,start+0.01),end);
                if (start != segment.StartSeconds || segment.EndSeconds > end + 5 || segment.EndSeconds < segment.StartSeconds) segment.NeedsReview = true;
                segment.StartSeconds = start; segment.EndSeconds = stop;
            }
            else if (segment.StartSeconds<0 || segment.EndSeconds<segment.StartSeconds)
                throw new InvalidDataException("API trả về mốc thời gian không hợp lệ.");
        }
        checkpoint.CompletedChunks = index+1;
        checkpoint.Save(path);
        if (chunk.IsTemporary) File.Delete(chunk.FilePath);
    }

    private static (string Source,List<AudioChunkInfo> Chunks) PrepareChunksForUpload(
        string audioFilePath,string tempDir,long maxChunkBytes,IAudioRecorder? audioConverter,
        Action<string>? onProgress,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var ext = Path.GetExtension(audioFilePath).ToLowerInvariant();
        var fileSize = new FileInfo(audioFilePath).Length;
        double duration=ext==".wav"?WavUtils.GetDurationSeconds(audioFilePath):0;
        if((!double.IsFinite(duration)||duration<=0)&&audioConverter!=null)
            duration=audioConverter.GetAudioDurationSeconds(audioFilePath);
        if(!double.IsFinite(duration)||duration<0)duration=0;
        // A compressed 37-minute MP3 can be far below the byte budget.
        // Keep short inputs intact, but split by time as well as size.
        if (fileSize <= maxChunkBytes && duration<=300)
            return (audioFilePath,new List<AudioChunkInfo> { new() {
                FilePath = audioFilePath, StartOffsetSeconds = 0, DurationSeconds = duration, IsTemporary = false } });
        Directory.CreateDirectory(tempDir);
        onProgress?.Invoke("File ghi âm dài — chuẩn bị chia đoạn 2 phút, chỉ tạo từng đoạn khi cần...");
        var source = audioFilePath;
        if (!CanUseNativePcmDirectly(audioFilePath))
        {
            source = Path.Combine(tempDir,"normalized_16k.wav");
            NormalizeInputWav(audioFilePath,source,audioConverter,ct);
        }
        return (source,WavUtils.PlanWhisperChunks(source,tempDir,120,ct));
    }

    /// <summary>
    /// Re-parses a user-edited transcript string into timestamped segments so UI playback & SRT export stay in sync.
    /// </summary>
    public static List<TranscriptSegment> ParseEditedTranscriptToSegments(string? fullTranscript, double totalDurationSeconds = 0)
    {
        var result = new List<TranscriptSegment>();
        if (string.IsNullOrWhiteSpace(fullTranscript)) return result;

        var fallback = new List<string>();
        ParseTimestampedLines(fullTranscript, 0, totalDurationSeconds, result, fallback);
        // If no lines had timestamps, return empty list so UI renders clean full text
        if (fallback.Count > 0 && result.Count == 1 && result[0].StartSeconds == 0 && !TimestampLineRegex.IsMatch(fullTranscript.Split('\n')[0]))
        {
            return new List<TranscriptSegment>();
        }
        // Pasted timestamped transcripts may already have user-supplied speaker labels.
        // Do not infer identity from free unlabelled audio or capture common section headings.
        foreach (var seg in result)
        {
            const string reviewMarker = "[Cần xác minh]";
            const string inferredMarker = "[Nhãn giọng dự kiến]";
            if (seg.Text.StartsWith(reviewMarker, StringComparison.Ordinal))
            {
                seg.NeedsReview = true;
                seg.Text = seg.Text[reviewMarker.Length..].TrimStart();
            }
            if (seg.Text.StartsWith(inferredMarker, StringComparison.Ordinal))
            {
                seg.SpeakerInferred = true;
                seg.Text = seg.Text[inferredMarker.Length..].TrimStart();
            }
            var match = Regex.Match(seg.Text, @"^([\p{L}\d][\p{L}\d .]{0,39})\s*:\s+(.+)$", RegexOptions.Singleline);
            if (!match.Success) continue;
            var label = match.Groups[1].Value.Trim();
            if (Regex.IsMatch(label, @"^(ghi chú|lưu ý|kết luận|nội dung|đề xuất|note|summary|action item|decision|bước|phần|mục)\b", RegexOptions.IgnoreCase)) continue;
            seg.Speaker = label;
            seg.Text = match.Groups[2].Value.Trim();
        }
        NormalizeSegmentEndTimes(result);
        return result;
    }

    private static void ParseTimestampedLines(
        string rawText,
        double offsetSeconds,
        double chunkDuration,
        List<TranscriptSegment> segments,
        List<string> fallbackParts)
    {
        if (string.IsNullOrWhiteSpace(rawText)) return;

        var lines = rawText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        int matched = 0;
        var leading = new List<string>();
        TranscriptSegment? previous = null;

        foreach (var line in lines)
        {
            var m = TimestampLineRegex.Match(line);
            if (!m.Success)
            {
                // Providers and edited transcripts can wrap a timed utterance.
                // Never discard the continuation or silently assign it a precise time.
                if (previous == null) leading.Add(line);
                else { previous.Text += "\n" + line; previous.NeedsReview = true; }
                continue;
            }

            double sec;
            if (m.Groups[3].Success)
            {
                int h = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                int min = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                int s = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
                sec = h * 3600 + min * 60 + s;
            }
            else
            {
                int min = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                int s = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                sec = min * 60 + s;
            }

            var content = m.Groups[4].Value.Trim();
            if (string.IsNullOrWhiteSpace(content)) continue;

            previous = new TranscriptSegment
            {
                StartSeconds = offsetSeconds + sec,
                EndSeconds = offsetSeconds + sec + 5,
                Text = leading.Count > 0 ? string.Join("\n", leading) + "\n" + content : content,
                NeedsReview = leading.Count > 0
            };
            leading.Clear();
            segments.Add(previous);
            matched++;
        }

        if (matched == 0)
        {
            segments.Add(new TranscriptSegment
            {
                StartSeconds = offsetSeconds,
                EndSeconds = offsetSeconds + Math.Max(1, chunkDuration),
                Text = rawText
            });
            fallbackParts.Add(rawText);
        }
    }

    /// <summary>
    /// Ensures segment EndSeconds never overlap the next segment's StartSeconds, producing valid SRT subtitles.
    /// </summary>
    public static void NormalizeSegmentEndTimes(List<TranscriptSegment> segments)
    {
        for (int i = 0; i < segments.Count; i++)
        {
            var cur = segments[i];
            if (i + 1 < segments.Count)
            {
                var nextStart = segments[i + 1].StartSeconds;
                if (nextStart > cur.StartSeconds)
                {
                    if (cur.EndSeconds > nextStart || cur.EndSeconds <= cur.StartSeconds)
                    {
                        cur.EndSeconds = nextStart;
                    }
                }
            }
            if (cur.EndSeconds <= cur.StartSeconds)
            {
                cur.EndSeconds = cur.StartSeconds + 2.0;
            }
        }
    }

    public static string FormatSegmentsToTranscript(IReadOnlyList<TranscriptSegment> segments, IReadOnlyList<string> fallbackParts)
    {
        if (segments.Count == 0)
            return string.Join("\n\n", fallbackParts);

        var sb = new StringBuilder();
        foreach (var seg in segments)
        {
            var ts = FormatTimestamp(seg.StartSeconds);
            var speakerPrefix = string.IsNullOrWhiteSpace(seg.Speaker) ? string.Empty : $"{seg.Speaker}: ";
            var review = seg.NeedsReview ? "[Cần xác minh] " : "";
            var inferred = seg.SpeakerInferred ? "[Nhãn giọng dự kiến] " : "";
            sb.AppendLine($"[{ts}] {review}{inferred}{speakerPrefix}{seg.Text}");
        }
        return sb.ToString().Trim();
    }

    public static string FormatTimestamp(double seconds)
    {
        if (seconds < 0) seconds = 0;
        var ts = TimeSpan.FromSeconds(seconds);
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}"
            : $"{ts.Minutes:D2}:{ts.Seconds:D2}";
    }

    private static string GetMimeType(string filePath)
    {
        return Path.GetExtension(filePath).ToLowerInvariant() switch
        {
            ".wav" => "audio/wav",
            ".mp3" => "audio/mpeg",
            ".m4a" => "audio/mp4",
            ".mp4" => "audio/mp4",
            ".ogg" => "audio/ogg",
            ".flac" => "audio/flac",
            ".webm" => "audio/webm",
            ".aac" => "audio/aac",
            _ => "application/octet-stream"
        };
    }

    private static string SafeFinishReason(string? value) => value is "STOP" or "MAX_TOKENS" or "SAFETY" or "RECITATION" or "OTHER" or "BLOCKLIST" or "PROHIBITED_CONTENT" or "SPII" or "MALFORMED_FUNCTION_CALL" ? value : "UNKNOWN";

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch { }
    }
}
