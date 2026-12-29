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
            using var factory = WhisperFactory.FromPath(model);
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
                            var prior = Snapshot;
                            Publish(ct, prior with { State = "processing", Message = "Đang nhận diện đoạn ngắn…" });
                            string text = await RecognizeWindowAsync(factory, window, settings, ct);
                            Publish(ct, new("ready", text, "Phụ đề tạm · Có thể thiếu đoạn khi máy bận", window.StartSample / (double)SampleRate));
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

    public static bool HasSignal(byte[] pcm)
    {
        for (int i = 0; i + 1 < pcm.Length; i += 2)
            if (Math.Abs((int)(short)(pcm[i] | pcm[i + 1] << 8)) >= 160) return true;
        return false;
    }

    public static async Task<string> RecognizeWindowAsync(WhisperFactory factory, LiveAudioWindow window, AppSettings settings, CancellationToken ct)
    {
        using var wave = new MemoryStream(window.Pcm.Length + 44);
        using (var bw = new BinaryWriter(wave, Encoding.ASCII, leaveOpen: true))
        {
            bw.Write(Encoding.ASCII.GetBytes("RIFF")); bw.Write(36 + window.Pcm.Length);
            bw.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); bw.Write(16); bw.Write((short)1); bw.Write((short)1);
            bw.Write(SampleRate); bw.Write(SampleRate * 2); bw.Write((short)2); bw.Write((short)16);
            bw.Write(Encoding.ASCII.GetBytes("data")); bw.Write(window.Pcm.Length); bw.Write(window.Pcm);
        }
        wave.Position = 0;
        var builder = factory.CreateBuilder().WithThreads(Math.Clamp(Environment.ProcessorCount - 1, 1, 2));
        if (string.IsNullOrWhiteSpace(settings.SttLanguage) || settings.SttLanguage.Equals("auto", StringComparison.OrdinalIgnoreCase))
            builder.WithLanguageDetection();
        else builder.WithLanguage(settings.SttLanguage.Trim());
        if (!string.IsNullOrWhiteSpace(settings.SttInitialPrompt)) builder.WithPrompt(settings.SttInitialPrompt.Trim());
        using var processor = builder.Build();
        var text = new List<string>();
        await foreach (var segment in processor.ProcessAsync(wave, ct))
        {
            var value = segment.Text?.Trim();
            if (!string.IsNullOrWhiteSpace(value) && !value.Equals("[BLANK_AUDIO]", StringComparison.OrdinalIgnoreCase) &&
                !value.Equals("(BLANK_AUDIO)", StringComparison.OrdinalIgnoreCase))
                text.Add(value);
        }
        return string.Join(" ", text);
    }

    public void Dispose() { _ = Stop(); }
}
