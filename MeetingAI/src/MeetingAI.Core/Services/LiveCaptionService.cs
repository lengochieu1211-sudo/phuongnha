using System.Text;
using MeetingAI.Core.Interfaces;
using MeetingAI.Core.Models;
using Whisper.net;

namespace MeetingAI.Core.Services;

public sealed record LiveCaptionSnapshot(string State, string Text = "", string Message = "", double StartSeconds = 0);
public sealed record LiveAudioWindow(byte[] Pcm, long StartSample, long EndSample);

// Reads only already flushed native WAV samples, outside the audio mixer. At most one
// worker and one short window, never queued or written to the final transcript.
public sealed class LiveCaptionService : IDisposable
{
    private const int SampleRate = 16000;
    private readonly object _gate = new();
    private CancellationTokenSource? _cancel;
    private Task _worker = Task.CompletedTask;
    private LiveCaptionSnapshot _snapshot = new("off");
    private readonly IWhisperChunkRunner? _localRunner;
    public LiveCaptionService(IWhisperChunkRunner? localRunner = null) => _localRunner = localRunner;

    public LiveCaptionSnapshot Snapshot { get { lock (_gate) return _snapshot; } }

    public bool Start(string model, AppSettings settings, Func<RecordingStatusSnapshot> readStatus)
    {
        lock (_gate)
        {
            if (!_worker.IsCompleted) return false;
            _cancel?.Dispose();
            var cts = new CancellationTokenSource();
            _cancel = cts;
            _snapshot = new("loading", Message: "Đang nạp Whisper Offline…");
            _worker = Task.Run(() => RunAsync(model, settings, readStatus, cts.Token));
            return true;
        }
    }

    public void ReportUnavailable(string message)
    {
        lock (_gate) if (_worker.IsCompleted) _snapshot = new("error", Message: message);
    }

    public Task Stop()
    {
        lock (_gate)
        {
            if (_cancel != null) _ = _cancel.CancelAsync();
            _snapshot = new("off");
            return _worker;
        }
    }

    private void Publish(CancellationToken ct, LiveCaptionSnapshot next)
    {
        lock (_gate) { if (!ct.IsCancellationRequested) _snapshot = next; }
    }

    private async Task RunAsync(string model, AppSettings settings, Func<RecordingStatusSnapshot> readStatus, CancellationToken ct)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(model) || !File.Exists(model))
                throw new InvalidOperationException("Chưa tải model Whisper Offline. Vào Cài đặt để tải model.");
            if (new FileInfo(model).Length > 600L * 1024 * 1024)
                throw new InvalidOperationException("Phụ đề trực tiếp cần model nhẹ (Tiny, Base hoặc Small); giữ model lớn cho nhận diện sau khi họp.");
            if (Path.GetFileName(model).Contains(".en", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(settings.SttLanguage, "en", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Model chỉ hỗ trợ tiếng Anh. Hãy chọn model đa ngôn ngữ.");
            await LocalWhisperManager.VerifyOfficialModelAsync(model, ct: ct);
            ct.ThrowIfCancellationRequested();
            using var factory = _localRunner == null ? WhisperFactory.FromPath(model) : null;
            long cursor = 0;
            Publish(ct, new("waiting", Message: "Đang chờ đoạn âm thanh đầu tiên…"));
            while (!ct.IsCancellationRequested)
            {
                var status = readStatus();
                if (!status.IsRecording || status.HasRecordingFault) break;
                if (!status.IsPaused && status.ActiveFilePath != null)
                {
                    // Never block or consume recorder buffers. If inference falls behind,
                    // take the newest bounded window; final recognition still uses every sample.
                    var window = ReadWindow(status.ActiveFilePath, cursor, status.ElapsedSeconds);
                    if (window != null)
                    {
                        cursor = window.EndSample;
                        if (HasSignal(window.Pcm))
                        {
                            Publish(ct, new("processing", Message: "Đang nhận diện đoạn ngắn…"));
                            string text = _localRunner != null
                                ? await RecognizeIsolatedAsync(_localRunner, model, window, settings, ct)
                                : await RecognizeWindowAsync(factory!, window, settings, ct);
                            Publish(ct, new("ready", text,
                                string.IsNullOrWhiteSpace(text) ? "Chưa nhận diện được lời nói rõ." :
                                "Phụ đề tạm · Đoạn chưa chắc chắn cần nghe lại", window.StartSample / (double)SampleRate));
                        }
                        else
                        {
                            Publish(ct, new("waiting", Message: "Đang chờ tiếng nói rõ…"));
                        }
                    }
                }
                await Task.Delay(750, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            AppLogger.Error("Live captions stopped", ex);
            Publish(ct, new("error", Message: "Phụ đề tạm dừng: " + ex.Message + " Ghi âm chính không bị dừng."));
            return;
        }
        Publish(ct, new("off"));
    }

    public static LiveAudioWindow? ReadWindow(string path, long cursor, double elapsedSeconds, int seconds = 10)
    {
        if (!double.IsFinite(elapsedSeconds) || elapsedSeconds < 0 || cursor < 0 || seconds is < 1 or > 15) return null;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var header = WavUtils.ReadHeader(fs);
            if (header == null || header.AudioFormat != 1 || header.SampleRate != SampleRate || header.Channels != 1 || header.BitsPerSample != 16) return null;
            long samples = Math.Min(header.DataLength / 2, (long)Math.Floor(elapsedSeconds * SampleRate));
            int length = checked(seconds * SampleRate);
            if (samples - cursor < length) return null;
            long start = Math.Max(cursor, samples - length);
            // Round down to sample offset (complete PCM samples only).
            fs.Position = header.DataOffset + start * 2;
            var pcm = new byte[length * 2];
            fs.ReadExactly(pcm);
            return new LiveAudioWindow(pcm, start, start + length);
        }
        catch (IOException) { return null; } // header may be in the middle of a flush; retry
    }

    // Energy gate, not a speech classifier: require sustained signal across
    // multiple 20 ms frames. One click or constant DC cannot start inference.
    public static bool HasSignal(byte[] pcm)
    {
        const int frameSamples = 320;
        int active = 0;
        for (int i = 0; i + frameSamples * 2 <= pcm.Length; i += frameSamples * 2)
        {
            double sum = 0, sq = 0, peak = 0;
            for (int j = i; j < i + frameSamples * 2; j += 2)
            {
                double x = (short)(pcm[j] | pcm[j + 1] << 8) / 32768.0;
                sum += x; sq += x * x; peak = Math.Max(peak, Math.Abs(x));
            }
            double mean = sum / frameSamples;
            double rms = Math.Sqrt(Math.Max(0, sq / frameSamples - mean * mean));
            if (peak >= 0.006 && rms >= 0.0025 && ++active >= 10) return true;
        }
        return false;
    }

    public static byte[] PrepareCaptionPcm(byte[] pcm)
    {
        // Apply only to an independent bounded inference buffer, never the recorder.
        if (!HasSignal(pcm)) return pcm;
        double peak = 0, sum = 0;
        int count = pcm.Length / 2;
        for (int i = 0; i < count * 2; i += 2)
        {
            double x = (short)(pcm[i] | pcm[i + 1] << 8) / 32768.0;
            peak = Math.Max(peak, Math.Abs(x)); sum += x * x;
        }
        double rms = Math.Sqrt(sum / count);
        double gain = peak >= 0.004 && peak < 0.25 && rms > 0 && rms < 0.035 && peak / rms >= 3
            ? Math.Max(1, Math.Min(8, Math.Min(0.70 / peak, 0.045 / rms))) : 1;
        if (gain <= 1.05) return pcm;
        byte[] result = (byte[])pcm.Clone();
        for (int i = 0; i < count * 2; i += 2)
        {
            short sample = (short)(pcm[i] | pcm[i + 1] << 8);
            short value = (short)Math.Clamp(Math.Round(sample * gain), short.MinValue, short.MaxValue);
            result[i] = (byte)value; result[i + 1] = (byte)(value >> 8);
        }
        return result;
    }

    // Whisper probabilities are model heuristics, not verified correctness.
    // Common promotional hallucinations are explicitly flagged in the live
    // preview even when the model is overconfident; final audio is untouched.
    public static string ReviewCaptionSegment(string? value, float probability, float noSpeech)
    {
        value = value?.Trim();
        if (string.IsNullOrWhiteSpace(value) || value.Equals("[BLANK_AUDIO]", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("(BLANK_AUDIO)", StringComparison.OrdinalIgnoreCase)) return "";
        return IsSuspectSegment(value, probability, noSpeech) ? "[Đoạn phụ đề chưa chắc chắn]" : value;
    }

    public static bool IsSuspectSegment(string? value, float probability, float noSpeech)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (!float.IsFinite(probability) || probability < 0.30f ||
            (float.IsFinite(noSpeech) && noSpeech >= 0.60f && probability < 0.65f)) return true;
        string normalized = value.Normalize(NormalizationForm.FormC).ToLowerInvariant();
        if ((normalized.Contains("subscribe") || normalized.Contains("đăng ký")) &&
            normalized.Contains("kênh") && (normalized.Contains("không bỏ lỡ") || normalized.Contains("video hấp dẫn")))
            return true;
        return false;
    }

    private static async Task<string> RecognizeIsolatedAsync(IWhisperChunkRunner runner, string model, LiveAudioWindow window, AppSettings settings, CancellationToken ct)
    {
        string temp = Path.Combine(Path.GetTempPath(), "MeetingAI_caption_" + Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            using (var wave = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                WriteWindowWav(wave, window.Pcm);
            var result = await runner.RunAsync(new(model, temp, settings.SttLanguage, settings.SttInitialPrompt, 2, LiveCaption: true), ct);
            return string.Join(" ", result.Select(x => x.Text));
        }
        finally { try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    private static void WriteWindowWav(Stream wave, byte[] pcm)
    {
        using var bw = new BinaryWriter(wave, Encoding.ASCII, leaveOpen: true);
        bw.Write(Encoding.ASCII.GetBytes("RIFF")); bw.Write(36 + pcm.Length);
        bw.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); bw.Write(16); bw.Write((short)1); bw.Write((short)1);
        bw.Write(SampleRate); bw.Write(SampleRate * 2); bw.Write((short)2); bw.Write((short)16);
        bw.Write(Encoding.ASCII.GetBytes("data")); bw.Write(pcm.Length); bw.Write(pcm);
    }

    public static async Task<string> RecognizeWindowAsync(WhisperFactory factory, LiveAudioWindow window, AppSettings settings, CancellationToken ct)
    {
        if (!HasSignal(window.Pcm)) return "";
        byte[] pcm = PrepareCaptionPcm(window.Pcm);
        using var wave = new MemoryStream(pcm.Length + 44);
        WriteWindowWav(wave, pcm);
        wave.Position = 0;
        var builder = factory.CreateBuilder().WithThreads(Math.Clamp(Environment.ProcessorCount - 1, 1, 2))
            .WithNoContext().WithProbabilities().WithNoSpeechThreshold(0.5f);
        if (string.IsNullOrWhiteSpace(settings.SttLanguage) || settings.SttLanguage.Equals("auto", StringComparison.OrdinalIgnoreCase))
            builder.WithLanguageDetection();
        else builder.WithLanguage(settings.SttLanguage.Trim());
        if (!string.IsNullOrWhiteSpace(settings.SttInitialPrompt)) builder.WithPrompt(settings.SttInitialPrompt.Trim());
        using var processor = builder.Build();
        var text = new List<string>();
        await foreach (var segment in processor.ProcessAsync(wave, ct))
        {
            var value = ReviewCaptionSegment(segment.Text, segment.Probability, segment.NoSpeechProbability);
            if (!string.IsNullOrWhiteSpace(value) && (value != "[Đoạn phụ đề chưa chắc chắn]" || text.LastOrDefault() != value))
                text.Add(value);
        }
        return string.Join(" ", text);
    }

    public void Dispose() { _ = Stop(); }
}
