using System.Diagnostics;
using System.Text.Json;
using Whisper.net;

namespace MeetingAI.Core.Services;

public sealed record WhisperChunkRequest(string ModelPath, string AudioPath, string Language, string? Prompt, int Threads, bool LiveCaption = false);
public sealed record WhisperChunkSegment(double Start, double End, string Text, string Language, bool NeedsReview = false);
public interface IWhisperChunkRunner
{
    Task<List<WhisperChunkSegment>> RunAsync(WhisperChunkRequest request, CancellationToken ct);
}

// Native runtime failures (including access violations) are confined to a child
// process. The desktop/server owns audio, checkpoints and all user state.
public sealed class WhisperProcessRunner : IWhisperChunkRunner
{
    private readonly string _exe;
    public const string WorkerArgument = "--meetingai-whisper-worker";
    private const long MaxResultBytes = 16 * 1024 * 1024;
    public WhisperProcessRunner(string exe) => _exe = Path.GetFullPath(exe);
    public sealed record WorkerEnvelope(WhisperChunkRequest Request, int ParentPid, long ParentStartTicks);

    public async Task<List<WhisperChunkSegment>> RunAsync(WhisperChunkRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string dir = Path.Combine(Path.GetTempPath(), "MeetingAI_worker_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string input = Path.Combine(dir, "request.json"), output = Path.Combine(dir, "result.json");
        Process? worker = null;
        try
        {
            using var parent = Process.GetCurrentProcess();
            await File.WriteAllTextAsync(input, JsonSerializer.Serialize(new WorkerEnvelope(request, parent.Id, parent.StartTime.ToUniversalTime().Ticks)), ct);
            var start = new ProcessStartInfo(_exe) { UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add(WorkerArgument);
            start.ArgumentList.Add(input);
            worker = Process.Start(start) ?? throw new IOException("Không khởi động được tiến trình nhận diện.");
            AppLogger.Info($"Whisper worker started PID={worker.Id}.");
            await worker.WaitForExitAsync(ct);
            ct.ThrowIfCancellationRequested();
            if (worker.ExitCode != 0)
            {
                AppLogger.Warn($"Whisper worker exited code=0x{unchecked((uint)worker.ExitCode):X8}.");
                throw new InvalidOperationException($"Whisper dừng bất thường (mã 0x{unchecked((uint)worker.ExitCode):X8}). Bản ghi và tiến độ đã lưu vẫn còn. Thử model nhỏ hơn hoặc kiểm tra nhật ký.");
            }
            if (!File.Exists(output) || new FileInfo(output).Length > MaxResultBytes)
                throw new InvalidDataException("Whisper chưa trả kết quả hợp lệ. Bản ghi vẫn được giữ.");
            var results = JsonSerializer.Deserialize<List<WhisperChunkSegment>>(await File.ReadAllTextAsync(output, ct));
            if (results == null || results.Any(s => s == null || !double.IsFinite(s.Start) || !double.IsFinite(s.End) || s.End < s.Start || s.Text == null || s.Language == null))
                throw new InvalidDataException("Kết quả nhận diện không hợp lệ.");
            AppLogger.Info("Whisper worker finished.");
            return results;
        }
        finally
        {
            if (worker != null)
            {
                try { if (!worker.HasExited) { worker.Kill(entireProcessTree: true); await worker.WaitForExitAsync(); } }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { AppLogger.Warn("Whisper worker cleanup could not be confirmed."); }
                worker.Dispose();
            }
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // Called in the worker before UI startup or single-instance mutex. Does not
    // read settings, API keys, meeting history, or write to the source audio.
    public static async Task<int> RunWorkerAsync(string input)
    {
        try
        {
            string full = Path.GetFullPath(input);
            string dir = Path.GetDirectoryName(full)!;
            string prefix = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                !Path.GetFileName(dir).StartsWith("MeetingAI_worker_", StringComparison.Ordinal) ||
                Path.GetFileName(full) != "request.json" || !File.Exists(full) || new FileInfo(full).Length > 128 * 1024)
                return 2;
            var env = JsonSerializer.Deserialize<WorkerEnvelope>(await File.ReadAllTextAsync(full)) ?? throw new InvalidDataException();
            using var parent = Process.GetProcessById(env.ParentPid);
            if (parent.StartTime.ToUniversalTime().Ticks != env.ParentStartTicks || parent.HasExited) return 2;
            using var monitorCts = new CancellationTokenSource();
            var monitor = Task.Run(async () =>
            {
                try { await parent.WaitForExitAsync(monitorCts.Token); Environment.Exit(3); }
                catch (OperationCanceledException) { }
            });
            try
            {
                var req = env.Request;
                if (!File.Exists(req.ModelPath) || !File.Exists(req.AudioPath) ||
                    !SttService.CanUseNativePcmDirectly(req.AudioPath) || new FileInfo(req.AudioPath).Length > 9_600_044)
                    return 2;
                if (req.LiveCaption && new FileInfo(req.AudioPath).Length > 480_044) return 2;
                using var factory = WhisperFactory.FromPath(req.ModelPath);
                var segments = new List<WhisperChunkSegment>();
                if (req.LiveCaption)
                {
                    using var source = File.OpenRead(req.AudioPath);
                    var header = WavUtils.ReadHeader(source) ?? throw new InvalidDataException();
                    source.Position = header.DataOffset;
                    var pcm = new byte[checked((int)header.DataLength)];
                    source.ReadExactly(pcm);
                    var caption = await LiveCaptionService.RecognizeWindowAsync(factory,
                        new LiveAudioWindow(pcm, 0, pcm.Length / 2),
                        new MeetingAI.Core.Models.AppSettings { SttLanguage = req.Language, SttInitialPrompt = req.Prompt ?? "" },
                        CancellationToken.None);
                    if (!string.IsNullOrWhiteSpace(caption)) segments.Add(new(0, header.DurationSeconds, caption, ""));
                }
                else
                {
                    var builder = factory.CreateBuilder().WithThreads(Math.Clamp(req.Threads, 1, 8)).WithProbabilities();
                    if (!string.IsNullOrWhiteSpace(req.Language) && !req.Language.Equals("auto", StringComparison.OrdinalIgnoreCase))
                        builder.WithLanguage(req.Language.Trim());
                    else builder.WithLanguageDetection();
                    if (!string.IsNullOrWhiteSpace(req.Prompt)) builder.WithPrompt(req.Prompt.Trim());
                    using var processor = builder.Build();
                    await using var wav = File.OpenRead(req.AudioPath);
                    await foreach (var seg in processor.ProcessAsync(wav, CancellationToken.None))
                        segments.Add(new(seg.Start.TotalSeconds, seg.End.TotalSeconds, seg.Text ?? "", seg.Language ?? "",
                            LiveCaptionService.IsSuspectSegment(seg.Text, seg.Probability, seg.NoSpeechProbability)));
                }
                string result = Path.Combine(dir, "result.json");
                string stage = result + ".part";
                await File.WriteAllTextAsync(stage, JsonSerializer.Serialize(segments));
                File.Move(stage, result, overwrite: false);
                return 0;
            }
            finally { monitorCts.Cancel(); await monitor; }
        }
        catch (Exception ex) { AppLogger.Warn("Whisper worker failed: " + ex.GetType().Name); return 4; }
    }
}
