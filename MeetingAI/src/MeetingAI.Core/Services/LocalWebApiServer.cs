using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MeetingAI.Core.Interfaces;
using MeetingAI.Core.Models;

namespace MeetingAI.Core.Services;

public sealed class JobStatus
{
    public string JobId { get; set; } = string.Empty;
    public string MeetingId { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty; // transcribe | summarize | pipeline
    public DateTimeOffset StartedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string State { get; set; } = "running"; // running | completed | failed | cancelled
    public string Message { get; set; } = string.Empty;
    public string? Error { get; set; }
}

public sealed class LocalWebApiServer : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly SettingsStore _settingsStore;
    private readonly MeetingRepository _repo;
    private readonly IAudioRecorder _recorder;
    private readonly LlmService _llm;
    private readonly SttService _stt;
    private readonly LocalWhisperManager _whisperManager;
    private readonly IDesktopDialogService? _dialogs;
    private readonly int _recoveredRecordingCount;
    private readonly Func<string, (byte[] Bytes, string ContentType)?> _staticAssetResolver;

    private static readonly HashSet<string> AllowedAudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".wav", ".mp3", ".m4a", ".ogg", ".flac", ".webm", ".mp4", ".wma", ".aac", ".opus"
    };

    private readonly HttpListener? _listener;
    private readonly bool _inProcessOnly;
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentDictionary<string, JobStatus> _jobs = new();
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _jobTokens = new();
    private readonly ConcurrentDictionary<string, string> _activeJobByMeeting = new();
    private readonly object _recordingFinalizeLock = new();
    private readonly object _jobStartLock = new();
    private readonly LiveCaptionService _liveCaption;
    // Keep native STT/AI work serialized: multiple full-sized Whisper models
    // and audio conversions at once can exhaust RAM on a modest Windows PC.
    private readonly SemaphoreSlim _aiJobGate = new(1, 1);
    private Task? _listenTask;
    private string? _activeRecordingMeetingTitle;
    private string? _activeRecordingDetectedApp;
    private string? _activeRecordingFilePath;
    private MeetingRecord? _activePendingRecording;

    public int Port { get; }
    public string BaseUrl => $"http://127.0.0.1:{Port}";
    // Random per-process capability, never sent in a query string or written to disk.
    private readonly string _sessionToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    public string LaunchUrl => BaseUrl + "/#session=" + _sessionToken;
    private string SessionCookieName => $"MeetingAI_{Port}";
    private bool ValidSession(string? candidate) => candidate?.Length == _sessionToken.Length &&
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(candidate), Encoding.ASCII.GetBytes(_sessionToken));
    private static bool IsMediaRead(string method, string path) => method == "GET" &&
        path.StartsWith("/api/meetings/", StringComparison.Ordinal) &&
        (path.EndsWith("/audio", StringComparison.Ordinal) || path.EndsWith("/export", StringComparison.Ordinal));

    public LocalWebApiServer(
        SettingsStore settingsStore,
        MeetingRepository repo,
        IAudioRecorder recorder,
        LlmService llm,
        SttService stt,
        LocalWhisperManager whisperManager,
        Func<string, (byte[] Bytes, string ContentType)?> staticAssetResolver,
        IDesktopDialogService? dialogs = null,
        int? preferredPort = null,
        int recoveredRecordingCount = 0, IWhisperChunkRunner? captionRunner = null, bool inProcessOnly = false)
    {
        _settingsStore = settingsStore;
        _repo = repo;
        _recorder = recorder;
        _llm = llm;
        _stt = stt;
        _whisperManager = whisperManager;
        _staticAssetResolver = staticAssetResolver;
        _dialogs = dialogs;
        _recoveredRecordingCount = recoveredRecordingCount;
        _liveCaption = new LiveCaptionService(captionRunner);

        _inProcessOnly = inProcessOnly;
        if (!inProcessOnly)
        {
            Port = preferredPort ?? GetFreeTcpPort();
            _listener = new HttpListener();
            _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
        }
    }

    public void Start()
    {
        if (_listener == null) throw new InvalidOperationException("Native mode does not start a web server.");
        _listener.Start();
        _listenTask = Task.Run(() => ListenLoopAsync(_cts.Token));
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener?.IsListening == true)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await _listener.GetContextAsync();
            }
            catch (HttpListenerException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            _ = Task.Run(() => HandleRequestAsync(new DispatchRequest(ctx.Request), new DispatchResponse(ctx.Response)), ct);
        }
    }

    // The native window uses the same validated command dispatcher without opening a
    // socket, allocating a TCP port or invoking browser/session authentication.
    // Only the in-process host may call this entry; the web instance cannot bypass auth.
    public async Task<JsonElement> InvokeNativeAsync(string method, string path, object? body = null)
    {
        if (!_inProcessOnly) throw new InvalidOperationException("Native invocation is disabled for the HTTP host.");
        if (!path.StartsWith("/api/", StringComparison.Ordinal) || path.Contains('?') || path.Contains('#') || path.Contains('%') || path.Contains('\\') || path.Split('/').Any(x => x is "." or "..") ||
            path.EndsWith("/audio", StringComparison.OrdinalIgnoreCase) || path.EndsWith("/export", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith("/import-upload", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Native commands support JSON routes only.", nameof(path));
        using var req = new DispatchRequest(method, path, body == null ? Array.Empty<byte>() : JsonSerializer.SerializeToUtf8Bytes(body, JsonOptions));
        using var res = new DispatchResponse();
        await HandleRequestAsync(req, res, trustedNative: true);
        using var document = JsonDocument.Parse(res.NativeBytes);
        if (res.StatusCode >= 400)
            throw new InvalidOperationException(document.RootElement.TryGetProperty("error", out var error) ? error.GetString() : $"Lỗi {res.StatusCode}");
        return document.RootElement.Clone();
    }

    private bool IsAllowedLocalRequest(DispatchRequest req)
    {
        // Guard against DNS rebinding and cross-site requests from external web tabs
        var host = req.UserHostName ?? string.Empty;
        if (!string.Equals(host, $"127.0.0.1:{Port}", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(host, $"localhost:{Port}", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var origin = req.Headers["Origin"];
        if (!string.IsNullOrWhiteSpace(origin))
        {
            if (!string.Equals(origin, BaseUrl, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(origin, $"http://localhost:{Port}", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        return true;
    }

    private async Task HandleRequestAsync(DispatchRequest req, DispatchResponse res, bool trustedNative = false)
    {
        res.Headers.Add("Cache-Control", "no-store");
        res.Headers.Add("Referrer-Policy", "no-referrer");
        res.Headers.Add("X-Content-Type-Options", "nosniff");
        res.Headers.Add("X-Frame-Options", "DENY");

        try
        {
            var path = req.Url?.AbsolutePath ?? "/";
            var method = req.HttpMethod.ToUpperInvariant();
            if (!trustedNative)
            {
                if (!IsAllowedLocalRequest(req))
                {
                    await WriteErrorAsync(res, 403, "Yêu cầu từ nguồn bên ngoài bị từ chối vì lý do bảo mật.");
                    return;
                }
    
                if (!path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
                {
                    ServeStaticAsset(path, res);
                    return;
                }
    
                // Browser requests from other origins, including other loopback ports, cannot use a session.
                var fetchSite = req.Headers["Sec-Fetch-Site"];
                if (!string.IsNullOrEmpty(fetchSite) && fetchSite != "same-origin" && fetchSite != "none")
                {
                    await WriteErrorAsync(res, 403, "Yêu cầu ngoài phiên MeetingAI bị từ chối.");
                    return;
                }
                var authorized = ValidSession(req.Headers["X-MeetingAI-Session"]);
                if (method == "POST" && path == "/api/session")
                {
                    if (!authorized) { await WriteErrorAsync(res, 401, "Phiên MeetingAI không hợp lệ."); return; }
                    // Media elements/downloads cannot attach a request header. Only those GET routes accept this cookie.
                    res.Headers.Add("Set-Cookie", $"{SessionCookieName}={_sessionToken}; Path=/api/meetings/; HttpOnly; SameSite=Strict");
                    await WriteJsonAsync(res, new { ok = true });
                    return;
                }
                if (!authorized && !(IsMediaRead(method, path) && ValidSession(req.Cookies[SessionCookieName]?.Value)))
                {
                    await WriteErrorAsync(res, 401, "Mở MeetingAI từ ứng dụng để xác thực phiên.");
                    return;
                }
    
            }

            // API routing
            if (method == "GET" && path == "/api/bootstrap")
            {
                var settings = _settingsStore.GetSnapshot();
                await WriteJsonAsync(res, new
                {
                    settings,
                    templates = SummaryTemplates.All,
                    providers = Enum.GetValues<LlmProviderType>().Select(p => new
                    {
                        id = p.ToString(),
                        name = ProviderConfig.GetDisplayName(p),
                        defaultBaseUrl = ProviderConfig.GetDefaultBaseUrl(p),
                        defaultModel = ProviderConfig.GetDefaultModel(p),
                        isLocal = ProviderConfig.IsLocalProvider(p)
                    }),
                    outputDevices = _recorder.GetOutputDevices(),
                    inputDevices = _recorder.GetInputDevices(),
                    detectedMeetingApp = _recorder.DetectActiveMeetingApp(),
                    recorderStatus = GetRecorderStatus(),
                    whisperModels = _whisperManager.GetCatalog(),
                    whisperDownload = _whisperManager.GetDownloadProgress(),
                    meetings = _repo.ListAll(),
                    recoveredRecordingCount = _recoveredRecordingCount,
                    recordingsDir = _repo.RecordingsDirectory,
                    modelsDir = _whisperManager.ModelsDirectory
                });
                return;
            }

            if (method == "GET" && path == "/api/settings")
            {
                await WriteJsonAsync(res, _settingsStore.GetSnapshot());
                return;
            }

            if (method == "POST" && path == "/api/settings/quick-guide-complete")
            {
                _settingsStore.Update(settings => settings.QuickGuideCompleted = true);
                await WriteJsonAsync(res, new { ok = true, quickGuideCompleted = true });
                return;
            }

            if (method == "POST" && path == "/api/settings/assistant")
            {
                var body = await ReadJsonAsync<AssistantSettingsRequest>(req);
                if (body == null || body.Enabled == null || body.Alerts == null || body.Voice == null)
                {
                    await WriteErrorAsync(res, 400, "Thiếu tùy chọn trợ lý.");
                    return;
                }
                var updated = _settingsStore.Update(settings =>
                {
                    settings.AssistantEnabled = body.Enabled.Value;
                    settings.AssistantAlertsEnabled = body.Alerts.Value;
                    settings.AssistantVoiceEnabled = body.Voice.Value;
                });
                await WriteJsonAsync(res, new { ok = true, enabled = updated.AssistantEnabled, alerts = updated.AssistantAlertsEnabled, voice = updated.AssistantVoiceEnabled });
                return;
            }

            if (method == "POST" && path == "/api/settings")
            {
                var incoming = await ReadJsonAsync<AppSettings>(req);
                if (incoming == null)
                {
                    await WriteErrorAsync(res, 400, "Dữ liệu cài đặt không hợp lệ.");
                    return;
                }
                _settingsStore.Save(incoming);
                await WriteJsonAsync(res, new { ok = true, settings = _settingsStore.GetSnapshot() });
                return;
            }

            if (method == "POST" && path == "/api/models/load")
            {
                var body = await ReadJsonAsync<LoadModelsRequest>(req);
                if (body == null)
                {
                    await WriteErrorAsync(res, 400, "Thiếu thông tin nhà cung cấp AI.");
                    return;
                }

                var cfg = new ProviderConfig
                {
                    Provider = body.Provider,
                    ApiKey = body.ApiKey ?? string.Empty,
                    BaseUrl = body.BaseUrl ?? string.Empty
                };

                var models = await _llm.LoadModelsAsync(cfg, _cts.Token);

                string selectedModel = string.Empty;
                _settingsStore.Update(settings =>
                {
                    var storedCfg = settings.GetProviderConfig(body.Provider);
                    if (!string.IsNullOrWhiteSpace(body.ApiKey)) storedCfg.ApiKey = body.ApiKey;
                    if (!string.IsNullOrWhiteSpace(body.BaseUrl)) storedCfg.BaseUrl = body.BaseUrl;
                    storedCfg.CachedModels = models;
                    if (models.Count > 0 && !models.Any(m => string.Equals(m.Id, storedCfg.SelectedModel, StringComparison.OrdinalIgnoreCase)))
                    {
                        storedCfg.SelectedModel = models[0].Id;
                    }
                    selectedModel = storedCfg.SelectedModel;
                });

                await WriteJsonAsync(res, new
                {
                    ok = true,
                    count = models.Count,
                    models,
                    selectedModel,
                    message = $"Đã tải thành công {models.Count} model từ {ProviderConfig.GetDisplayName(body.Provider)}."
                });
                return;
            }

            if (method == "POST" && path == "/api/models/test")
            {
                var body = await ReadJsonAsync<LoadModelsRequest>(req);
                if (body == null)
                {
                    await WriteErrorAsync(res, 400, "Thiếu thông tin kiểm tra.");
                    return;
                }

                var cfg = new ProviderConfig
                {
                    Provider = body.Provider,
                    ApiKey = body.ApiKey ?? string.Empty,
                    BaseUrl = body.BaseUrl ?? string.Empty
                };

                var (ok, message, models) = await _llm.TestConnectionAsync(cfg, _cts.Token);
                await WriteJsonAsync(res, new { ok, message, count = models.Count, models });
                return;
            }

            // Whisper Offline Model Management
            if (method == "GET" && path == "/api/whisper/models")
            {
                await WriteJsonAsync(res, new
                {
                    models = _whisperManager.GetCatalog(),
                    download = _whisperManager.GetDownloadProgress(),
                    modelsDir = _whisperManager.ModelsDirectory
                });
                return;
            }

            if (method == "POST" && path == "/api/whisper/download")
            {
                var body = await ReadJsonAsync<WhisperDownloadRequest>(req);
                if (body == null || string.IsNullOrWhiteSpace(body.ModelId))
                {
                    await WriteErrorAsync(res, 400, "Thiếu modelId.");
                    return;
                }

                var dlProgress = _whisperManager.BeginDownload(body.ModelId, filePath =>
                {
                    _settingsStore.Update(s => s.LocalWhisperModelPath = filePath);
                });

                await WriteJsonAsync(res, new { ok = true, download = dlProgress });
                return;
            }

            if (method == "POST" && path == "/api/whisper/cancel")
            {
                _whisperManager.CancelDownload();
                await WriteJsonAsync(res, new { ok = true });
                return;
            }

            if (method == "POST" && path == "/api/whisper/delete")
            {
                var body = await ReadJsonAsync<WhisperDownloadRequest>(req);
                if (body == null || string.IsNullOrWhiteSpace(body.ModelId))
                {
                    await WriteErrorAsync(res, 400, "Thiếu modelId.");
                    return;
                }

                var catalogBefore = _whisperManager.GetCatalog();
                var target = catalogBefore.FirstOrDefault(m => string.Equals(m.Id, body.ModelId, StringComparison.OrdinalIgnoreCase));
                var deleted = _whisperManager.DeleteModel(body.ModelId);

                if (deleted && target?.LocalPath != null)
                {
                    _settingsStore.Update(s =>
                    {
                        if (string.Equals(s.LocalWhisperModelPath, target.LocalPath, StringComparison.OrdinalIgnoreCase))
                        {
                            s.LocalWhisperModelPath = string.Empty;
                        }
                    });
                }

                await WriteJsonAsync(res, new { ok = deleted, models = _whisperManager.GetCatalog() });
                return;
            }

            if (method == "GET" && path == "/api/whisper/progress")
            {
                await WriteJsonAsync(res, new
                {
                    download = _whisperManager.GetDownloadProgress(),
                    models = _whisperManager.GetCatalog()
                });
                return;
            }

            // Audio Recorder endpoints
            if (method == "GET" && path == "/api/recorder/devices")
            {
                await WriteJsonAsync(res, new
                {
                    outputDevices = _recorder.GetOutputDevices(),
                    inputDevices = _recorder.GetInputDevices(),
                    detectedMeetingApp = _recorder.DetectActiveMeetingApp()
                });
                return;
            }

            if (method == "GET" && path == "/api/recorder/status")
            {
                var status = GetRecorderStatus();
                if (!status.IsRecording)
                {
                    status.DetectedMeetingApp = _recorder.DetectActiveMeetingApp();
                }
                status.LiveCaption = _liveCaption.Snapshot;
                await WriteJsonAsync(res, status);
                return;
            }

            if (method == "POST" && path == "/api/recorder/captions")
            {
                var body = await ReadJsonAsync<LiveCaptionRequest>(req) ?? new LiveCaptionRequest();
                lock (_recordingFinalizeLock)
                {
                    if (body.Enabled && _recorder.IsRecording && _activePendingRecording?.IsAudioCheck != true)
                        StartLiveCaptionIfIdle();
                    else _ = _liveCaption.Stop();
                }
                var caption = GetRecorderStatus();
                caption.LiveCaption = _liveCaption.Snapshot;
                await WriteJsonAsync(res, caption);
                return;
            }

            if (method == "POST" && path == "/api/recorder/gains")
            {
                var body = await ReadJsonAsync<GainUpdateRequest>(req);
                if (body != null)
                {
                    _recorder.UpdateGains(body.SystemGain, body.MicGain);
                }
                await WriteJsonAsync(res, new { ok = true });
                return;
            }

            if (method == "POST" && path == "/api/recorder/start")
            {
                var body = await ReadJsonAsync<StartRecordingRequest>(req) ?? new StartRecordingRequest();
                RecordingMode mode = RecordingMode.Both;
                string? outDev = null;
                string? micDev = null;
                float sysGain = 1.0f;
                float micGain = 1.15f;

                // Atomically persist Studio audio preferences so users don't lose device/gain selection on restart
                _settingsStore.Update(settings =>
                {
                    mode = body.Mode ?? settings.RecordingMode;
                    // Empty string means the user explicitly chose the Windows default;
                    // null alone retains prior preferences for backward-compatible callers.
                    outDev = body.OutputDeviceId == null ? settings.SelectedOutputDeviceId : (string.IsNullOrWhiteSpace(body.OutputDeviceId) ? null : body.OutputDeviceId);
                    micDev = body.MicDeviceId == null ? settings.SelectedMicDeviceId : (string.IsNullOrWhiteSpace(body.MicDeviceId) ? null : body.MicDeviceId);
                    sysGain = body.SystemGain ?? settings.SystemGain;
                    micGain = body.MicGain ?? settings.MicGain;

                    settings.RecordingMode = mode;
                    settings.SelectedOutputDeviceId = outDev;
                    settings.SelectedMicDeviceId = micDev;
                    settings.SystemGain = sysGain;
                    settings.MicGain = micGain;
                });

                var detectedApp = _recorder.DetectActiveMeetingApp();
                var title = body.IsAudioCheck ? $"Kiểm tra âm thanh - {DateTime.Now:dd/MM HH:mm:ss}" : !string.IsNullOrWhiteSpace(body.Title)
                    ? body.Title.Trim()
                    : $"{(string.IsNullOrWhiteSpace(detectedApp) ? "Cuộc họp" : detectedApp)} - {DateTime.Now:dd/MM HH:mm}";

                bool started = false;
                RecordingStatusSnapshot? status = null;
                string? activeApp = null;
                lock (_recordingFinalizeLock)
                {
                    if (!_recorder.IsRecording && string.IsNullOrWhiteSpace(_activeRecordingFilePath))
                    {
                        var wavPath = _repo.CreateRecordingFilePath("meeting");
                        var pending = new MeetingRecord
                        {
                            Title = title,
                            IsAudioCheck = body.IsAudioCheck,
                            DetectedApp = string.IsNullOrWhiteSpace(detectedApp) ? "Ghi âm trực tiếp" : detectedApp,
                            AudioFilePath = wavPath,
                            TranscriptLanguage = _settingsStore.GetSnapshot().SttLanguage
                        };
                        _repo.BeginPendingRecording(pending);
                        _recorder.StartRecording(wavPath, mode, outDev, micDev, sysGain, micGain);
                        _activePendingRecording = pending;
                        AppLogger.Info($"Started recording mode={mode}");
                        _activeRecordingMeetingTitle = title;
                        _activeRecordingDetectedApp = string.IsNullOrWhiteSpace(detectedApp) ? "Ghi âm trực tiếp" : detectedApp;
                        _activeRecordingFilePath = wavPath;
                        activeApp = _activeRecordingDetectedApp;
                        status = GetRecorderStatus();
                        if (body.LiveCaptionEnabled && !body.IsAudioCheck) StartLiveCaptionIfIdle();
                        status.LiveCaption = _liveCaption.Snapshot;
                        started = true;
                    }
                }
                if (!started)
                {
                    await WriteErrorAsync(res, 409, "Đang ghi âm hoặc còn bản ghi chưa được lưu. Hãy dừng và lưu trước.");
                    return;
                }

                await WriteJsonAsync(res, new { ok = true, title, detectedApp = activeApp, status });
                return;
            }

            if (method == "POST" && path == "/api/recorder/pause")
            {
                _recorder.PauseRecording();
                await WriteJsonAsync(res, new { ok = true, status = GetRecorderStatus() });
                return;
            }

            if (method == "POST" && path == "/api/recorder/resume")
            {
                _recorder.ResumeRecording();
                await WriteJsonAsync(res, new { ok = true, status = GetRecorderStatus() });
                return;
            }

            if (method == "POST" && path == "/api/recorder/stop")
            {
                var meeting = FinalizeActiveRecordingIfAny();
                string? silentWarning = null;
                string? qualityWarning = null;
                if (meeting != null && !string.IsNullOrWhiteSpace(meeting.AudioFilePath) && File.Exists(meeting.AudioFilePath))
                {
                    if (meeting.DurationSeconds < 1.0)
                    {
                        silentWarning = "Bản ghi âm rất ngắn (< 1 giây).";
                    }
                    else if (meeting.AudioFilePath.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) &&
                             WavUtils.IsLikelySilentWav(meeting.AudioFilePath))
                    {
                        silentWarning = "Cảnh báo: Bản ghi âm gần như im lặng! Hãy kiểm tra xem thiết bị Loa / Tai nghe & Micro bạn chọn có trùng với thiết bị đang dùng trong Microsoft Teams / Zoom không.";
                    }
                    else if (meeting.IsAudioCheck)
                    {
                        try
                        {
                            var quality = WavUtils.MeasureSpeechGain(meeting.AudioFilePath);
                            if (quality.IsQuiet)
                                qualityWarning = "Âm thanh ghi thử khá nhỏ. Nên chỉnh micro/loa trong Windows, nghe lại và chọn Tiếng Việt nếu cuộc họp chủ yếu tiếng Việt.";
                        }
                        catch (IOException) { }
                    }
                }
                await WriteJsonAsync(res, new { ok = true, meeting, silentWarning, qualityWarning });
                return;
            }

            // Native Windows Dialogs
            if (method == "POST" && path == "/api/dialogs/pick-audio")
            {
                if (_dialogs == null)
                {
                    await WriteErrorAsync(res, 501, "Hộp thoại chọn file hệ thống không khả dụng.");
                    return;
                }
                var picked = _dialogs.PickAudioFile();
                if (string.IsNullOrWhiteSpace(picked) || !File.Exists(picked))
                {
                    await WriteJsonAsync(res, new { ok = false, cancelled = true });
                    return;
                }

                try
                {
                    var imported = await ImportAudioFileToMeetingAsync(picked, _cts.Token);
                    await WriteJsonAsync(res, new { ok = true, meeting = imported });
                }
                catch (UploadRejectedException ex)
                {
                    await WriteErrorAsync(res, ex.StatusCode, ex.Message);
                }
                return;
            }

            if (method == "POST" && path == "/api/dialogs/pick-whisper-model")
            {
                if (_dialogs == null)
                {
                    await WriteErrorAsync(res, 501, "Hộp thoại chọn file hệ thống không khả dụng.");
                    return;
                }
                var picked = _dialogs.PickWhisperModelFile();
                if (string.IsNullOrWhiteSpace(picked) || !File.Exists(picked))
                {
                    await WriteJsonAsync(res, new { ok = false, cancelled = true });
                    return;
                }

                _settingsStore.Update(settings => settings.LocalWhisperModelPath = picked);
                await WriteJsonAsync(res, new { ok = true, path = picked });
                return;
            }

            if (method == "POST" && path == "/api/dialogs/open-recordings")
            {
                _dialogs?.OpenFolderInExplorer(_repo.RecordingsDirectory);
                await WriteJsonAsync(res, new { ok = true, path = _repo.RecordingsDirectory });
                return;
            }

            if (method == "POST" && path == "/api/dialogs/open-logs")
            {
                _dialogs?.OpenFolderInExplorer(AppLogger.LogsDirectory);
                await WriteJsonAsync(res, new { ok = true, path = AppLogger.LogsDirectory });
                return;
            }

            // Meetings CRUD
            if (method == "GET" && path == "/api/meetings")
            {
                var q = req.QueryString["q"];
                await WriteJsonAsync(res, _repo.ListAll(q));
                return;
            }

            if (method == "POST" && path == "/api/meetings/import-upload")
            {
                const long maxUploadBytes = 1024L * 1024 * 1024; // 1 GB safety limit
                if (req.ContentLength64 == 0)
                {
                    await WriteErrorAsync(res, 400, "File ghi âm rỗng.");
                    return;
                }
                if (req.ContentLength64 > maxUploadBytes)
                {
                    await WriteErrorAsync(res, 413, "File tải lên vượt quá giới hạn tối đa 1 GB.");
                    return;
                }

                var fileName = req.Headers["X-File-Name"];
                if (string.IsNullOrWhiteSpace(fileName)) fileName = $"imported_{DateTime.Now:yyyyMMdd_HHmmss}.wav";
                fileName = Path.GetFileName(Uri.UnescapeDataString(fileName));
                var ext = Path.GetExtension(fileName);
                if (string.IsNullOrWhiteSpace(ext)) ext = ".wav";
                if (!AllowedAudioExtensions.Contains(ext))
                {
                    await WriteErrorAsync(res, 400, $"Định dạng file '{ext}' không được hỗ trợ. Hỗ trợ: WAV, MP3, M4A, OGG, FLAC, WEBM, MP4, WMA, AAC.");
                    return;
                }

                var destPath = Path.Combine(_repo.RecordingsDirectory, $"import_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..6]}{ext}");
                long written = 0;
                var copyBuf = new byte[81920];
                MeetingRecord? meeting = null;
                UploadRejectedException? rejected = null;
                var committed = false;
                try
                {
                    await using (var fs = new FileStream(destPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        int read;
                        while ((read = await req.InputStream.ReadAsync(copyBuf, _cts.Token)) > 0)
                        {
                            written += read;
                            if (written > maxUploadBytes)
                            {
                                throw new UploadRejectedException(413, "File tải lên vượt quá giới hạn tối đa 1 GB.");
                            }
                            await fs.WriteAsync(copyBuf.AsMemory(0, read), _cts.Token);
                        }
                    }
                    if (written == 0 || (req.ContentLength64 >= 0 && written != req.ContentLength64))
                    {
                        throw new UploadRejectedException(400, "File ghi âm rỗng hoặc tải lên chưa đầy đủ.");
                    }
                    var duration = _recorder.GetAudioDurationSeconds(destPath);
                    if (duration <= 0 && ext.Equals(".wav", StringComparison.OrdinalIgnoreCase))
                        duration = WavUtils.GetDurationSeconds(destPath);
                    if (!double.IsFinite(duration) || duration <= 0)
                    {
                        throw new UploadRejectedException(400, "Không đọc được thời lượng file ghi âm.");
                    }
                    meeting = new MeetingRecord
                    {
                        Title = Path.GetFileNameWithoutExtension(fileName),
                        DetectedApp = "File ghi âm tải lên",
                        AudioFilePath = destPath,
                        DurationSeconds = duration,
                        Status = MeetingStatus.Recorded,
                        TranscriptLanguage = _settingsStore.GetSnapshot().SttLanguage
                    };
                    _repo.Save(meeting);
                    committed = true;
                }
                catch (UploadRejectedException ex)
                {
                    rejected = ex;
                }
                finally
                {
                    if (!committed)
                    {
                        try { File.Delete(destPath); }
                        catch (IOException ex) { AppLogger.Error("Không thể xóa file tải lên chưa hoàn chỉnh", ex); }
                        catch (UnauthorizedAccessException ex) { AppLogger.Error("Không thể xóa file tải lên chưa hoàn chỉnh", ex); }
                    }
                }
                // Send rejection only after closing/removing uncommitted audio.
                if (rejected != null)
                {
                    await WriteErrorAsync(res, rejected.StatusCode, rejected.Message);
                    return;
                }
                await WriteJsonAsync(res, new { ok = true, meeting });
                return;
            }

            if (method == "POST" && path == "/api/meetings/create-text")
            {
                var body = await ReadJsonAsync<CreateTextMeetingRequest>(req);
                if (body == null || string.IsNullOrWhiteSpace(body.Transcript))
                {
                    await WriteErrorAsync(res, 400, "Vui lòng dán nội dung văn bản cuộc họp.");
                    return;
                }

                var trimmed = body.Transcript.Trim();
                var meeting = new MeetingRecord
                {
                    Title = string.IsNullOrWhiteSpace(body.Title) ? $"Văn bản họp - {DateTime.Now:dd/MM HH:mm}" : body.Title.Trim(),
                    DetectedApp = "Dán văn bản / Transcript",
                    FullTranscript = trimmed,
                    Segments = SttService.ParseEditedTranscriptToSegments(trimmed),
                    Status = MeetingStatus.Transcribed,
                    TranscriptLanguage = _settingsStore.GetSnapshot().SttLanguage
                };
                _repo.Save(meeting);
                await WriteJsonAsync(res, new { ok = true, meeting });
                return;
            }

            // Jobs status & cancellation
            if (path.StartsWith("/api/jobs/", StringComparison.OrdinalIgnoreCase))
            {
                var rest = path["/api/jobs/".Length..].Trim('/');
                var jParts = rest.Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (jParts.Length == 0)
                {
                    await WriteErrorAsync(res, 404, "Thiếu mã tiến trình.");
                    return;
                }
                var jobId = jParts[0];
                var jAction = jParts.Length > 1 ? jParts[1].ToLowerInvariant() : string.Empty;

                if (method == "POST" && jAction == "cancel")
                {
                    if (_jobTokens.TryGetValue(jobId, out var jCts))
                    {
                        try { jCts.Cancel(); }
                        catch (ObjectDisposedException)
                        {
                            await WriteJsonAsync(res, new { ok = false, message = "Tiến trình đã kết thúc." });
                            return;
                        }
                        if (_jobs.TryGetValue(jobId, out var j) && j.State == "running")
                        {
                            j.Message = "Đang hủy tiến trình...";
                        }
                        await WriteJsonAsync(res, new { ok = true });
                    }
                    else
                    {
                        await WriteJsonAsync(res, new { ok = false, message = "Tiến trình đã kết thúc." });
                    }
                    return;
                }

                if (_jobs.TryGetValue(jobId, out var job))
                {
                    var meeting = _repo.GetById(job.MeetingId);
                    await WriteJsonAsync(res, new { job, meeting });
                }
                else
                {
                    await WriteErrorAsync(res, 404, "Không tìm thấy tiến trình.");
                }
                return;
            }

            // /api/meetings/{id}...
            if (path.StartsWith("/api/meetings/", StringComparison.OrdinalIgnoreCase))
            {
                var rest = path["/api/meetings/".Length..].Trim('/');
                var parts = rest.Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0)
                {
                    await WriteErrorAsync(res, 404, "Không tìm thấy cuộc họp.");
                    return;
                }

                var meetingId = Uri.UnescapeDataString(parts[0]);
                var action = parts.Length > 1 ? parts[1].ToLowerInvariant() : string.Empty;

                if (string.IsNullOrEmpty(action))
                {
                    if (method == "GET")
                    {
                        var m = _repo.GetById(meetingId);
                        if (m == null) { await WriteErrorAsync(res, 404, "Không tìm thấy cuộc họp."); return; }
                        await WriteJsonAsync(res, m);
                        return;
                    }
                    if (method == "PUT")
                    {
                        var update = await ReadJsonAsync<UpdateMeetingRequest>(req);
                        MeetingRecord? updated = null;
                        bool busy;
                        bool stale = false;
                        lock (_jobStartLock)
                        {
                            busy = (update?.FullTranscript != null || update?.SummaryMarkdown != null || update?.ConfirmSummaryReview == true) && _activeJobByMeeting.ContainsKey(meetingId);
                            if (!busy)
                            {
                                try
                                {
                                    updated = _repo.Update(meetingId, existing =>
                                    {
                                        if (update == null) return;
                                        if ((update.ExpectedFullTranscript != null && existing.FullTranscript != update.ExpectedFullTranscript) ||
                                            (update.ExpectedSummaryMarkdown != null && existing.SummaryMarkdown != update.ExpectedSummaryMarkdown))
                                            throw new StaleMeetingEditException();
                                        bool transcriptChanged=update.FullTranscript != null && existing.FullTranscript != update.FullTranscript;
                                        bool summaryChanged=update.SummaryMarkdown != null && existing.SummaryMarkdown != update.SummaryMarkdown;
                                        // A review includes both expected snapshots, including an unchanged draft.
                                        // Changing just the transcript cannot clear the old summary's review marker.
                                        bool canConfirm=update.ConfirmSummaryReview && update.ExpectedFullTranscript != null &&
                                            update.ExpectedSummaryMarkdown != null && update.SummaryMarkdown != null &&
                                            !string.IsNullOrWhiteSpace(update.SummaryMarkdown) && (!transcriptChanged || summaryChanged);
                                        if (update.Title != null) existing.Title = update.Title;
                                        if (transcriptChanged)
                                        {
                                            if (existing.FullTranscript != update.FullTranscript && !string.IsNullOrWhiteSpace(existing.SummaryMarkdown))
                                                existing.SummaryNeedsReview = true;
                                            existing.FullTranscript = update.FullTranscript!;
                                            existing.Segments = SttService.ParseEditedTranscriptToSegments(update.FullTranscript, existing.DurationSeconds);
                                        }
                                        if (summaryChanged)
                                        {
                                            existing.SummaryMarkdown = update.SummaryMarkdown!;
                                            existing.SummaryNeedsReview = !string.IsNullOrWhiteSpace(existing.SummaryMarkdown) && !canConfirm;
                                        }
                                        if(canConfirm) existing.SummaryNeedsReview=false;
                                        if (update.Notes != null) existing.Notes = update.Notes;
                                    });
                                }
                                catch (StaleMeetingEditException) { stale = true; }
                            }
                        }
                        if (stale) { await WriteErrorAsync(res, 409, "Lời thoại hoặc biên bản đã thay đổi. Mở lại cuộc họp trước khi lưu."); return; }
                        if (busy) { await WriteErrorAsync(res, 409, "Chờ xử lý AI hoàn tất trước khi sửa lời thoại hoặc biên bản."); return; }
                        if (updated == null) { await WriteErrorAsync(res, 404, "Không tìm thấy cuộc họp."); return; }
                        await WriteJsonAsync(res, new { ok = true, meeting = updated });
                        return;
                    }
                    if (method == "DELETE")
                    {
                        // Cancel any running AI job for this meeting before deleting
                        if (_activeJobByMeeting.TryGetValue(meetingId, out var activeJobId) &&
                            _jobTokens.TryGetValue(activeJobId, out var activeCts))
                        {
                            try { activeCts.Cancel(); } catch { }
                        }
                        var deleted = _repo.Delete(meetingId);
                        await WriteJsonAsync(res, new { ok = deleted });
                        return;
                    }
                }
                else if (action == "segment-review" && method == "POST")
                {
                    var edit = await ReadJsonAsync<SegmentReviewRequest>(req);
                    if (edit == null || edit.Index < 0 || (edit.Speaker?.Length ?? 0) > 120 ||
                        (edit.Speaker?.Contains('\n') ?? false) || (edit.Speaker?.Contains('\r') ?? false))
                    { await WriteErrorAsync(res, 400, "Thông tin đoạn thoại không hợp lệ."); return; }
                    MeetingRecord? updated;
                    try
                    {
                        lock (_jobStartLock)
                        {
                            if (_activeJobByMeeting.ContainsKey(meetingId))
                                throw new InvalidOperationException("Chờ xử lý AI xong trước khi sửa lời thoại.");
                            updated = _repo.Update(meetingId, m =>
                            {
                                if (m.UpdatedAt != edit.ExpectedUpdatedAt || edit.Index >= m.Segments.Count)
                                    throw new InvalidOperationException("Lời thoại đã thay đổi. Hãy mở lại cuộc họp.");
                                var seg = m.Segments[edit.Index];
                                var old = seg.Speaker;
                                if (edit.FlagOnly) { }
                                else if (edit.ApplySameSpeaker && !string.IsNullOrWhiteSpace(old))
                                {
                                    foreach (var other in m.Segments.Where(s => s.Speaker == old))
                                    { other.Speaker = edit.Speaker?.Trim(); other.SpeakerInferred = false; }
                                }
                                else { seg.Speaker = edit.Speaker?.Trim(); seg.SpeakerInferred = false; }
                                seg.NeedsReview = edit.NeedsReview;
                                m.FullTranscript = SttService.FormatSegmentsToTranscript(m.Segments, Array.Empty<string>());
                                if (!string.IsNullOrWhiteSpace(m.SummaryMarkdown)) m.SummaryNeedsReview = true;
                            });
                        }
                    }
                    catch (InvalidOperationException ex) { await WriteErrorAsync(res, 409, ex.Message); return; }
                    if (updated == null) { await WriteErrorAsync(res, 404, "Không tìm thấy cuộc họp."); return; }
                    await WriteJsonAsync(res, new { ok = true, meeting = updated });
                    return;
                }
                else if (action == "active-job" && method == "GET")
                {
                    if (_activeJobByMeeting.TryGetValue(meetingId, out var activeJobId) &&
                        _jobs.TryGetValue(activeJobId, out var activeJob) &&
                        activeJob.State == "running")
                    {
                        await WriteJsonAsync(res, new { active = true, job = activeJob });
                    }
                    else
                    {
                        await WriteJsonAsync(res, new { active = false, job = (JobStatus?)null });
                    }
                    return;
                }
                else if (action == "audio" && method == "GET")
                {
                    var m = _repo.GetById(meetingId);
                    if (m == null || string.IsNullOrWhiteSpace(m.AudioFilePath) || !File.Exists(m.AudioFilePath))
                    {
                        res.StatusCode = 404;
                        res.Close();
                        return;
                    }
                    await StreamAudioWithRangeAsync(req, res, m.AudioFilePath);
                    return;
                }
                else if ((action == "transcribe" || action == "summarize" || action == "pipeline" || action == "gemini-direct") && method == "POST")
                {
                    var m = _repo.GetById(meetingId);
                    if (m == null) { await WriteErrorAsync(res, 404, "Không tìm thấy cuộc họp."); return; }

                    var body = await ReadJsonAsync<AiActionRequest>(req) ?? new AiActionRequest();
                    var chosenProvider = body.Provider ?? _settingsStore.GetSnapshot().ActiveLlmProvider;
                    if (action == "gemini-direct")
                    {
                        if (!trustedNative || !_inProcessOnly || !body.AudioConsent || body.Provider != LlmProviderType.Gemini)
                        { await WriteErrorAsync(res, 403, "Gemini nhanh cần xác nhận gửi âm thanh trong ứng dụng Native."); return; }
                        try
                        {
                            var cfg = _settingsStore.GetSnapshot().GetProviderConfig(LlmProviderType.Gemini);
                            if (!string.IsNullOrWhiteSpace(body.Model)) cfg.SelectedModel = body.Model;
                            GeminiDirectAudioService.Validate(cfg, m.AudioFilePath ?? "", m.DurationSeconds);
                        }
                        catch (InvalidOperationException ex) { await WriteErrorAsync(res,400,ex.Message);return; }
                    }

                    // Local summary of a recording is a full speech-to-text + summary flow.
                    // An existing transcript is retained; a text-only meeting never invokes STT.
                    if (action == "summarize" && chosenProvider == LlmProviderType.OfflineBuiltIn &&
                        string.IsNullOrWhiteSpace(m.FullTranscript) && !string.IsNullOrWhiteSpace(m.AudioFilePath))
                        action = "pipeline";
                    var (job, alreadyRunning) = StartOrGetBackgroundAiJob(m.Id, action, body);
                    await WriteJsonAsync(res, new { ok = true, job, alreadyRunning });
                    return;
                }
                else if (action == "chat" && method == "DELETE")
                {
                    var updated = _repo.Update(meetingId, m => m.ChatHistory.Clear());
                    if (updated == null) { await WriteErrorAsync(res, 404, "Không tìm thấy cuộc họp."); return; }
                    await WriteJsonAsync(res, new { ok = true, meeting = updated });
                    return;
                }
                else if (action == "chat" && method == "POST")
                {
                    var m = _repo.GetById(meetingId);
                    if (m == null) { await WriteErrorAsync(res, 404, "Không tìm thấy cuộc họp."); return; }
                    var body = await ReadJsonAsync<ChatRequest>(req);
                    if (body == null || string.IsNullOrWhiteSpace(body.Question))
                    {
                        await WriteErrorAsync(res, 400, "Vui lòng nhập câu hỏi.");
                        return;
                    }

                    var settings = _settingsStore.GetSnapshot();
                    var provider = body.Provider ?? settings.ActiveLlmProvider;
                    var cfg = settings.GetProviderConfig(provider);
                    if (!string.IsNullOrWhiteSpace(body.Model)) cfg.SelectedModel = body.Model;

                    var question = body.Question.Trim();
                    var answer = await _llm.ChatAboutMeetingAsync(cfg, m, question, settings.Temperature, _cts.Token);
                    MeetingRecord? updated;
                    try
                    {
                        updated = _repo.Update(meetingId, rec =>
                        {
                            // Reject a late response if the meeting was edited or its chat was cleared.
                            if (rec.UpdatedAt != m.UpdatedAt) throw new StaleMeetingEditException();
                            rec.ChatHistory.Add(new MeetingChatMessage { Role = "user", Content = question, Timestamp = DateTimeOffset.Now });
                            rec.ChatHistory.Add(new MeetingChatMessage { Role = "assistant", Content = answer, Timestamp = DateTimeOffset.Now });
                        });
                    }
                    catch (StaleMeetingEditException)
                    { await WriteErrorAsync(res, 409, "Cuộc họp hoặc lịch sử hỏi đáp đã thay đổi. Gửi lại câu hỏi nếu cần."); return; }
                    if (updated == null) { await WriteErrorAsync(res, 404, "Cuộc họp không còn tồn tại."); return; }

                    await WriteJsonAsync(res, new { ok = true, answer, meeting = updated });
                    return;
                }
                else if (action == "export-save" && method == "POST")
                {
                    var m = _repo.GetById(meetingId);
                    if (m == null) { await WriteErrorAsync(res, 404, "Không tìm thấy cuộc họp."); return; }
                    if (_dialogs == null)
                    {
                        await WriteErrorAsync(res, 501, "Hộp thoại lưu file không khả dụng.");
                        return;
                    }
                    var body = await ReadJsonAsync<ExportSaveRequest>(req) ?? new ExportSaveRequest();
                    var fmt = body.Format ?? "md";
                    if (trustedNative && body.RequireActionRows && fmt.Equals("xlsx",StringComparison.OrdinalIgnoreCase) && OfficeExportService.ActionRows(m).Count==0)
                    { await WriteErrorAsync(res,400,"Không có đầu việc hợp lệ để xuất Excel. Kiểm tra bảng phân công trong biên bản.");return; }
                    var (bytes, _, ext) = OfficeExportService.Export(m, fmt.ToLowerInvariant(), body.IncludeTranscript??true, body.IncludeNotes??true);
                    var safeTitle = string.Concat(m.Title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
                    if (string.IsNullOrWhiteSpace(safeTitle)) safeTitle = m.Id;
                    if (fmt.Equals("pdf", StringComparison.OrdinalIgnoreCase)) ext = ".pdf";
                    var filter = fmt.ToLowerInvariant() switch
                    {
                        "docx" => "Microsoft Word (*.docx)|*.docx",
                        "xlsx" => "Microsoft Excel (*.xlsx)|*.xlsx",
                        "pdf" => "PDF (*.pdf)|*.pdf",
                        "doc" => "Microsoft Word (*.doc)|*.doc|All files (*.*)|*.*",
                        "html" => "HTML Web Page (*.html)|*.html|All files (*.*)|*.*",
                        "txt" => "Plain Text (*.txt)|*.txt|All files (*.*)|*.*",
                        "srt" => "SubRip Subtitle (*.srt)|*.srt|All files (*.*)|*.*",
                        _ => "Markdown (*.md)|*.md|All files (*.*)|*.*"
                    };

                    var targetPath = _dialogs.PickSaveFile(safeTitle + ext, filter);
                    if (string.IsNullOrWhiteSpace(targetPath))
                    {
                        await WriteJsonAsync(res, new { ok = false, cancelled = true });
                        return;
                    }

                    if (fmt.Equals("pdf", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!await _dialogs.ExportPdfAsync(ExportService.ToHtml(m, false), targetPath))
                        { await WriteErrorAsync(res, 500, "Không xuất được PDF. Kiểm tra chức năng in hoặc xuất HTML rồi in PDF."); return; }
                    }
                    else
                    {
                        var temporary = targetPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                        try { await File.WriteAllBytesAsync(temporary, bytes); File.Move(temporary, targetPath, true); }
                        finally { if (File.Exists(temporary)) File.Delete(temporary); }
                    }
                    await WriteJsonAsync(res, new { ok = true, path = targetPath });
                    return;
                }
                else if (action == "export" && method == "GET")
                {
                    var m = _repo.GetById(meetingId);
                    if (m == null) { await WriteErrorAsync(res, 404, "Không tìm thấy cuộc họp."); return; }
                    var format = req.QueryString["format"] ?? "md";
                    if (format.Equals("pdf", StringComparison.OrdinalIgnoreCase))
                    { await WriteErrorAsync(res, 400, "Xuất PDF qua hộp thoại lưu file trên Windows."); return; }
                    var (bytes, contentType, ext) = OfficeExportService.Export(m, format.ToLowerInvariant());
                    var safeTitle = string.Concat(m.Title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
                    if (string.IsNullOrWhiteSpace(safeTitle)) safeTitle = m.Id;
                    var asciiFallback = string.Concat(safeTitle.Select(c => c >= 32 && c < 127 && c != '"' && c != '\\' ? c : '_')).Trim('_');
                    if (string.IsNullOrWhiteSpace(asciiFallback)) asciiFallback = m.Id;

                    res.ContentType = contentType;
                    res.Headers.Add("Content-Disposition", $"attachment; filename=\"{asciiFallback + ext}\"; filename*=UTF-8''{Uri.EscapeDataString(safeTitle + ext)}");
                    res.ContentLength64 = bytes.Length;
                    await res.OutputStream.WriteAsync(bytes, _cts.Token);
                    res.Close();
                    return;
                }
            }

            await WriteErrorAsync(res, 404, $"Không tìm thấy endpoint {method} {path}");
        }
        catch (RequestTooLargeException)
        {
            try { await WriteErrorAsync(res, 413, "Dữ liệu văn bản vượt quá 32 MB."); } catch { }
        }
        catch (JsonException)
        {
            try { await WriteErrorAsync(res, 400, "Dữ liệu JSON không hợp lệ."); } catch { }
        }
        catch (Exception ex)
        {
            try
            {
                await WriteErrorAsync(res, 500, ex.Message);
            }
            catch { }
        }
    }

    /// <summary>
    /// Thread-safely stops any active recording and persists it into MeetingRepository.
    /// Called by both POST /api/recorder/stop and graceful Windows app shutdown so recordings are never lost.
    /// </summary>
    public MeetingRecord? FinalizeActiveRecordingIfAny()
    {
        lock (_recordingFinalizeLock)
        {
            if (!_recorder.IsRecording && string.IsNullOrWhiteSpace(_activeRecordingFilePath))
                return null;

            _ = _liveCaption.Stop();
            var snap = _recorder.StopRecording();
            var wavPath = _activeRecordingFilePath ?? snap.ActiveFilePath;
            var duration = snap.ElapsedSeconds;
            if (!string.IsNullOrWhiteSpace(_activeRecordingFilePath) && !File.Exists(wavPath))
                throw new IOException("Chưa tìm thấy file ghi âm để lưu. Giữ phiên chờ khôi phục.");
            if (!string.IsNullOrWhiteSpace(wavPath) && File.Exists(wavPath))
            {
                if (_activePendingRecording != null && snap.HasRecordingFault)
                {
                    try { duration = WavUtils.RepairInterruptedNativeRecording(wavPath); }
                    catch (IOException) { /* keep pending marker if persistence fails */ }
                }
                var actualDuration = _recorder.GetAudioDurationSeconds(wavPath);
                if (actualDuration > 0) duration = actualDuration;
            }

            MeetingRecord? meeting = null;
            if (!string.IsNullOrWhiteSpace(wavPath) && File.Exists(wavPath))
            {
                meeting = _activePendingRecording ?? new MeetingRecord
                {
                    Title = _activeRecordingMeetingTitle ?? $"Cuộc họp {DateTime.Now:dd/MM/yyyy HH:mm}",
                    DetectedApp = _activeRecordingDetectedApp ?? "Ghi âm trực tiếp",
                    AudioFilePath = wavPath,
                    TranscriptLanguage = _settingsStore.GetSnapshot().SttLanguage
                };
                meeting.DurationSeconds = duration;
                meeting.Status = MeetingStatus.Recorded;
                if (snap.HasRecordingFault)
                    meeting.Notes = "Ghi âm bị gián đoạn: " + (snap.WarningMessage ?? "Kiểm tra âm thanh.");
                else if (!string.IsNullOrWhiteSpace(snap.WarningMessage))
                    meeting.Notes = "Lưu ý khi ghi âm: " + snap.WarningMessage;
                if (meeting.IsAudioCheck)
                    meeting.Notes = ("Bản ghi kiểm tra âm thanh có chủ đích; nghe lại để đối chiếu Loa/Micro. " + meeting.Notes).Trim();
                _repo.CompletePendingRecording(meeting);
            }

            _activeRecordingMeetingTitle = null;
            _activeRecordingDetectedApp = null;
            _activeRecordingFilePath = null;
            _activePendingRecording = null;
            return meeting;
        }
    }

    public Task<MeetingRecord> ImportNativeAudioAsync(string sourcePath)
    {
        if (!_inProcessOnly) throw new InvalidOperationException("Native import is disabled for HTTP host.");
        if (_recorder.IsRecording || HasNativeJobs) throw new InvalidOperationException("Dừng ghi âm hoặc xử lý trước khi nhập file.");
        return ImportAudioFileToMeetingAsync(sourcePath, _cts.Token);
    }

    private async Task<MeetingRecord> ImportAudioFileToMeetingAsync(string sourcePath, CancellationToken ct)
    {
        var ext = Path.GetExtension(sourcePath);
        if (!AllowedAudioExtensions.Contains(ext))
            throw new UploadRejectedException(400, $"Định dạng file '{ext}' không được hỗ trợ.");
        if (new FileInfo(sourcePath).Length == 0)
            throw new UploadRejectedException(400, "File ghi âm rỗng.");
        var destPath = Path.Combine(_repo.RecordingsDirectory, $"import_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}{ext}");
        bool committed = false;
        try
        {
            await using (var input = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            await using (var output = new FileStream(destPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await input.CopyToAsync(output, 81920, ct);
            ct.ThrowIfCancellationRequested();
            double duration = _recorder.GetAudioDurationSeconds(destPath);
            if (duration <= 0 && ext.Equals(".wav", StringComparison.OrdinalIgnoreCase))
                duration = WavUtils.GetDurationSeconds(destPath);
            if (!double.IsFinite(duration) || duration <= 0)
                throw new UploadRejectedException(400, "Không đọc được thời lượng file ghi âm.");
            var meeting = new MeetingRecord
            {
                Title = Path.GetFileNameWithoutExtension(sourcePath),
                DetectedApp = "Nhập file âm thanh",
                AudioFilePath = destPath,
                DurationSeconds = duration,
                Status = MeetingStatus.Recorded,
                TranscriptLanguage = _settingsStore.GetSnapshot().SttLanguage
            };
            ct.ThrowIfCancellationRequested();
            var saved = _repo.Save(meeting);
            committed = true;
            return saved;
        }
        finally
        {
            if (!committed) try { File.Delete(destPath); } catch (Exception ex) { AppLogger.Error("Không thể xóa file nhập chưa hoàn chỉnh.", ex); }
        }
    }

    public static SttProviderType ResolveSpeechProvider(LlmProviderType? selectedProvider, SttProviderType configured) => selectedProvider switch
    {
        LlmProviderType.OfflineBuiltIn => SttProviderType.LocalWhisper,
        LlmProviderType.Gemini => SttProviderType.GeminiAudio,
        LlmProviderType.OpenAI => SttProviderType.OpenAIWhisper,
        LlmProviderType.Groq => SttProviderType.GroqWhisper,
        _ => configured
    };

    private RecordingStatusSnapshot GetRecorderStatus()
    {
        var status = _recorder.GetStatus();
        if (!status.IsRecording && !string.IsNullOrWhiteSpace(_activeRecordingFilePath))
        {
            // Capture ended, but the history transaction did not commit yet.
            // Keep the retry action reachable without claiming audio is recording.
            status.HasPendingSave = true;
            status.HasRecordingFault = true;
            status.ActiveFilePath = _activeRecordingFilePath;
            status.WarningMessage = "Đã dừng thu âm nhưng chưa lưu vào lịch sử. Bấm Dừng & Lưu để thử lại.";
        }
        status.IsAudioCheck = (status.IsRecording || status.HasPendingSave) && _activePendingRecording?.IsAudioCheck == true;
        return status;
    }

    private void StartLiveCaptionIfIdle()
    {
        lock (_jobStartLock)
        {
            if (!_activeJobByMeeting.IsEmpty)
            {
                _liveCaption.ReportUnavailable("Đang có tác vụ AI khác. Hãy bật lại phụ đề khi tác vụ kết thúc.");
                return;
            }
            try
            {
                var settings = _settingsStore.GetSnapshot();
                var model = _whisperManager.ResolveInstalledModel(settings.LocalWhisperModelPath);
                _liveCaption.Start(model, settings, _recorder.GetStatus);
            }
            catch (Exception)
            {
                _liveCaption.ReportUnavailable("Chưa có model Whisper Offline. Ghi âm chính vẫn tiếp tục.");
            }
        }
    }

    private (JobStatus Job, bool AlreadyRunning) StartOrGetBackgroundAiJob(string meetingId, string action, AiActionRequest body)
    {
        lock (_jobStartLock)
        {
        // Prevent duplicate simultaneous AI jobs on the same meeting
        if (_activeJobByMeeting.TryGetValue(meetingId, out var existingJobId) &&
            _jobs.TryGetValue(existingJobId, out var existingJob) &&
            existingJob.State == "running")
        {
            return (existingJob, true);
        }

        // After the durable STT commit, "process again" must not resend audio or
        // rerun expensive local recognition if the summary failed/cancelled.
        // Explicit transcribe remains available for changing STT/model/language.
        bool resumeSummary = action == "pipeline" && _repo.GetById(meetingId)?.CanResumePipelineSummary() == true;
        if (resumeSummary) action = "summarize";

        // Prune old finished jobs so _jobs never grows unbounded in long-running sessions
        if (_jobs.Count > 100)
        {
            foreach (var kv in _jobs)
            {
                if (kv.Value.State != "running")
                    _jobs.TryRemove(kv.Key, out _);
            }
        }

        var job = new JobStatus
        {
            JobId = Guid.NewGuid().ToString("N")[..10],
            MeetingId = meetingId,
            Type = action,
            State = "running",
            Message = action == "summarize" ? "Đang chuẩn bị tóm tắt cuộc họp..." : "Đang chuẩn bị chuyển giọng nói sang văn bản..."
        };
        var captionDrain = _liveCaption.Stop();
        var jobSettings = _settingsStore.GetSnapshot();
        var jobCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        _jobs[job.JobId] = job;
        _jobTokens[job.JobId] = jobCts;
        _activeJobByMeeting[meetingId] = job.JobId;

        _ = Task.Run(async () =>
        {
            bool gateHeld = false;
            string? directCleanupWarning = null;
            try
            {
                var ct = jobCts.Token;
                job.Message = "Đang chờ lượt xử lý để tránh quá tải bộ nhớ...";
                await _aiJobGate.WaitAsync(ct);
                gateHeld = true;
                await captionDrain.WaitAsync(ct); // release caption model before full recognition
                var settings = jobSettings;
                AppLogger.Info($"AI job started: {action}, STT={settings.ActiveSttProvider}, summary={body.Provider ?? settings.ActiveLlmProvider}");

                if (action == "gemini-direct")
                {
                    var snapshot = _repo.GetById(meetingId) ?? throw new InvalidOperationException("Không tìm thấy cuộc họp.");
                    var cfg = settings.GetProviderConfig(LlmProviderType.Gemini);
                    if (!string.IsNullOrWhiteSpace(body.Model)) cfg.SelectedModel = body.Model;
                    var templateId = string.IsNullOrWhiteSpace(body.TemplateId) ? settings.DefaultTemplateId : body.TemplateId;
                    RequireJobUpdate(meetingId,m=>{m.Status=MeetingStatus.Summarizing;m.LastError=null;});
                    var summary = await _llm.DirectAudio.SummarizeAsync(snapshot.AudioFilePath ?? "",snapshot.DurationSeconds,
                        cfg,templateId,settings.CustomSummaryPrompt,settings.SummaryLanguage,msg=>job.Message=msg,ct,warning=>directCleanupWarning=warning);
                    ct.ThrowIfCancellationRequested();
                    RequireJobUpdate(meetingId,m=>{
                        m.PipelineSummaryPending=false;
                        m.SummaryMarkdown="> Nguồn: Gemini Audio trực tiếp — không tạo bản gỡ băng đầy đủ.\n\n"+summary;
                        m.SummaryNeedsReview=true;
                        m.SummaryTemplateId=templateId;
                        m.SummaryProviderUsed="Google Gemini Audio trực tiếp";
                        m.SummaryModelUsed=cfg.SelectedModel;
                        m.Status=MeetingStatus.Completed;
                    });
                }

                if (action is "transcribe" or "pipeline")
                {
                    var snapshot = _repo.GetById(meetingId) ?? throw new InvalidOperationException("Không tìm thấy cuộc họp.");
                    if (string.IsNullOrWhiteSpace(snapshot.AudioFilePath) || !File.Exists(snapshot.AudioFilePath))
                        throw new InvalidOperationException("Cuộc họp này không có file ghi âm để chuyển sang văn bản.");

                    var audioPath = snapshot.AudioFilePath;
                    RequireJobUpdate(meetingId, m =>
                    {
                        m.Status = MeetingStatus.Transcribing;
                        m.LastError = null;
                    });

                    // The quick provider selection is authoritative for providers that support audio.
                    // A saved OpenAI STT setting must never send a Gemini/offline recording to OpenAI.
                    var selectedProvider = body.Provider ?? (action == "pipeline" ? settings.ActiveLlmProvider : (LlmProviderType?)null);
                    settings.ActiveSttProvider = body.SttProvider ?? ResolveSpeechProvider(selectedProvider, settings.ActiveSttProvider);
                    if (settings.ActiveSttProvider == SttProviderType.LocalWhisper)
                        settings.LocalWhisperModelPath = _whisperManager.ResolveInstalledModel(settings.LocalWhisperModelPath);
                    if (!string.IsNullOrWhiteSpace(body.SttLanguage)) settings.SttLanguage = body.SttLanguage;

                    var result = await _stt.TranscribeAsync(
                        audioPath,
                        settings,
                        _recorder,
                        msg => job.Message = msg,
                        ct,
                        _repo.GetSpeechCheckpointPath(meetingId));

                    ct.ThrowIfCancellationRequested();
                    if (string.IsNullOrWhiteSpace(result.FullText))
                    {
                        _repo.ClearSpeechCheckpoint(meetingId);
                        throw new InvalidOperationException("Không nhận diện được lời nói. Kiểm tra file ghi âm hoặc ngôn ngữ; bản ghi gốc và biên bản cũ vẫn được giữ.");
                    }
                    RequireJobUpdate(meetingId, m =>
                    {
                        if (!string.IsNullOrWhiteSpace(m.SummaryMarkdown)) m.SummaryNeedsReview = true;
                        m.Segments = result.Segments;
                        m.FullTranscript = result.FullText;
                        m.SttEngineUsed = result.EngineDescription;
                        m.TranscriptLanguage = result.Language;
                        if (m.DurationSeconds <= 0 && result.Segments.Count > 0)
                        {
                            m.DurationSeconds = result.Segments.Max(s => s.EndSeconds);
                        }
                        m.PipelineSummaryPending = action == "pipeline";
                        m.Status = MeetingStatus.Transcribed;
                    });
                    _repo.ClearSpeechCheckpoint(meetingId);
                }

                if (action is "summarize" or "pipeline")
                {
                    ct.ThrowIfCancellationRequested();
                    var snapshot = _repo.GetById(meetingId) ?? throw new InvalidOperationException("Không tìm thấy cuộc họp.");
                    if (string.IsNullOrWhiteSpace(snapshot.FullTranscript))
                        throw new InvalidOperationException("Chưa có văn bản cuộc họp (transcript) để tóm tắt.");

                    int reviewCount = MeetingEvidence.ReviewCount(snapshot);
                    var transcriptToSummarize = MeetingEvidence.UsableTranscript(snapshot);
                    if (string.IsNullOrWhiteSpace(transcriptToSummarize))
                        throw new InvalidOperationException("Tất cả lời thoại đang cần xác minh. Hãy nghe lại và xác nhận trước khi lập biên bản. Bản ghi và biên bản cũ vẫn được giữ.");
                    var provider = body.Provider ?? settings.ActiveLlmProvider;
                    var cfg = settings.GetProviderConfig(provider);
                    if (!string.IsNullOrWhiteSpace(body.Model)) cfg.SelectedModel = body.Model;
                    var templateId = !string.IsNullOrWhiteSpace(body.TemplateId) ? body.TemplateId : settings.DefaultTemplateId;

                    RequireJobUpdate(meetingId, m =>
                    {
                        m.Status = MeetingStatus.Summarizing;
                        m.LastError = null;
                    });

                    job.Message = (resumeSummary ? "Lời thoại đã lưu · Không nhận diện lại. " : "") + $"Đang tóm tắt bằng {ProviderConfig.GetDisplayName(provider)} ({cfg.SelectedModel})...";

                    var summary = await _llm.SummarizeMeetingAsync(
                        cfg,
                        transcriptToSummarize,
                        templateId,
                        settings.CustomSummaryPrompt,
                        settings.SummaryLanguage,
                        settings.Temperature,
                        ct,
                        msg => job.Message = msg);

                    ct.ThrowIfCancellationRequested();
                    RequireJobUpdate(meetingId, m =>
                    {
                        m.PipelineSummaryPending = false;
                        m.SummaryMarkdown = reviewCount == 0 ? summary :
                            $"> Biên bản tạm: {reviewCount} đoạn lời thoại cần xác minh chưa được đưa vào nội dung.\n\n" + summary;
                        m.SummaryNeedsReview = reviewCount > 0;
                        m.SummaryTemplateId = templateId;
                        m.SummaryProviderUsed = ProviderConfig.GetDisplayName(provider);
                        m.SummaryModelUsed = cfg.SelectedModel;
                        m.Status = MeetingStatus.Completed;
                    });
                }

                job.State = "completed";
                job.Message = "Hoàn thành!";
                AppLogger.Info("AI job completed: " + action);
            }
            catch (OperationCanceledException) when (jobCts.IsCancellationRequested)
            {
                job.Message = "Đã hủy tiến trình theo yêu cầu." + (directCleanupWarning == null ? "" : " " + directCleanupWarning);
                job.State = "cancelled";
                TryPersistJobState(meetingId, m =>
                {
                    if (directCleanupWarning != null) m.LastError = directCleanupWarning;
                    if (m.Status is MeetingStatus.Transcribing or MeetingStatus.Summarizing)
                    {
                        m.Status = !string.IsNullOrWhiteSpace(m.SummaryMarkdown)
                            ? MeetingStatus.Completed
                            : (!string.IsNullOrWhiteSpace(m.FullTranscript) ? MeetingStatus.Transcribed : MeetingStatus.Recorded);
                    }
                });
            }
            catch (Exception ex)
            {
                AppLogger.Warn("AI job failed: " + action + " (" + ex.GetType().Name + ")");
                job.State = "failed";
                job.Error = ex.Message + (directCleanupWarning == null ? "" : " " + directCleanupWarning);
                job.Message = $"Lỗi: {job.Error}";

                TryPersistJobState(meetingId, m =>
                {
                    m.Status = MeetingStatus.Error;
                    m.LastError = job.Error + (m.CanResumePipelineSummary() && action != "transcribe"
                        ? " Lời thoại đã lưu. Chọn Tiếp tục tóm tắt để không nhận diện lại." : "");
                });
            }
            finally
            {
                if (gateHeld) _aiJobGate.Release();
                // A null GetById can mean a transient read error, not deletion.
                // Explicit Delete owns checkpoint deletion. Always release the
                // active job registration even when disk IO has failed.
                _activeJobByMeeting.TryRemove(new KeyValuePair<string, string>(meetingId, job.JobId));
                if (_jobTokens.TryRemove(job.JobId, out var ctsToDispose))
                {
                    ctsToDispose.Dispose();
                }
            }
        });

        return (job, false);
        }
    }

    // Native UI polling must not deserialize and serialize the entire meeting (hours of
    // transcript/segments). No HTTP endpoint or mutable job reference is exposed here.
    public JobStatus? GetNativeJobStatus(string jobId)
    {
        if (!_inProcessOnly) throw new InvalidOperationException("Native host required.");
        if (!_jobs.TryGetValue(jobId, out var j)) return null;
        var state = _activeJobByMeeting.ContainsKey(j.MeetingId) ? "running" : j.State;
        return new JobStatus { JobId=j.JobId, MeetingId=j.MeetingId, Type=j.Type,
            State=state, Message=j.Message, Error=j.Error, StartedAtUtc=j.StartedAtUtc };
    }

    public bool HasNativeJobs
    {
        get
        {
            if (!_inProcessOnly) throw new InvalidOperationException("Native host required.");
            return !_activeJobByMeeting.IsEmpty;
        }
    }

    // Cancel every job, including jobs not displayed in the current meeting.
    // Do not exit while a worker is still committing a checkpoint or history.
    public async Task<bool> DrainNativeJobsAsync(TimeSpan timeout)
    {
        if (!_inProcessOnly) throw new InvalidOperationException("Native host required.");
        var deadline=System.Diagnostics.Stopwatch.StartNew();
        while (!_activeJobByMeeting.IsEmpty)
        {
            foreach(var cts in _jobTokens.Values)
                try { cts.Cancel(); } catch(ObjectDisposedException) { }
            if(deadline.Elapsed>=timeout) return false;
            await Task.Delay(100).ConfigureAwait(false);
        }
        return true;
    }

    private void RequireJobUpdate(string meetingId, Action<MeetingRecord> update)
    {
        if (_repo.Update(meetingId, update) == null)
            throw new IOException("Chưa lưu được kết quả cuộc họp. Kiểm tra quyền và dung lượng ổ đĩa rồi thử lại. Bản ghi và tiến độ nhận diện được giữ.");
    }

    private void TryPersistJobState(string meetingId, Action<MeetingRecord> update)
    {
        try { RequireJobUpdate(meetingId, update); }
        catch (Exception ex) { AppLogger.Error("Job history update failed; preserving recording/checkpoint", ex); }
    }

    private void ServeStaticAsset(string requestPath, DispatchResponse res)
    {
        var normalized = string.IsNullOrWhiteSpace(requestPath) || requestPath == "/"
            ? "index.html"
            : requestPath.TrimStart('/');

        var asset = _staticAssetResolver(normalized);
        if (asset == null)
        {
            res.StatusCode = 404;
            var msg = Encoding.UTF8.GetBytes("Not found");
            res.OutputStream.Write(msg, 0, msg.Length);
            res.Close();
            return;
        }

        res.StatusCode = 200;
        res.ContentType = asset.Value.ContentType;
        res.ContentLength64 = asset.Value.Bytes.Length;
        res.OutputStream.Write(asset.Value.Bytes, 0, asset.Value.Bytes.Length);
        res.Close();
    }

    private static async Task StreamAudioWithRangeAsync(DispatchRequest req, DispatchResponse res, string filePath)
    {
        var fileInfo = new FileInfo(filePath);
        long totalLength = fileInfo.Length;
        if (totalLength <= 0)
        {
            res.StatusCode = 204;
            res.Close();
            return;
        }

        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        res.ContentType = ext switch
        {
            ".wav" => "audio/wav",
            ".mp3" => "audio/mpeg",
            ".m4a" => "audio/mp4",
            ".ogg" => "audio/ogg",
            ".webm" => "audio/webm",
            _ => "application/octet-stream"
        };
        res.Headers.Add("Accept-Ranges", "bytes");

        long start = 0;
        long end = totalLength - 1;
        var rangeHeader = req.Headers["Range"];

        if (!string.IsNullOrWhiteSpace(rangeHeader) && rangeHeader.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
        {
            var rangeParts = rangeHeader["bytes=".Length..].Split('-');
            if (long.TryParse(rangeParts[0], out var parsedStart))
            {
                if (parsedStart >= totalLength || parsedStart < 0)
                {
                    res.StatusCode = 416;
                    res.Headers.Add("Content-Range", $"bytes */{totalLength}");
                    res.Close();
                    return;
                }
                start = parsedStart;
            }
            if (rangeParts.Length > 1 && long.TryParse(rangeParts[1], out var parsedEnd))
            {
                end = Math.Clamp(parsedEnd, start, totalLength - 1);
            }
            res.StatusCode = 206;
            res.Headers.Add("Content-Range", $"bytes {start}-{end}/{totalLength}");
        }
        else
        {
            res.StatusCode = 200;
        }

        long lengthToSend = end - start + 1;
        res.ContentLength64 = lengthToSend;

        try
        {
            await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            fs.Position = start;
            var buffer = new byte[65536];
            long remaining = lengthToSend;
            while (remaining > 0)
            {
                int toRead = (int)Math.Min(buffer.Length, remaining);
                int read = await fs.ReadAsync(buffer.AsMemory(0, toRead));
                if (read <= 0) break;
                await res.OutputStream.WriteAsync(buffer.AsMemory(0, read));
                remaining -= read;
            }
        }
        catch (HttpListenerException) { /* Client aborted seek mid-stream */ }
        catch (IOException) { /* Client closed socket */ }
        finally
        {
            try { res.Close(); } catch { }
        }
    }

    private sealed class RequestTooLargeException : Exception { }

    private static async Task<T?> ReadJsonAsync<T>(DispatchRequest req)
    {
        const int maxBytes = 32 * 1024 * 1024;
        if (req.ContentLength64 > maxBytes) throw new RequestTooLargeException();
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await req.InputStream.ReadAsync(chunk)) > 0)
        {
            if (buffer.Length + read > maxBytes) throw new RequestTooLargeException();
            buffer.Write(chunk, 0, read);
        }
        var text = (req.ContentEncoding ?? Encoding.UTF8).GetString(buffer.ToArray()).TrimStart('\uFEFF');
        if (string.IsNullOrWhiteSpace(text)) return default;
        return JsonSerializer.Deserialize<T>(text, JsonOptions);
    }

    private static async Task WriteJsonAsync(DispatchResponse res, object data, int statusCode = 200)
    {
        var json = JsonSerializer.Serialize(data, JsonOptions);
        var bytes = Encoding.UTF8.GetBytes(json);
        res.StatusCode = statusCode;
        res.ContentType = "application/json; charset=utf-8";
        res.ContentLength64 = bytes.Length;
        await res.OutputStream.WriteAsync(bytes);
        res.Close();
    }

    private static Task WriteErrorAsync(DispatchResponse res, int statusCode, string message)
        => WriteJsonAsync(res, new { ok = false, error = message }, statusCode);

    private static int GetFreeTcpPort()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    public void Dispose()
    {
        _cts.Cancel();
        _liveCaption.Dispose();
        foreach (var kv in _jobTokens)
        {
            try { kv.Value.Cancel(); kv.Value.Dispose(); } catch { }
        }
        _jobTokens.Clear();
        try { _listener?.Stop(); } catch { }
        try { _listener?.Close(); } catch { }
        _cts.Dispose();
    }

    private sealed class LoadModelsRequest
    {
        public LlmProviderType Provider { get; set; }
        public string? ApiKey { get; set; }
        public string? BaseUrl { get; set; }
    }

    private sealed class WhisperDownloadRequest
    {
        public string ModelId { get; set; } = string.Empty;
    }

    private sealed class GainUpdateRequest
    {
        public float SystemGain { get; set; } = 1.0f;
        public float MicGain { get; set; } = 1.15f;
    }

    private sealed class ExportSaveRequest
    {
        public string? Format { get; set; }
        public bool? IncludeTranscript {get;set;}
        public bool? IncludeNotes {get;set;}
        public bool RequireActionRows {get;set;}
    }

    private sealed class AssistantSettingsRequest
    {
        public bool? Enabled { get; set; }
        public bool? Alerts { get; set; }
        public bool? Voice { get; set; }
    }
    private sealed class LiveCaptionRequest { public bool Enabled { get; set; } }
    private sealed class StartRecordingRequest
    {
        public bool IsAudioCheck { get; set; }
        public bool LiveCaptionEnabled { get; set; }
        public string? Title { get; set; }
        public RecordingMode? Mode { get; set; }
        public string? OutputDeviceId { get; set; }
        public string? MicDeviceId { get; set; }
        public float? SystemGain { get; set; }
        public float? MicGain { get; set; }
    }

    private sealed class UploadRejectedException(int statusCode, string message) : Exception(message)
    {
        public int StatusCode { get; } = statusCode;
    }

    private sealed class SegmentReviewRequest
    {
        public int Index { get; set; } = -1;
        public DateTimeOffset ExpectedUpdatedAt { get; set; }
        public string? Speaker { get; set; }
        public bool NeedsReview { get; set; }
        public bool ApplySameSpeaker { get; set; }
        public bool FlagOnly { get; set; }
    }

    private sealed class StaleMeetingEditException : Exception { }

    private sealed class UpdateMeetingRequest
    {
        public string? ExpectedFullTranscript { get; set; }
        public string? ExpectedSummaryMarkdown { get; set; }
        public bool ConfirmSummaryReview { get; set; }
        public string? Title { get; set; }
        public string? FullTranscript { get; set; }
        public string? SummaryMarkdown { get; set; }
        public string? Notes { get; set; }
    }

    private sealed class CreateTextMeetingRequest
    {
        public string? Title { get; set; }
        public string? Transcript { get; set; }
    }

    private sealed class AiActionRequest
    {
        public LlmProviderType? Provider { get; set; }
        public string? Model { get; set; }
        public string? TemplateId { get; set; }
        public SttProviderType? SttProvider { get; set; }
        public bool AudioConsent { get; set; }
        public string? SttLanguage { get; set; }
    }

    private sealed class ChatRequest
    {
        public string? Question { get; set; }
        public LlmProviderType? Provider { get; set; }
        public string? Model { get; set; }
    }
}
