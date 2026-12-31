using System.Diagnostics;
using System.Globalization;
using System.Media;
using System.Speech.Recognition;
using System.Speech.Synthesis;
using Microsoft.Win32;

namespace SysPulseMonitor.Services;

/// <summary>
/// Pure native Windows 10/11 Speech Synthesis (TTS) & Offline Voice Command Recognition (STT)
/// powered by System.Speech (SAPI5) + Windows 10/11 OneCore WinRT Vietnamese Voices (Microsoft An).
/// Zero WebView, zero cloud API keys, zero external downloads.
/// </summary>
public sealed class JarvisVoiceService : IDisposable
{
    private readonly object _lock = new();
    private SpeechSynthesizer? _synth;
    private SpeechRecognitionEngine? _recognizer;
    private CancellationTokenSource? _oneCoreCts;
    private SoundPlayer? _oneCorePlayer;
    private readonly LocalVietnameseVoice _localVoice = new();
    private readonly BundledVietnameseVoice _bundledVoice;
    private readonly CancellationTokenSource _bundlePrepCts = new();
    private Task? _bundlePreparation;
    public bool BundledVoiceFilesPresent => _bundledVoice.FilesPresent;
    public bool IsCompactVoiceUpdate => BundledVietnameseVoice.IsCompactUpdate;
    public string BundledVoicePreparationState { get; private set; } = "idle";
    public event Action? BundledVoicePreparationChanged;
    private void SetBundlePreparationState(string state)
    {
        BundledVoicePreparationState=state;
        try { BundledVoicePreparationChanged?.Invoke(); } catch { }
    }
    public async Task InstallBundledVoiceAsync(IProgress<string>? progress, CancellationToken ct)
    {
        SetBundlePreparationState("preparing");
        try { await _bundledVoice.InstallAsync(progress, ct).ConfigureAwait(false); SetBundlePreparationState("ready"); }
        catch(OperationCanceledException) { SetBundlePreparationState("cancelled"); throw; }
        catch { SetBundlePreparationState("failed"); throw; }
    }

    // Preparing files does not play any speech, make network requests or alter selected engine.
    public Task PrepareBundledVoice()
    {
        lock (_lock)
        {
            if (_disposed) return Task.CompletedTask;
            if (_bundlePreparation != null) return _bundlePreparation;
            if (BundledVietnameseVoice.IsCompactUpdate && !Directory.Exists(_bundledVoice.Root))
            {
                SetBundlePreparationState("missing");
                _bundlePreparation = Task.CompletedTask;
                return _bundlePreparation;
            }
            var token = _bundlePrepCts.Token;
            _bundlePreparation = Task.Run(async () =>
            {
                try { await InstallBundledVoiceAsync(null,token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (Exception ex) { if (!token.IsCancellationRequested) VoiceError?.Invoke("Voice R2: " + ex.Message); }
            });
            return _bundlePreparation;
        }
    }
    private CancellationTokenSource? _localCts;
    private SoundPlayer? _localPlayer;
    public bool LocalVoiceFilesPresent => _localVoice.FilesPresent;
    public Task InstallLocalVoiceAsync(IProgress<string>? progress, CancellationToken ct)
        => _localVoice.InstallAsync(progress, ct);
    public event Action<string>? VoiceError;
    private bool _hasSapiVietnameseVoice;
    private bool _hasOneCoreVietnameseVoice;
    private string? _viVoiceName;
    private string? _oneCoreViVoiceName;
    private string? _enVoiceName;
    private bool _isSpeaking;
    private bool _isListening;
    private bool _disposed;

    public bool IsSpeaking => _isSpeaking;
    public bool IsListening => _isListening;
    public bool HasVietnameseVoice => _hasSapiVietnameseVoice || _hasOneCoreVietnameseVoice;
    public string ActiveVietnameseVoiceDisplayName => _viVoiceName ?? _oneCoreViVoiceName ?? "";
    public string ActiveEnglishVoiceDisplayName => _enVoiceName ?? "";
    public bool IsVoiceEngineAvailable { get; private set; }
    public bool IsMicRecognizerAvailable { get; private set; }

    public event Action<bool>? SpeakingStateChanged;
    public event Action<bool>? ListeningStateChanged;
    public event Action<int>? AudioLevelChanged;
    public event Action<string>? CommandRecognized;

    public JarvisVoiceService(string? bundledVoiceRoot = null)
    {
        _bundledVoice = new BundledVietnameseVoice(bundledVoiceRoot);
        if (!OperatingSystem.IsWindows()) return;
        InitializeSynthesizer();
        DetectOneCoreVietnameseVoice();
        CheckRecognizerAvailability();
    }

    private void InitializeSynthesizer()
    {
        try
        {
            _synth = new SpeechSynthesizer();
            _synth.SetOutputToDefaultAudioDevice();
            _synth.SpeakStarted += (_, _) =>
            {
                _isSpeaking = true;
                SpeakingStateChanged?.Invoke(true);
            };
            _synth.SpeakCompleted += (_, _) =>
            {
                if (_localCts != null || _oneCoreCts != null) return;
                _isSpeaking = false;
                SpeakingStateChanged?.Invoke(false);
            };

            var voices = _synth.GetInstalledVoices().Where(v => v.Enabled).Select(v => v.VoiceInfo).ToList();
            var viVoice = voices.FirstOrDefault(v => v.Culture.Name.StartsWith("vi", StringComparison.OrdinalIgnoreCase));
            if (viVoice != null)
            {
                _hasSapiVietnameseVoice = true;
                _viVoiceName = viVoice.Name;
            }

            // Prefer male British/US Pulse-like voice (George, David, Mark) when speaking English
            var enVoice = voices.FirstOrDefault(v => v.Culture.Name.StartsWith("en", StringComparison.OrdinalIgnoreCase) &&
                                                     (v.Name.Contains("George", StringComparison.OrdinalIgnoreCase) ||
                                                      v.Name.Contains("David", StringComparison.OrdinalIgnoreCase) ||
                                                      v.Name.Contains("Mark", StringComparison.OrdinalIgnoreCase)))
                          ?? voices.FirstOrDefault(v => v.Culture.Name.StartsWith("en", StringComparison.OrdinalIgnoreCase))
                          ?? voices.FirstOrDefault();

            _enVoiceName = enVoice?.Name;
            IsVoiceEngineAvailable = voices.Count > 0;
        }
        catch
        {
            IsVoiceEngineAvailable = false;
            try { _synth?.Dispose(); } catch { }
            _synth = null;
        }
    }

    /// <summary>
    /// Detects Windows 10/11 OneCore Vietnamese voices (e.g. Microsoft An - vi-VN) stored in Speech_OneCore
    /// registry hive, which legacy SAPI5 SpeechSynthesizer does not enumerate by default.
    /// </summary>
    private void DetectOneCoreVietnameseVoice()
    {
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Speech_OneCore\Voices\Tokens", writable: false);
            if (root == null) return;
            foreach (var sub in root.GetSubKeyNames())
            {
                using var token = root.OpenSubKey(sub, writable: false);
                using var attrs = token?.OpenSubKey("Attributes", writable: false);
                string langHex = attrs?.GetValue("Language")?.ToString() ?? "";
                string name = attrs?.GetValue("Name")?.ToString() ?? token?.GetValue("")?.ToString() ?? sub;
                // 042A / 42A is LCID for Vietnamese (vi-VN)
                if (langHex.Contains("42A", StringComparison.OrdinalIgnoreCase)
                    || sub.Contains("viVN", StringComparison.OrdinalIgnoreCase)
                    || sub.Contains("vi-VN", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("Vietnamese", StringComparison.OrdinalIgnoreCase))
                {
                    _hasOneCoreVietnameseVoice = true;
                    _oneCoreViVoiceName = name;
                    IsVoiceEngineAvailable = true;
                    break;
                }
            }
        }
        catch { }
    }

    public static void OpenWindowsVietnameseVoiceSettings()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:speech") { UseShellExecute = true });
        }
        catch { }
    }

    private void CheckRecognizerAvailability()
    {
        try
        {
            IsMicRecognizerAvailable = SpeechRecognitionEngine.InstalledRecognizers().Count > 0;
        }
        catch
        {
            IsMicRecognizerAvailable = false;
        }
    }

    public void Speak(string spokenVi, string spokenEn, bool preferVietnamese, int rate = 0, int volume = 85, bool useLocalVietnamese = false, bool useBundledVietnamese = false)
    {
        if (!OperatingSystem.IsWindows() || _disposed) return;

        lock (_lock)
        {
            StopLocalLocked();
            StopOneCoreLocked();
            try { _synth?.SpeakAsyncCancelAll(); } catch { }

            if (preferVietnamese && useBundledVietnamese)
            {
                if (string.IsNullOrWhiteSpace(spokenVi)) return;
                // The pack lives in user-writable LocalAppData; never run it from an elevated UI.
                try
                {
                    using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
                    if (new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator))
                    {
                        VoiceError?.Invoke("Mở SysPulse ở quyền thường để dùng giọng AI tích hợp / Open SysPulse as a standard user for bundled voice.");
                        _isSpeaking = false;
                        SpeakingStateChanged?.Invoke(false);
                        return;
                    }
                }
                catch { VoiceError?.Invoke("Cannot verify standard-user voice process."); return; }
                StartLocalVietnameseLocked(spokenVi, rate, volume, bundled: true);
                return; // Never fall back silently.
            }

            if (preferVietnamese && useLocalVietnamese)
            {
                if (string.IsNullOrWhiteSpace(spokenVi)) return;
                if (!LocalVoiceFilesPresent)
                {
                    _isSpeaking = false;
                    SpeakingStateChanged?.Invoke(false);
                    VoiceError?.Invoke("Gói giọng Việt cũ không có; chọn giọng Việt tích hợp R2 / Legacy pack absent; select bundled R2.");
                    return;
                }
                StartLocalVietnameseLocked(spokenVi, rate, volume);
                return; // No Windows or cloud fallback when local mode selected.
            }

            // 1. Prefer SAPI5 Vietnamese voice if installed (0ms latency, fully offline)
            if (preferVietnamese && _hasSapiVietnameseVoice && _synth != null && !string.IsNullOrWhiteSpace(_viVoiceName) && !string.IsNullOrWhiteSpace(spokenVi))
            {
                try
                {
                    _synth.Rate = Math.Clamp(rate, -4, 4);
                    _synth.Volume = Math.Clamp(volume, 10, 100);
                    _synth.SelectVoice(_viVoiceName);
                    _synth.SpeakAsync(spokenVi);
                    return;
                }
                catch { }
            }

            // 2. Use Windows 10/11 OneCore Vietnamese voice (Microsoft An - vi-VN) via native WinRT SpeechSynthesizer
            if (preferVietnamese && _hasOneCoreVietnameseVoice && !string.IsNullOrWhiteSpace(spokenVi))
            {
                StartOneCoreVietnameseLocked(spokenVi, rate, volume);
                return;
            }

            // 3. Fallback to crisp English Pulse voice (with full Vietnamese subtitles in HUD)
            if (_synth == null || !IsVoiceEngineAvailable) return;
            try
            {
                _synth.Rate = Math.Clamp(rate, -4, 4);
                _synth.Volume = Math.Clamp(volume, 10, 100);
                if (!string.IsNullOrWhiteSpace(_enVoiceName))
                    _synth.SelectVoice(_enVoiceName);

                string textToSpeak = !string.IsNullOrWhiteSpace(spokenEn) ? spokenEn : spokenVi;
                if (!string.IsNullOrWhiteSpace(textToSpeak))
                    _synth.SpeakAsync(textToSpeak);
            }
            catch
            {
                _isSpeaking = false;
                SpeakingStateChanged?.Invoke(false);
            }
        }
    }

    private void StartLocalVietnameseLocked(string text, int rate, int volume, bool bundled = false)
    {
        var cts = new CancellationTokenSource();
        _localCts = cts;
        var ct = cts.Token;
        _isSpeaking = true;
        SpeakingStateChanged?.Invoke(true);
        string dir = Path.Combine(Path.GetTempPath(), "SysPulseVoice-" + Guid.NewGuid().ToString("N"));
        _ = Task.Run(async () =>
        {
            SoundPlayer? player = null;
            try
            {
                Directory.CreateDirectory(dir);
                string wav = Path.Combine(dir,"voice.wav");
                double seconds = bundled
                    ? await _bundledVoice.SynthesizeAsync(text,wav,rate,volume,ct)
                    : await _localVoice.SynthesizeAsync(text,wav,rate,volume,ct);
                player = new SoundPlayer(wav);
                player.Load();
                lock (_lock)
                {
                    if (_localCts != cts || ct.IsCancellationRequested) return;
                    _localPlayer = player;
                    player.Play();
                }
                await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(seconds,0.05,180)),ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (!ct.IsCancellationRequested)
                    VoiceError?.Invoke("Giọng Việt AI chưa đọc được / Local voice error: " + ex.Message);
            }
            finally
            {
                lock(_lock)
                {
                    if(_localCts == cts)
                    {
                        _localCts=null; _localPlayer=null; _isSpeaking=false;
                        SpeakingStateChanged?.Invoke(false);
                    }
                }
                player?.Dispose();
                try { Directory.Delete(dir,true); } catch { }
                cts.Dispose();
            }
        });
    }

    private void StopLocalLocked()
    {
        try { _localCts?.Cancel(); } catch { }
        try { _localPlayer?.Stop(); } catch { }
        _localCts = null;
        _localPlayer = null;
    }

    private void StartOneCoreVietnameseLocked(string textVi, int rate, int volume)
    {
        var cts = new CancellationTokenSource();
        _oneCoreCts = cts;
        var ct = cts.Token;

        _isSpeaking = true;
        SpeakingStateChanged?.Invoke(true);

        double speakingRate = Math.Clamp(1.0 + rate * 0.12, 0.55, 1.8);
        double audioVol = Math.Clamp(volume / 100.0, 0.1, 1.0);
        string id = Guid.NewGuid().ToString("N");
        string wavPath = Path.Combine(Path.GetTempPath(), $"syspulse_jarvis_{id}.wav");
        string txtPath = Path.Combine(Path.GetTempPath(), $"syspulse_jarvis_{id}.txt");
        string psPath = Path.Combine(Path.GetTempPath(), $"syspulse_jarvis_{id}.ps1");

        _ = Task.Run(async () =>
        {
            try
            {
                await File.WriteAllTextAsync(txtPath, textVi, System.Text.Encoding.UTF8, ct);
                string psScript =
                    "param($inTxt,$outWav,$r,$v)\r\n" +
                    "$ErrorActionPreference='Stop'\r\n" +
                    "Add-Type -AssemblyName System.Runtime.WindowsRuntime\r\n" +
                    "$asTaskGeneric=([System.WindowsRuntimeSystemExtensions].GetMethods()|Where-Object{$_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'})[0]\r\n" +
                    "function AwaitWinRT($op,$t){ $m=$asTaskGeneric.MakeGenericMethod($t); $task=$m.Invoke($null,@($op)); $task.Wait(); return $task.Result }\r\n" +
                    "[Windows.Media.SpeechSynthesis.SpeechSynthesizer,Windows.Media.SpeechSynthesis,ContentType=WindowsRuntime]|Out-Null\r\n" +
                    "$s=[Windows.Media.SpeechSynthesis.SpeechSynthesizer]::new()\r\n" +
                    "$vi=$s.AllVoices|Where-Object{$_.Language -like 'vi*'}|Select-Object -First 1\r\n" +
                    "if($vi){$s.Voice=$vi}\r\n" +
                    "$s.Options.SpeakingRate=[double]$r\r\n" +
                    "$s.Options.AudioVolume=[double]$v\r\n" +
                    "$txt=[System.IO.File]::ReadAllText($inTxt,[System.Text.Encoding]::UTF8)\r\n" +
                    "$stream=AwaitWinRT ($s.SynthesizeTextToStreamAsync($txt)) ([Windows.Media.SpeechSynthesis.SpeechSynthesisStream])\r\n" +
                    "$netStream=[System.IO.WindowsRuntimeStreamExtensions]::AsStreamForRead($stream)\r\n" +
                    "$fs=[System.IO.File]::Create($outWav)\r\n" +
                    "$netStream.CopyTo($fs); $fs.Dispose(); $netStream.Dispose(); $s.Dispose()\r\n";
                await File.WriteAllTextAsync(psPath, psScript, System.Text.Encoding.UTF8, ct);

                var psi = new ProcessStartInfo("powershell.exe")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                psi.ArgumentList.Add("-NoProfile");
                psi.ArgumentList.Add("-NonInteractive");
                psi.ArgumentList.Add("-ExecutionPolicy");
                psi.ArgumentList.Add("Bypass");
                psi.ArgumentList.Add("-File");
                psi.ArgumentList.Add(psPath);
                psi.ArgumentList.Add(txtPath);
                psi.ArgumentList.Add(wavPath);
                psi.ArgumentList.Add(speakingRate.ToString("0.00", CultureInfo.InvariantCulture));
                psi.ArgumentList.Add(audioVol.ToString("0.00", CultureInfo.InvariantCulture));

                using var proc = Process.Start(psi);
                if (proc != null)
                {
                    using var reg = ct.Register(() => { try { if (!proc.HasExited) proc.Kill(); } catch { } });
                    await proc.WaitForExitAsync(ct);
                }

                if (!ct.IsCancellationRequested && File.Exists(wavPath) && new FileInfo(wavPath).Length > 64)
                {
                    using var player = new SoundPlayer(wavPath);
                    lock (_lock) { _oneCorePlayer = player; }
                    player.PlaySync();
                }
            }
            catch { }
            finally
            {
                lock (_lock)
                {
                    _oneCorePlayer = null;
                    if (_oneCoreCts == cts)
                    {
                        _oneCoreCts = null;
                        _isSpeaking = false;
                        SpeakingStateChanged?.Invoke(false);
                    }
                }
                try { if (File.Exists(wavPath)) File.Delete(wavPath); } catch { }
                try { if (File.Exists(txtPath)) File.Delete(txtPath); } catch { }
                try { if (File.Exists(psPath)) File.Delete(psPath); } catch { }
                cts.Dispose();
            }
        });
    }

    public void RefreshInstalledVoices()
    {
        if (!OperatingSystem.IsWindows() || _disposed) return;
        lock (_lock)
        {
            _hasSapiVietnameseVoice = false;
            _hasOneCoreVietnameseVoice = false;
            _viVoiceName = null;
            _oneCoreViVoiceName = null;
            try
            {
                if (_synth != null)
                {
                    var viVoice = _synth.GetInstalledVoices().Where(v => v.Enabled).Select(v => v.VoiceInfo)
                        .FirstOrDefault(v => v.Culture.Name.StartsWith("vi", StringComparison.OrdinalIgnoreCase));
                    if (viVoice != null)
                    {
                        _hasSapiVietnameseVoice = true;
                        _viVoiceName = viVoice.Name;
                    }
                }
            }
            catch { }
            DetectOneCoreVietnameseVoice();
        }
    }

    private void StopOneCoreLocked()
    {
        try { _oneCoreCts?.Cancel(); } catch { }
        try { _oneCorePlayer?.Stop(); } catch { }
        _oneCoreCts = null;
        _oneCorePlayer = null;
    }

    public void StopSpeaking()
    {
        lock (_lock)
        {
            StopLocalLocked();
            StopOneCoreLocked();
            if (_synth != null)
            {
                try { _synth.SpeakAsyncCancelAll(); } catch { }
            }
            _isSpeaking = false;
            SpeakingStateChanged?.Invoke(false);
        }
    }

    public (bool Started, string StatusMessage) StartListening(bool vi)
    {
        if (!OperatingSystem.IsWindows() || _disposed)
            return (false, vi ? "Nhận giọng nói chỉ hỗ trợ trên Windows 10/11." : "Voice recognition requires Windows 10/11.");

        lock (_lock)
        {
            if (_isListening)
            {
                StopListeningLocked();
                return (false, vi ? "Đã dừng nghe micro." : "Stopped listening.");
            }

            try
            {
                StopSpeaking();

                var installed = SpeechRecognitionEngine.InstalledRecognizers();
                // A Vietnamese TTS model is not a speech recognizer. Never switch the microphone silently
                // to a different language, and do not imply Windows cloud typing is offline.
                var info = installed.FirstOrDefault(r => r.Culture.Name.StartsWith(vi ? "vi" : "en", StringComparison.OrdinalIgnoreCase));
                if (info == null)
                    return (false, vi
                        ? "Chưa có bộ nhận dạng tiếng Việt offline trên Windows. Hãy nhập chữ; giọng đọc Việt cục bộ không phải bộ nhận dạng."
                        : "No English offline Windows speech recognizer is installed. Use the text input.");

                _recognizer?.Dispose();
                _recognizer = new SpeechRecognitionEngine(info);
                _recognizer.SetInputToDefaultAudioDevice();

                var choices = vi ? new Choices(
                    "tình trạng máy", "nhiệt độ", "quạt", "pin", "độ chai pin", "ram", "ổ cứng",
                    "cấu hình", "driver", "âm lịch hôm nay", "hướng dẫn", "kiểm tra máy",
                    "bật taskbar", "tắt taskbar", "bật cửa sổ nổi", "tắt cửa sổ nổi", "bật tiếng", "tắt tiếng")
                    : new Choices(
                    "pulse", "status", "system status", "overview", "report", "temperatures", "cpu", "gpu", "cooling",
                    "battery", "battery health", "battery wear", "power", "ram", "memory", "why is pc slow", "top processes",
                    "disk", "storage", "ssd", "smart", "specs", "hardware specs", "network", "lunar calendar", "reminders",
                    "diagnostics", "check pc", "dead pixel test", "keyboard test", "mouse test", "install apps", "settings",
                    "toggle floating", "toggle taskbar", "dark mode", "light mode", "liquid glass", "liquid glass dark",
                    "switch theme", "switch language", "english", "vietnamese", "log csv", "export report", "mute", "unmute", "help");

                var gb = new GrammarBuilder { Culture = info.Culture };
                gb.Append(choices);
                _recognizer.LoadGrammar(new Grammar(gb));

                // Also add free dictation grammar with lower weight if supported
                try { _recognizer.LoadGrammar(new DictationGrammar()); } catch { }

                _recognizer.AudioLevelUpdated += (_, e) => AudioLevelChanged?.Invoke(e.AudioLevel);
                _recognizer.SpeechRecognized += (_, e) =>
                {
                    if (e.Result != null && e.Result.Confidence >= 0.50f && !string.IsNullOrWhiteSpace(e.Result.Text))
                    {
                        string text = e.Result.Text.Trim();
                        // Single-utterance completion handles stopping. UI presents text; no command runs here.
                        if (_isListening) CommandRecognized?.Invoke(text);
                    }
                };
                _recognizer.RecognizeCompleted += (_, _) =>
                {
                    _isListening = false;
                    AudioLevelChanged?.Invoke(0);
                    ListeningStateChanged?.Invoke(false);
                };

                _recognizer.RecognizeAsync(RecognizeMode.Single);
                _isListening = true;
                ListeningStateChanged?.Invoke(true);

                return (true, vi
                    ? "🎙 Đang nghe tiếng Việt offline; hãy kiểm tra chữ trước khi gửi."
                    : "🎙 Listening offline in English; review recognized text before sending.");
            }
            catch (Exception ex)
            {
                StopListeningLocked();
                return (false, vi
                    ? $"Không thể mở Micro ({ex.Message}). Hãy nhập chữ."
                    : $"Could not open microphone ({ex.Message}). Use text input.");
            }
        }
    }

    public void StopListening()
    {
        lock (_lock) StopListeningLocked();
    }

    private void StopListeningLocked()
    {
        _isListening = false;
        if (_recognizer != null)
        {
            try { _recognizer.RecognizeAsyncCancel(); } catch { }
            try { _recognizer.Dispose(); } catch { }
            _recognizer = null;
        }
        AudioLevelChanged?.Invoke(0);
        ListeningStateChanged?.Invoke(false);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            try { _bundlePrepCts.Cancel(); } catch { }
            StopLocalLocked();
            StopOneCoreLocked();
            StopListeningLocked();
            if (_synth != null)
            {
                try { _synth.SpeakAsyncCancelAll(); } catch { }
                try { _synth.Dispose(); } catch { }
                _synth = null;
            }
        }
    }
}
