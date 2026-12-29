using System.Diagnostics;
using MeetingAI.Core.Interfaces;
using MeetingAI.Core.Models;
using MeetingAI.Core.Services;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MeetingAI.App.Audio;

/// <summary>
/// Native Windows 10/11 WASAPI audio recorder capturing System Audio (Loopback - Teams/Zoom/Meet)
/// and Microphone simultaneously, resampling both streams cleanly to 16kHz Mono and mixing in real time
/// with jitter cushioning, overflow trimming, live gain control, and separate VU meters.
/// </summary>
public sealed class WindowsAudioRecorder : IAudioRecorder
{
    private const int TargetSampleRate = 16000;
    private static readonly WaveFormat TargetPcmFormat = new(TargetSampleRate, 16, 1);

    private readonly object _stateLock = new();

    private MMDevice? _renderDevice;
    private MMDevice? _micDevice;
    private WasapiLoopbackCapture? _loopbackCapture;
    private WasapiCapture? _micCapture;
    private BufferedWaveProvider? _loopbackInputBuf;
    private BufferedWaveProvider? _micInputBuf;
    private ISampleProvider? _loopbackResampled;
    private ISampleProvider? _micResampled;
    private WaveFileWriter? _writer;
    private FileStream? _recordingStream;
    private Thread? _mixerThread;
    private CancellationTokenSource? _mixerCts;

    private volatile bool _isRecording;
    private volatile bool _isPaused;
    private volatile bool _mixerFaulted;
    private volatile bool _systemCaptureFailed;
    private volatile bool _micCaptureFailed;
    private volatile float _systemGain = 1.0f;
    private volatile float _micGain = 1.15f;
    private float _systemLevel;
    private float _micLevel;
    private long _totalSamplesWritten;
    private string? _activeFilePath;
    private RecordingMode _activeMode = RecordingMode.Both;
    private string? _systemDeviceName;
    private string? _micDeviceName;
    private string _detectedApp = string.Empty;
    private string? _warningMessage;

    public bool IsRecording => _isRecording;
    public bool IsPaused => _isPaused;

    public IReadOnlyList<AudioDeviceInfo> GetOutputDevices()
    {
        var list = new List<AudioDeviceInfo>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            string? defaultId = null;
            try
            {
                using var def = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                defaultId = def.ID;
            }
            catch { }

            foreach (var dev in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (dev)
                {
                    list.Add(new AudioDeviceInfo
                    {
                        Id = dev.ID,
                        Name = dev.FriendlyName,
                        IsDefault = dev.ID == defaultId,
                        IsLoopback = true
                    });
                }
            }
        }
        catch { }
        return list.OrderByDescending(d => d.IsDefault).ThenBy(d => d.Name).ToList();
    }

    public IReadOnlyList<AudioDeviceInfo> GetInputDevices()
    {
        var list = new List<AudioDeviceInfo>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            string? defaultId = null;
            try
            {
                using var def = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
                defaultId = def.ID;
            }
            catch
            {
                try
                {
                    using var def = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia);
                    defaultId = def.ID;
                }
                catch { }
            }

            foreach (var dev in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            {
                using (dev)
                {
                    list.Add(new AudioDeviceInfo
                    {
                        Id = dev.ID,
                        Name = dev.FriendlyName,
                        IsDefault = dev.ID == defaultId,
                        IsLoopback = false
                    });
                }
            }
        }
        catch { }
        return list.OrderByDescending(d => d.IsDefault).ThenBy(d => d.Name).ToList();
    }

    public string DetectActiveMeetingApp() => MeetingAppDetector.DetectActiveMeetingApp();

    public void UpdateGains(float systemGain, float micGain)
    {
        _systemGain = Math.Clamp(systemGain, 0f, 3f);
        _micGain = Math.Clamp(micGain, 0f, 3f);
    }

    public void StartRecording(
        string outputWavPath,
        RecordingMode mode,
        string? outputDeviceId,
        string? micDeviceId,
        float systemGain,
        float micGain)
    {
        lock (_stateLock)
        {
            if (_isRecording)
                throw new InvalidOperationException("Đang trong quá trình ghi âm. Vui lòng dừng ghi âm hiện tại trước.");

            Directory.CreateDirectory(Path.GetDirectoryName(outputWavPath) ?? ".");
            _activeFilePath = outputWavPath;
            _activeMode = mode;
            _systemDeviceName = null;
            _micDeviceName = null;
            UpdateGains(systemGain, micGain);
            _totalSamplesWritten = 0;
            _systemLevel = 0;
            _micLevel = 0;
            _isPaused = false;
            _mixerFaulted = false;
            _systemCaptureFailed = false;
            _micCaptureFailed = false;
            _warningMessage = null;
            if (GetFreeBytes(outputWavPath) is long free && free < 64L * 1024 * 1024)
                throw new IOException("Dung lượng trống dưới 64 MB. Hãy giải phóng ổ đĩa trước khi ghi âm.");
            _detectedApp = DetectActiveMeetingApp();

            using var enumerator = new MMDeviceEnumerator();

            try
            {
                try
                {
                if (mode is RecordingMode.Both or RecordingMode.SystemOnly)
                {
                    _renderDevice = ResolveDevice(enumerator, DataFlow.Render, outputDeviceId);
                    if (_renderDevice != null)
                    {
                        _systemDeviceName = _renderDevice.FriendlyName;
                        _loopbackCapture = new WasapiLoopbackCapture(_renderDevice);
                        _loopbackInputBuf = new BufferedWaveProvider(_loopbackCapture.WaveFormat)
                        {
                            DiscardOnBufferOverflow = true,
                            ReadFully = true,
                            BufferDuration = TimeSpan.FromSeconds(2)
                        };
                        _loopbackResampled = BuildMono16kFloatPipeline(_loopbackInputBuf);
                        _loopbackCapture.DataAvailable += (sender, e) =>
                        {
                            if (ReferenceEquals(sender, _loopbackCapture) && _isRecording && !_isPaused && e.BytesRecorded > 0)
                            {
                                try { _loopbackInputBuf?.AddSamples(e.Buffer, 0, e.BytesRecorded); } catch { }
                            }
                        };
                        _loopbackCapture.RecordingStopped += (sender, e) =>
                        {
                            if (ReferenceEquals(sender, _loopbackCapture) && _isRecording)
                            {
                                _systemCaptureFailed = true;
                                if (e.Exception != null) AppLogger.Error("System recording stopped unexpectedly", e.Exception);
                                _warningMessage = "Thiết bị loa hệ thống bị gián đoạn. Kiểm tra loa/tai nghe.";
                            }
                        };
                    }
                    else if (mode == RecordingMode.SystemOnly)
                    {
                        throw new InvalidOperationException("Không tìm thấy thiết bị loa/tai nghe để thu âm thanh cuộc họp.");
                    }
                    else
                    {
                        _warningMessage = "Không tìm thấy thiết bị loa hệ thống — đang chỉ ghi âm từ Micro.";
                    }
                }

                }
                catch (Exception ex) when (mode == RecordingMode.Both)
                {
                    _systemCaptureFailed = true;
                    AppLogger.Error("System audio initialization failed", ex);
                    try { _loopbackCapture?.Dispose(); } catch {}
                    _loopbackCapture = null; _loopbackInputBuf = null; _loopbackResampled = null;
                    _warningMessage = "Không khởi tạo được loa hệ thống — sẽ thử ghi âm từ Micro.";
                }
                try
                {
                if (mode is RecordingMode.Both or RecordingMode.MicOnly)
                {
                    _micDevice = ResolveDevice(enumerator, DataFlow.Capture, micDeviceId);
                    if (_micDevice != null)
                    {
                        _micDeviceName = _micDevice.FriendlyName;
                        _micCapture = new WasapiCapture(_micDevice, useEventSync: false, audioBufferMillisecondsLength: 40);
                        _micInputBuf = new BufferedWaveProvider(_micCapture.WaveFormat)
                        {
                            DiscardOnBufferOverflow = true,
                            ReadFully = true,
                            BufferDuration = TimeSpan.FromSeconds(2)
                        };
                        _micResampled = BuildMono16kFloatPipeline(_micInputBuf);
                        _micCapture.DataAvailable += (sender, e) =>
                        {
                            if (ReferenceEquals(sender, _micCapture) && _isRecording && !_isPaused && e.BytesRecorded > 0)
                            {
                                try { _micInputBuf?.AddSamples(e.Buffer, 0, e.BytesRecorded); } catch { }
                            }
                        };
                        _micCapture.RecordingStopped += (sender, e) =>
                        {
                            if (ReferenceEquals(sender, _micCapture) && _isRecording)
                            {
                                _micCaptureFailed = true;
                                if (e.Exception != null) AppLogger.Error("Microphone recording stopped unexpectedly", e.Exception);
                                _warningMessage = "Thiết bị Micro bị ngắt kết nối. Kiểm tra quyền và thiết bị thu âm.";
                            }
                        };
                    }
                    else if (mode == RecordingMode.MicOnly)
                    {
                        throw new InvalidOperationException("Không tìm thấy thiết bị Micro đang hoạt động.");
                    }
                    else
                    {
                        _warningMessage = "Không tìm thấy Micro — đang chỉ ghi âm thanh từ cuộc họp (Loa).";
                    }
                }

                }
                catch (Exception ex) when (mode == RecordingMode.Both)
                {
                    _micCaptureFailed = true;
                    AppLogger.Error("Microphone initialization failed", ex);
                    try { _micCapture?.Dispose(); } catch {}
                    _micCapture = null; _micInputBuf = null; _micResampled = null;
                    _warningMessage = "Không khởi tạo được Micro — sẽ thử ghi âm từ loa.";
                }

                if (_loopbackCapture == null && _micCapture == null)
                    throw new InvalidOperationException("Không thể khởi tạo thiết bị ghi âm (cả Loa và Micro đều không khả dụng).");

                _recordingStream = new FileStream(outputWavPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read);
                _writer = new WaveFileWriter(_recordingStream, TargetPcmFormat);
                _writer.Flush();
                _recordingStream.Flush(flushToDisk: true);
                _mixerCts = new CancellationTokenSource();
                _isRecording = true;

                try { _loopbackCapture?.StartRecording(); }
                catch (Exception ex) when (mode == RecordingMode.Both)
                {
                    _systemCaptureFailed = true;
                    AppLogger.Error("System audio capture failed", ex);
                    try { _loopbackCapture?.Dispose(); } catch {}
                    _loopbackCapture = null; _loopbackInputBuf = null; _loopbackResampled = null;
                    _warningMessage = "Không mở được loa hệ thống. Nếu Micro hoạt động, chỉ thu Micro.";
                }
                try { _micCapture?.StartRecording(); }
                catch (Exception ex) when (mode == RecordingMode.Both)
                {
                    _micCaptureFailed = true;
                    AppLogger.Error("Microphone capture failed", ex);
                    try { _micCapture?.Dispose(); } catch {}
                    _micCapture = null; _micInputBuf = null; _micResampled = null;
                    _warningMessage = "Không mở được Micro. Kiểm tra quyền hoặc thiết bị đang dùng độc quyền. Nếu loa hoạt động, chỉ thu loa.";
                }
                if ((_loopbackCapture == null || _systemCaptureFailed) && (_micCapture == null || _micCaptureFailed))
                    throw new InvalidOperationException("Không thể mở bất kỳ nguồn âm thanh nào. Kiểm tra thiết bị hoặc chế độ độc quyền.");

                var mixerToken = _mixerCts.Token;
                _mixerThread = new Thread(() => RunMixerGuarded(mixerToken))
                {
                    IsBackground = true,
                    Name = "MeetingAI-AudioMixer",
                    Priority = ThreadPriority.AboveNormal
                };
                _mixerThread.Start();
            }
            catch
            {
                CleanupInternal();
                throw;
            }
        }
    }

    public void PauseRecording()
    {
        lock (_stateLock)
        {
            if (!_isRecording) return;
            _isPaused = true;
            _loopbackInputBuf?.ClearBuffer();
            _micInputBuf?.ClearBuffer();
            _systemLevel = 0;
            _micLevel = 0;
        }
    }

    public void ResumeRecording()
    {
        lock (_stateLock)
        {
            if (!_isRecording || _mixerFaulted) return;
            _loopbackInputBuf?.ClearBuffer();
            _micInputBuf?.ClearBuffer();
            _isPaused = false;
        }
    }

    public RecordingStatusSnapshot StopRecording()
    {
        lock (_stateLock)
        {
            var snap = GetStatus();
            CleanupInternal();
            snap.IsRecording = false;
            snap.IsPaused = false;
            snap.SystemLevel = 0;
            snap.MicLevel = 0;
            return snap;
        }
    }

    public RecordingStatusSnapshot GetStatus()
    {
        return new RecordingStatusSnapshot
        {
            IsRecording = _isRecording,
            IsPaused = _isPaused,
            HasRecordingFault = _mixerFaulted,
            ElapsedSeconds = Math.Round((double)Interlocked.Read(ref _totalSamplesWritten) / TargetSampleRate, 2),
            SystemLevel = _systemLevel,
            MicLevel = _micLevel,
            SystemSourceActive = _isRecording && _loopbackCapture != null && !_systemCaptureFailed && !_mixerFaulted,
            MicSourceActive = _isRecording && _micCapture != null && !_micCaptureFailed && !_mixerFaulted,
            SystemDeviceName = _systemDeviceName,
            MicDeviceName = _micDeviceName,
            ActiveFilePath = _activeFilePath,
            Mode = _activeMode,
            DetectedMeetingApp = _detectedApp,
            WarningMessage = _warningMessage
        };
    }

    public double GetAudioDurationSeconds(string filePath)
    {
        try
        {
            if (string.Equals(Path.GetExtension(filePath), ".wav", StringComparison.OrdinalIgnoreCase))
            {
                var wavDur = WavUtils.GetDurationSeconds(filePath);
                if (wavDur > 0) return wavDur;
            }

            using var reader = new AudioFileReader(filePath);
            return reader.TotalTime.TotalSeconds;
        }
        catch
        {
            return WavUtils.GetDurationSeconds(filePath);
        }
    }

    public bool TryConvertToWhisperWav(string inputPath, string outputWavPath, out string? error, CancellationToken ct = default)
    {
        error = null;
        ct.ThrowIfCancellationRequested();
        if (string.Equals(Path.GetFullPath(inputPath), Path.GetFullPath(outputWavPath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Không ghi đè file âm thanh gốc khi chuẩn hóa.");
        string temp = outputWavPath + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(outputWavPath) ?? ".");
            using var reader = new MediaFoundationReader(inputPath);
            using var resampler = new MediaFoundationResampler(reader, TargetPcmFormat) { ResamplerQuality = 60 };
            using (var writer = new WaveFileWriter(temp, TargetPcmFormat))
            {
                byte[] buffer = new byte[65536];
                int read;
                while ((read = resampler.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    writer.Write(buffer, 0, read);
                }
            }
            ct.ThrowIfCancellationRequested();
            File.Move(temp, outputWavPath, true);
            return true;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally { if (File.Exists(temp)) try { File.Delete(temp); } catch { } }
    }

    // An exception outside the WAV-write section (resampler, buffer, device)
    // must not escape a Thread entry point and terminate the entire process.
    private void RunMixerGuarded(CancellationToken ct)
    {
        try { RunMixerLoop(ct); }
        catch (Exception ex)
        {
            AppLogger.Error("Audio mixer interrupted outside write loop", ex);
            if (!ct.IsCancellationRequested)
            {
                _warningMessage = "Thu âm đã gián đoạn. Bấm Dừng để lưu phần đã ghi.";
                _mixerFaulted = true;
                _systemLevel = 0; _micLevel = 0;
            }
        }
    }

    private void RunMixerLoop(CancellationToken ct)
    {
        const int chunkMs = 20;
        const int samplesPerChunk = TargetSampleRate * chunkMs / 1000; // 320 samples = 20ms
        const int fadeSamples = 32; // 2ms smooth edge ramp prevents clicks on silence transitions
        var sysBuf = new float[samplesPerChunk];
        var micBuf = new float[samplesPerChunk];
        var pcmBytes = new byte[samplesPerChunk * 2];

        bool sysPrimed = false;
        bool micPrimed = false;
        int sysStaleTicks = 0;
        int micStaleTicks = 0;
        bool prevHasSys = false;
        bool prevHasMic = false;
        int chunksSinceFlush = 0;

        var sw = Stopwatch.StartNew();
        long nextTickMs = chunkMs;

        while (!ct.IsCancellationRequested)
        {
            var nowMs = sw.ElapsedMilliseconds;
            var sleepMs = (int)(nextTickMs - nowMs);
            if (sleepMs > 1)
            {
                Thread.Sleep(Math.Min(sleepMs, 20));
                continue;
            }
            nextTickMs += chunkMs;

            if (sw.ElapsedMilliseconds - nextTickMs > 500)
            {
                nextTickMs = sw.ElapsedMilliseconds + chunkMs;
            }

            if ((_loopbackCapture == null || _systemCaptureFailed) && (_micCapture == null || _micCaptureFailed))
            {
                _warningMessage = "Không còn nguồn âm thanh hoạt động. Bấm Dừng để lưu phần đã ghi.";
                _mixerFaulted = true;
                _systemLevel = 0; _micLevel = 0;
                break;
            }

            if (_isPaused)
            {
                sysPrimed = false;
                micPrimed = false;
                sysStaleTicks = 0;
                micStaleTicks = 0;
                prevHasSys = false;
                prevHasMic = false;
                _systemLevel = 0;
                _micLevel = 0;
                continue;
            }

            Array.Clear(sysBuf);
            Array.Clear(micBuf);

            bool hasSys = ReadWithJitterControl(_systemCaptureFailed ? null : _loopbackInputBuf, _loopbackResampled, sysBuf, samplesPerChunk, ref sysPrimed, ref sysStaleTicks, out bool sysDrainedTail);
            bool hasMic = ReadWithJitterControl(_micCaptureFailed ? null : _micInputBuf, _micResampled, micBuf, samplesPerChunk, ref micPrimed, ref micStaleTicks, out bool micDrainedTail);

            if (hasSys && !prevHasSys) ApplyFadeIn(sysBuf, fadeSamples);
            if (hasMic && !prevHasMic) ApplyFadeIn(micBuf, fadeSamples);
            if (sysDrainedTail) ApplyFadeOut(sysBuf, fadeSamples);
            if (micDrainedTail) ApplyFadeOut(micBuf, fadeSamples);
            prevHasSys = hasSys && !sysDrainedTail;
            prevHasMic = hasMic && !micDrainedTail;

            double sysSumSq = 0;
            double micSumSq = 0;
            float sGain = _systemGain;
            float mGain = _micGain;

            for (int i = 0; i < samplesPerChunk; i++)
            {
                float s = hasSys ? sysBuf[i] * sGain : 0f;
                float m = hasMic ? micBuf[i] * mGain : 0f;

                sysSumSq += s * s;
                micSumSq += m * m;

                float mixed = s + m;
                if (mixed > 0.92f || mixed < -0.92f)
                {
                    mixed = MathF.Tanh(mixed);
                }
                mixed = Math.Clamp(mixed, -1f, 1f);

                short pcm = (short)Math.Round(mixed * 32767f);
                pcmBytes[i * 2] = (byte)(pcm & 0xFF);
                pcmBytes[i * 2 + 1] = (byte)((pcm >> 8) & 0xFF);
            }

            float rawSys = Math.Clamp((float)Math.Sqrt(sysSumSq / samplesPerChunk) * 3.5f, 0f, 1f);
            float rawMic = Math.Clamp((float)Math.Sqrt(micSumSq / samplesPerChunk) * 3.5f, 0f, 1f);
            _systemLevel = _systemLevel * 0.55f + rawSys * 0.45f;
            _micLevel = _micLevel * 0.55f + rawMic * 0.45f;

            try
            {
                // Cancellation may happen while a native resampler is reading.
                // Never begin another write after a requested Stop.
                ct.ThrowIfCancellationRequested();
                (_writer ?? throw new IOException("Không còn luồng ghi WAV.")).Write(pcmBytes, 0, pcmBytes.Length);
                Interlocked.Add(ref _totalSamplesWritten, samplesPerChunk);

                if (++chunksSinceFlush >= 250)
                {
                    _writer?.Flush();
                    _recordingStream?.Flush(flushToDisk: true);
                    chunksSinceFlush = 0;
                    if (_activeFilePath != null && GetFreeBytes(_activeFilePath) is long available)
                    {
                        if (available < 16L * 1024 * 1024)
                            throw new IOException("Ổ đĩa sắp hết dung lượng; dừng thu để giữ phần đã ghi.");
                        if (available < 64L * 1024 * 1024)
                            _warningMessage = "Ổ đĩa còn dưới 64 MB. Hãy giải phóng dung lượng hoặc dừng và lưu.";
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                AppLogger.Error("Audio mixer write failed", ex);
                _warningMessage = "Thu âm đã gián đoạn. Bấm Dừng để lưu phần đã ghi. " + ex.Message;
                _mixerFaulted = true;
                _systemLevel = 0;
                _micLevel = 0;
                // Keep the session open for an explicit Stop/finalization.
                break;
            }
        }
    }

    private static long? GetFreeBytes(string path)
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).AvailableFreeSpace; }
        catch { return null; }
    }

    private static void ApplyFadeIn(float[] buf, int count)
    {
        int n = Math.Min(count, buf.Length);
        for (int i = 0; i < n; i++)
        {
            buf[i] *= (float)i / n;
        }
    }

    private static void ApplyFadeOut(float[] buf, int count)
    {
        int n = Math.Min(count, buf.Length);
        int start = buf.Length - n;
        for (int i = 0; i < n; i++)
        {
            buf[start + i] *= 1f - ((float)i / n);
        }
    }

    private static bool ReadWithJitterControl(
        BufferedWaveProvider? inputBuf,
        ISampleProvider? resampled,
        float[] targetBuf,
        int samplesPerChunk,
        ref bool primed,
        ref int staleTailTicks,
        out bool drainedTail)
    {
        drainedTail = false;
        if (inputBuf == null || resampled == null) return false;

        var bufferedMs = inputBuf.BufferedDuration.TotalMilliseconds;
        if (bufferedMs < 20.0)
        {
            if (bufferedMs < 1.0)
            {
                primed = false;
                staleTailTicks = 0;
                return false;
            }

            // If a small <20ms tail sits un-replenished for 60ms (speaker finished talking),
            // drain it cleanly with fade-out so stale samples don't play on the next sentence.
            staleTailTicks++;
            if (primed && staleTailTicks >= 3)
            {
                resampled.Read(targetBuf, 0, samplesPerChunk);
                inputBuf.ClearBuffer();
                primed = false;
                staleTailTicks = 0;
                drainedTail = true;
                return true;
            }
            return false;
        }

        staleTailTicks = 0;

        if (!primed)
        {
            if (bufferedMs < 60.0) return false;
            primed = true;
        }

        if (bufferedMs > 320.0)
        {
            resampled.Read(targetBuf, 0, samplesPerChunk);
        }

        resampled.Read(targetBuf, 0, samplesPerChunk);
        return true;
    }

    private static ISampleProvider BuildMono16kFloatPipeline(IWaveProvider source)
    {
        ISampleProvider sample = source.ToSampleProvider();

        if (sample.WaveFormat.Channels > 1)
        {
            if (sample.WaveFormat.Channels == 2)
            {
                sample = new StereoToMonoSampleProvider(sample)
                {
                    LeftVolume = 0.5f,
                    RightVolume = 0.5f
                };
            }
            else
            {
                sample = new MultiChannelToMonoSampleProvider(sample);
            }
        }

        if (sample.WaveFormat.SampleRate != TargetSampleRate)
        {
            sample = new WdlResamplingSampleProvider(sample, TargetSampleRate);
        }

        return sample;
    }

    private static MMDevice? ResolveDevice(MMDeviceEnumerator enumerator, DataFlow flow, string? deviceId)
    {
        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            try
            {
                var found = enumerator.GetDevice(deviceId);
                if (found != null && found.State == DeviceState.Active)
                    return found;
                found?.Dispose();
            }
            catch { }
            // An explicit missing/unavailable device must not silently be replaced.
            return null;
        }

        try
        {
            return enumerator.GetDefaultAudioEndpoint(flow, flow == DataFlow.Capture ? Role.Communications : Role.Multimedia);
        }
        catch
        {
            try
            {
                return enumerator.GetDefaultAudioEndpoint(flow, Role.Multimedia);
            }
            catch
            {
                return null;
            }
        }
    }

    private void CleanupInternal()
    {
        // The mixer owns the writer until it actually exits. A timed-out
        // Join must never be followed by disposing the live stream or letting
        // a new session reuse these shared fields.
        _isPaused = true;
        _mixerCts?.Cancel();
        if (_mixerThread is { IsAlive: true } mixer && !mixer.Join(1200))
        {
            _mixerFaulted = true;
            _warningMessage = "Đang chờ bộ ghi âm đóng file. Bản ghi vẫn được giữ; hãy bấm Dừng & Lưu lại.";
            _systemLevel = 0; _micLevel = 0;
            AppLogger.Warn("Recorder stop timed out; preserving writer and pending session.");
            throw new TimeoutException(_warningMessage);
        }
        _mixerThread = null;
        _isRecording = false;
        _isPaused = false;

        try { _loopbackCapture?.StopRecording(); } catch { }
        try { _micCapture?.StopRecording(); } catch { }

        try { _loopbackCapture?.Dispose(); } catch { }
        try { _micCapture?.Dispose(); } catch { }
        _loopbackCapture = null;
        _micCapture = null;

        try { _renderDevice?.Dispose(); } catch { }
        try { _micDevice?.Dispose(); } catch { }
        _renderDevice = null;
        _micDevice = null;

        try { _writer?.Flush(); _recordingStream?.Flush(flushToDisk: true); } catch { }
        try { _writer?.Dispose(); } catch { }
        try { _recordingStream?.Dispose(); } catch { }
        _writer = null;
        _recordingStream = null;

        _loopbackInputBuf = null;
        _micInputBuf = null;
        _loopbackResampled = null;
        _micResampled = null;
        _mixerCts?.Dispose();
        _mixerCts = null;
    }

    public void Dispose()
    {
        lock (_stateLock)
        {
            try { CleanupInternal(); }
            catch (Exception ex) { AppLogger.Error("Recorder disposal deferred; pending recording retained for recovery", ex); }
        }
    }

#if MEETINGAI_CI_CAPTURE
    // Exercise the actual native recorder's Stop path with a deliberately
    // blocked mixer, no physical microphone or user data required.
    internal static void VerifyStopBarrier(string wav)
    {
        using var recorder = new WindowsAudioRecorder();
        using var release = new ManualResetEventSlim(false);
        recorder._activeFilePath = wav;
        recorder._recordingStream = new FileStream(wav, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read);
        recorder._writer = new WaveFileWriter(recorder._recordingStream, TargetPcmFormat);
        byte[] pcm = new byte[32000];
        recorder._writer.Write(pcm, 0, pcm.Length);
        recorder._writer.Flush();
        recorder._totalSamplesWritten = 16000;
        recorder._mixerCts = new CancellationTokenSource();
        recorder._isRecording = true;
        recorder._mixerThread = new Thread(() => release.Wait()) { IsBackground = true };
        recorder._mixerThread.Start();
        try
        {
            bool timedOut = false;
            try { recorder.StopRecording(); } catch (TimeoutException) { timedOut = true; }
            if (!timedOut || !recorder.IsRecording || !recorder.GetStatus().HasRecordingFault ||
                recorder._writer is null || recorder._recordingStream is null || !recorder._recordingStream.CanWrite)
                throw new InvalidOperationException("Stop timeout disposed active session");
            bool startRejected = false;
            try { recorder.StartRecording(wav + ".new", RecordingMode.MicOnly, null, null, 1, 1); }
            catch (InvalidOperationException) { startRejected = true; }
            if (!startRejected || File.Exists(wav + ".new")) throw new InvalidOperationException("Race allowed second recording");
        }
        finally { release.Set(); }
        var result = recorder.StopRecording();
        if (result.IsRecording || recorder.IsRecording || !SttService.CanUseNativePcmDirectly(wav) ||
            Math.Abs(WavUtils.GetDurationSeconds(wav) - 1) > 0.01)
            throw new InvalidOperationException("Retry did not finalize intact WAV");
    }
#endif

    private sealed class MultiChannelToMonoSampleProvider : ISampleProvider
    {
        private readonly ISampleProvider _source;
        private readonly int _channels;
        private float[] _srcBuf = Array.Empty<float>();

        public WaveFormat WaveFormat { get; }

        public MultiChannelToMonoSampleProvider(ISampleProvider source)
        {
            _source = source;
            _channels = source.WaveFormat.Channels;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 1);
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int needed = count * _channels;
            if (_srcBuf.Length < needed) _srcBuf = new float[needed];

            int read = _source.Read(_srcBuf, 0, needed);
            int frames = read / _channels;
            float inv = 1f / _channels;

            for (int f = 0; f < frames; f++)
            {
                float sum = 0f;
                int baseIdx = f * _channels;
                for (int c = 0; c < _channels; c++) sum += _srcBuf[baseIdx + c];
                buffer[offset + f] = sum * inv;
            }
            return frames;
        }
    }
}
