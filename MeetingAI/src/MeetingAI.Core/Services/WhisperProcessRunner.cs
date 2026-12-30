using System.Diagnostics;
using System.Text.Json;
using Whisper.net;

namespace MeetingAI.Core.Services;

public sealed record WhisperChunkRequest(string ModelPath, string AudioPath, string Language, string? Prompt, int Threads, bool LiveCaption = false);
public sealed record WhisperChunkSegment(double Start, double End, string Text, string Language, bool NeedsReview = false);
public sealed record WhisperWorkerProgress(int? Percent, TimeSpan Elapsed);
public interface IWhisperChunkRunner
{
    Task<List<WhisperChunkSegment>> RunAsync(WhisperChunkRequest request, CancellationToken ct);
}

// Native runtime failures (including access violations) are confined to a child
// process. The desktop/server owns audio, checkpoints and all user state.
public sealed class WhisperProcessRunner : IWhisperChunkRunner
{
    private readonly string _exe;
    private readonly TimeSpan? _testDeadline;
    private readonly SemaphoreSlim _workerGate = new(1, 1);
    private Process? _unconfirmedWorker;
    private string? _unconfirmedDir;
    public const string WorkerArgument = "--meetingai-whisper-worker";
    private const long MaxResultBytes = 16 * 1024 * 1024;
    public WhisperProcessRunner(string exe, TimeSpan? testDeadline = null)
    {
        _exe = Path.GetFullPath(exe);
        _testDeadline = testDeadline;
    }
    public sealed record WorkerEnvelope(WhisperChunkRequest Request, int ParentPid, long ParentStartTicks);

    public Task<List<WhisperChunkSegment>> RunAsync(WhisperChunkRequest request, CancellationToken ct) => RunAsync(request, ct, null);

    public async Task<List<WhisperChunkSegment>> RunAsync(WhisperChunkRequest request, CancellationToken ct, Action<WhisperWorkerProgress>? onProgress)
    {
        await _workerGate.WaitAsync(ct);
        try
        {
            if (_unconfirmedWorker != null)
            {
                if (!_unconfirmedWorker.HasExited)
                    throw new InvalidOperationException("Tiến trình Whisper trước chưa dừng. Không mở thêm model để tránh quá tải; hãy chờ hoặc khởi động lại MeetingAI.");
                _unconfirmedWorker.Dispose();
                _unconfirmedWorker = null;
                DeleteWorkerDirectory(_unconfirmedDir);
                _unconfirmedDir = null;
            }
            return await RunCoreAsync(request, ct, onProgress);
        }
        finally { _workerGate.Release(); }
    }

    private async Task<List<WhisperChunkSegment>> RunCoreAsync(WhisperChunkRequest request, CancellationToken ct, Action<WhisperWorkerProgress>? onProgress)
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
            // A hung child is not a successful recognition. Keep short
            // caption waits bounded and allow slow CPUs ample time per 5 min chunk.
            var deadline = _testDeadline ?? (request.LiveCaption ? TimeSpan.FromSeconds(90) : TimeSpan.FromMinutes(45));
            var elapsed = Stopwatch.StartNew();
            string progressFile = Path.Combine(dir, "progress.txt");
            int? percent = null;
            void ReportProgress()
            {
                // Only actual native callback percentages; elapsed time is not
                // converted into artificial recognition progress.
                try
                {
                    if (File.Exists(progressFile) && new FileInfo(progressFile).Length <= 16 &&
                        int.TryParse(File.ReadAllText(progressFile), out var reported) && reported is >= 0 and <= 100)
                        percent = Math.Max(percent ?? 0, reported);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                onProgress?.Invoke(new(percent, elapsed.Elapsed));
            }
            try
            {
                var exited = worker.WaitForExitAsync(ct);
                if (onProgress == null) await exited.WaitAsync(deadline, ct);
                else
                {
                    while (!exited.IsCompleted)
                    {
                        ct.ThrowIfCancellationRequested();
                        var remaining = deadline - elapsed.Elapsed;
                        if (remaining <= TimeSpan.Zero) throw new TimeoutException();
                        ReportProgress();
                        await Task.WhenAny(exited, Task.Delay(remaining < TimeSpan.FromSeconds(1) ? remaining : TimeSpan.FromSeconds(1), ct));
                    }
                    await exited;
                    ReportProgress();
                }
            }
            catch (TimeoutException)
            {
                AppLogger.Warn("Whisper worker exceeded processing deadline.");
                throw new TimeoutException("Whisper xử lý quá lâu. Bản ghi và tiến độ đã lưu vẫn còn. Hãy thử model nhẹ hơn hoặc nhận diện lại.");
            }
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
                bool exited = false;
                try
                {
                    if (!worker.HasExited)
                    {
                        worker.Kill(entireProcessTree: true);
                        await worker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
                    }
                    exited = worker.HasExited;
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or TimeoutException)
                {
                    try { exited = worker.HasExited; } catch { }
                    AppLogger.Warn("Whisper worker cleanup could not be confirmed: " + ex.GetType().Name);
                }
                if (!exited)
                {
                    // Keep the handle and request files; don't launch a second model
                    // until actual process exit is verified.
                    _unconfirmedWorker = worker;
                    _unconfirmedDir = dir;
                }
                else worker.Dispose();
            }
            if (_unconfirmedWorker == null) DeleteWorkerDirectory(dir);
        }
    }

    private static void DeleteWorkerDirectory(string? dir)
    {
        if (dir == null) return;
        try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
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
                    int lastProgress = -1;
                    var progressClock = Stopwatch.StartNew();
                    string progressFile = Path.Combine(dir, "progress.txt");
                    var builder = factory.CreateBuilder().WithThreads(Math.Clamp(req.Threads, 1, 8)).WithProbabilities()
                        .WithProgressHandler(value =>
                        {
                            if (value < 0 || value > 100 || value <= lastProgress ||
                                (lastProgress >= 0 && value < 100 && progressClock.ElapsedMilliseconds < 750)) return;
                            // Atomic, tiny, numeric-only status. Never store speech
                            // text, paths, API keys or a simulated percentage here.
                            try
                            {
                                File.WriteAllText(progressFile + ".part", value.ToString(System.Globalization.CultureInfo.InvariantCulture));
                                File.Move(progressFile + ".part", progressFile, overwrite: true);
                                lastProgress = value;
                                progressClock.Restart();
                            }
                            catch (IOException) { }
                            catch (UnauthorizedAccessException) { }
                        });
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
        catch (Exception ex) { AppLogger.Warn("Whisper worker failed: " + ex.GetType().Name + (ex is FileNotFoundException missing && !string.IsNullOrWhiteSpace(missing.FileName) ? " (" + Path.GetFileName(missing.FileName) + ")" : "")); return 4; }
    }
}
