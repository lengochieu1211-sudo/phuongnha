using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using SysPulseMonitor.Models;

namespace SysPulseMonitor.Services;

public sealed class CpuStressProgress
{
    public int ElapsedSeconds { get; init; }
    public int TargetSeconds { get; init; }
    public double OpsPerSecond { get; init; }
    public int EstimatedScore { get; init; }
    public float? CurrentTempC { get; init; }
    public float? PeakTempC { get; init; }
    public float? PeakClockMhz { get; init; }
    public float? MinClockMhz { get; init; }
    public float? PeakPowerW { get; init; }
    public bool ThermalThrottlingDetected { get; init; }
    public bool OverheatStopped { get; init; }
    public bool SensorUnavailable { get; init; }
    public bool Cancelled { get; init; }
    public bool Completed { get; init; }
}

public sealed record SmartDeepDriveInfo(
    string DriveName,
    ulong? PowerOnHours,
    int? TemperatureC,
    int? WearPercent,
    ulong? ReadErrorsTotal,
    ulong? WriteErrorsTotal,
    ulong? ReadErrorsUncorrected);

public sealed class RamTestResult
{
    public int TestedMb { get; init; }
    public long VerifiedBytes { get; init; }
    public double WriteGbPerSec { get; init; }
    public double ReadGbPerSec { get; init; }
    public double CopyGbPerSec { get; init; }
    public int ErrorCount { get; init; }
    public bool Passed => ErrorCount == 0;
}

public sealed class DiskBenchResult
{
    public string DrivePath { get; init; } = "";
    public int TestSizeMb { get; init; }
    public double SeqWriteMbPerSec { get; init; }
    public double SeqReadMbPerSec { get; init; }
    public double Rand4KWriteMbPerSec { get; init; }
    public double Rand4KReadMbPerSec { get; init; }
    public double Rand4KReadIops => Rand4KReadMbPerSec * 1024.0 / 4.0;
    public double Rand4KWriteIops => Rand4KWriteMbPerSec * 1024.0 / 4.0;
    public float? StartTempC { get; init; }
    public float? PeakTempC { get; init; }
}

public sealed class NetworkPingTargetResult
{
    public string Name { get; init; } = "";
    public string Host { get; init; } = "";
    public int Sent { get; init; }
    public int Received { get; init; }
    public double LossPercent => Sent > 0 ? ((Sent - Received) * 100.0 / Sent) : 100.0;
    public double? MinMs { get; init; }
    public double? AvgMs { get; init; }
    public double? MaxMs { get; init; }
    public double? JitterMs { get; init; }
}

public sealed class SystemErrorEntry
{
    public string Category { get; init; } = "";
    public string Source { get; init; } = "";
    public string EventId { get; init; } = "";
    public string TimeText { get; init; } = "";
    public string Summary { get; init; } = "";
}

public sealed class HealthCheckItem
{
    public string Component { get; init; } = "";
    public string Status { get; init; } = ""; // OK / Warn / Critical
    public string Detail { get; init; } = "";
}

public sealed class SystemHealthReport
{
    public int Score { get; init; }
    public bool IsComplete => Items.All(i=>i.Status!="Unknown");
    public bool HasCritical => Items.Any(i => i.Status == "Critical");
    public string DisplayScore => IsComplete ? $"{Score}/100 ({Grade})" : "—";
    public string Grade { get; init; } = "A";
    public string Summary { get; init; } = "";
    public List<HealthCheckItem> Items { get; init; } = new();
}

public static class DiagnosticsService
{
    public static string LocalizeProgress(string message,bool vi)
    {
        if(!vi)return message;
        return message.Replace("Testing ","Kiểm tra ")
            .Replace(" — Write pattern "," — Ghi mẫu ")
            .Replace(" — Verify pattern "," — Xác minh mẫu ")
            .Replace(" & Read speed"," và tốc độ đọc")
            .Replace(" — Pattern "," — Mẫu ")
            .Replace(" + Rolling XOR integrity"," và kiểm tra tính toàn vẹn XOR")
            .Replace(" — Memory Copy bandwidth"," — Đo băng thông sao chép RAM")
            .Replace("Sequential Write","Ghi tuần tự")
            .Replace("Sequential Read","Đọc tuần tự")
            .Replace("Random 4K Read","Đọc ngẫu nhiên 4K")
            .Replace("Random 4K Write","Ghi ngẫu nhiên 4K")
            .Replace(" ops)"," thao tác)")
            .Replace(" on "," trên ")
            .Replace("Ping ","Đo độ trễ ");
    }
    public static string NetworkTargetLabel(string name,bool vi)=>name switch
    {
        "Router / Gateway"=>vi?"Bộ định tuyến / Cổng mạng":"Router / Gateway",
        "Google Web"=>vi?"Trang Google":"Google Web",
        _=>name
    };
    public static (string Category,string Summary) EventLabel(SystemErrorEntry e,bool vi)
    {
        string source=e.Source;
        if(source=="Microsoft-Windows-Kernel-Power")
            return (vi?"Tắt nguồn bất thường":"Unexpected shutdown",vi?"Windows ghi nhận lần tắt không đúng quy trình; chưa xác định nguyên nhân.":"Windows recorded an improper shutdown; cause not determined.");
        if(source is "BugCheck" or "Microsoft-Windows-WER-SystemErrorReporting")
            return (vi?"Màn hình xanh (BSOD)":"Blue screen (BSOD)",vi?"Windows ghi nhận sự kiện BugCheck; cần đối chiếu mã lỗi.":"Windows recorded a BugCheck event; review the stop code.");
        if(source=="Microsoft-Windows-WHEA-Logger")
            return (vi?"Sự kiện phần cứng WHEA":"WHEA hardware event",vi?"Windows ghi nhận sự kiện WHEA; chưa xác định linh kiện lỗi.":"Windows recorded a WHEA event; the faulty component is not established.");
        return (vi?"Sự kiện ổ đĩa / NTFS":"Disk / NTFS event",vi?$"Windows ghi nhận sự kiện {source} (ID {e.EventId}).":$"Windows recorded a {source} event (ID {e.EventId}).");
    }
    /// <summary>
    /// Runs a multi-threaded CPU stress test with automatic thermal safety cutoff and thermal throttling detection.
    /// </summary>
    public static async Task<CpuStressProgress> RunCpuStressAsync(
        int threadCount,
        int durationSec,
        Func<(float? TempC, float? ClockMhz, float? PowerW)> getCpuTelemetry,
        float overheatCutoffC,
        IProgress<CpuStressProgress>? progress,
        CancellationToken ct)
    {
        threadCount = Math.Clamp(threadCount, 1, Math.Max(1, Environment.ProcessorCount));
        durationSec = Math.Clamp(durationSec, 5, 600);
        overheatCutoffC = Math.Clamp(overheatCutoffC, 75f, 95f);
        static bool ValidTemperature(float? t) => t is > 0 and <= 150 && float.IsFinite(t.Value);
        var initial = getCpuTelemetry();
        if(ct.IsCancellationRequested || !ValidTemperature(initial.TempC) || initial.TempC>=overheatCutoffC)
        {
            var blocked=new CpuStressProgress {TargetSeconds=durationSec,CurrentTempC=initial.TempC,PeakTempC=initial.TempC,
                SensorUnavailable=!ValidTemperature(initial.TempC),OverheatStopped=initial.TempC>=overheatCutoffC,Cancelled=ct.IsCancellationRequested,Completed=false};
            progress?.Report(blocked); return blocked;
        }

        long totalOps = 0;
        using var localCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = localCts.Token;

        var workers = new Task[threadCount];
        for (int i = 0; i < threadCount; i++)
        {
            int seed = i + 1;
            workers[i] = Task.Factory.StartNew(() =>
            {
                double acc = seed * 1.000123;
                long x = 0x123456789ABCDEFL ^ seed;
                while (!token.IsCancellationRequested)
                {
                    for (int k = 0; k < 4096; k++)
                    {
                        acc = Math.Sqrt(acc * acc + 1.000001) * 0.9999995 + Math.Sin(k & 255);
                        x ^= x << 13;
                        x ^= x >> 7;
                        x ^= x << 17;
                    }
                    Interlocked.Add(ref totalOps, 4096);
                }
                if (acc == -999999 && x == 0) Interlocked.Increment(ref totalOps);
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        var sw = Stopwatch.StartNew();
        float? peakTemp = initial.TempC;
        float? peakClock = initial.ClockMhz;
        float? minClock = initial.ClockMhz;
        float? peakPower = initial.PowerW;
        bool throttling = false;
        bool overheat = false;
        bool sensorUnavailable=false;
        float? lastTemp=initial.TempC;

        try
        {
            while (sw.Elapsed.TotalSeconds < durationSec && !token.IsCancellationRequested)
            {
                await Task.Delay(500, token).ConfigureAwait(false);
                var (curTemp, curClock, curPower) = getCpuTelemetry();
                lastTemp=curTemp;
                if(!ValidTemperature(curTemp)){sensorUnavailable=true;localCts.Cancel();break;}
                if (curTemp.HasValue)
                    peakTemp = peakTemp.HasValue ? Math.Max(peakTemp.Value, curTemp.Value) : curTemp.Value;
                if (curClock.HasValue && curClock.Value > 200f)
                {
                    peakClock = peakClock.HasValue ? Math.Max(peakClock.Value, curClock.Value) : curClock.Value;
                    minClock = minClock.HasValue ? Math.Min(minClock.Value, curClock.Value) : curClock.Value;
                    if (curTemp is >= 85f && peakClock.Value > 0 && curClock.Value < peakClock.Value * 0.85f)
                        throttling = true;
                }
                if (curPower.HasValue && curPower.Value > 0f)
                    peakPower = peakPower.HasValue ? Math.Max(peakPower.Value, curPower.Value) : curPower.Value;

                double elapsed = Math.Max(0.25, sw.Elapsed.TotalSeconds);
                double opsPerSec = Interlocked.Read(ref totalOps) / elapsed;
                int score = (int)Math.Round(opsPerSec / 10000.0);

                if (curTemp.HasValue && curTemp.Value >= overheatCutoffC)
                {
                    overheat = true;
                    throttling = true;
                    localCts.Cancel();
                    break;
                }

                progress?.Report(new CpuStressProgress
                {
                    ElapsedSeconds = (int)Math.Floor(elapsed),
                    TargetSeconds = durationSec,
                    OpsPerSecond = opsPerSec,
                    EstimatedScore = score,
                    CurrentTempC = curTemp,
                    PeakTempC = peakTemp,
                    PeakClockMhz = peakClock,
                    MinClockMhz = minClock,
                    PeakPowerW = peakPower,
                    ThermalThrottlingDetected = throttling,
                    OverheatStopped = false,
                    Completed = false
                });
            }
        }
        catch (OperationCanceledException)
        {
            // Cancelled by user or thermal cutoff
        }
        finally
        {
            localCts.Cancel();
            try { await Task.WhenAll(workers).ConfigureAwait(false); } catch { }
        }

        double totalSec = Math.Max(0.25, sw.Elapsed.TotalSeconds);
        double finalOps = Interlocked.Read(ref totalOps) / totalSec;
        var endTemp = lastTemp;
        var finalResult = new CpuStressProgress
        {
            ElapsedSeconds = (int)Math.Round(totalSec),
            TargetSeconds = durationSec,
            OpsPerSecond = finalOps,
            EstimatedScore = (int)Math.Round(finalOps / 10000.0),
            CurrentTempC = endTemp,
            PeakTempC = peakTemp,
            PeakClockMhz = peakClock,
            MinClockMhz = minClock,
            PeakPowerW = peakPower,
            ThermalThrottlingDetected = throttling,
            OverheatStopped = overheat,
            SensorUnavailable = sensorUnavailable,
            Cancelled = ct.IsCancellationRequested,
            Completed = !overheat && !sensorUnavailable && !ct.IsCancellationRequested && sw.Elapsed.TotalSeconds>=durationSec
        };
        progress?.Report(finalResult);
        return finalResult;
    }

    /// <summary>
    /// Generates an official Windows HTML Battery Report using `powercfg /batteryreport`.
    /// </summary>
    public static async Task<(bool Ok, string Message)> GenerateWindowsBatteryReportAsync(string outputHtmlPath, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows())
            return (false, "Only supported on Windows 10/11.");

        try
        {
            if(File.Exists(outputHtmlPath))return(false,"Battery report destination already exists; use a new file.");
            var psi = new ProcessStartInfo("powercfg.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("/batteryreport");
            psi.ArgumentList.Add("/output");
            psi.ArgumentList.Add(outputHtmlPath);

            using var proc = Process.Start(psi);
            if (proc == null) return (false, "Failed to start powercfg.exe.");
            using var reg = ct.Register(() => { try { if (!proc.HasExited) proc.Kill(true); } catch { } });

            var outTask = proc.StandardOutput.ReadToEndAsync(ct);
            var errTask = proc.StandardError.ReadToEndAsync(ct);
            await Task.WhenAll(outTask, errTask).ConfigureAwait(false);
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);

            string stdout = outTask.Result;
            string stderr = errTask.Result;
            bool ok = proc.ExitCode == 0 && File.Exists(outputHtmlPath) && new FileInfo(outputHtmlPath).Length>0;
            return (ok, ok ? outputHtmlPath : (string.IsNullOrWhiteSpace(stderr) ? stdout.Trim() : stderr.Trim()));
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    /// <summary>
    /// Runs an in-process RAM pattern verification (0xAA / 0x55 / rolling XOR) and bandwidth test.
    /// </summary>
    public static Task<RamTestResult> RunRamTestAsync(int sizeMb, IProgress<string>? progress, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            sizeMb = Math.Clamp(sizeMb, 16, 512);
            int bytes = sizeMb * 1024 * 1024;
            byte[] bufA;
            byte[] bufB;
            try
            {
                bufA = new byte[bytes];
                bufB = new byte[bytes];
            }
            catch (OutOfMemoryException)
            {
                throw new InvalidOperationException($"Not enough free RAM to allocate {sizeMb * 2} MB test buffers. Try a smaller block size.");
            }
            int errors = 0;

            progress?.Report($"Testing {sizeMb} MB RAM — Write pattern 0xAA...");
            var swWrite = Stopwatch.StartNew();
            Array.Fill(bufA, (byte)0xAA);
            swWrite.Stop();
            ct.ThrowIfCancellationRequested();

            progress?.Report($"Testing {sizeMb} MB RAM — Verify pattern 0xAA & Read speed...");
            var swRead = Stopwatch.StartNew();
            long checksum = 0;
            for (int i = 0; i < bytes; i++)
            {
                if((i&0xFFFFF)==0)ct.ThrowIfCancellationRequested();
                byte v = bufA[i];
                checksum += v;
                if (v != 0xAA) errors++;
            }
            swRead.Stop();
            ct.ThrowIfCancellationRequested();

            progress?.Report($"Testing {sizeMb} MB RAM — Pattern 0x55 + Rolling XOR integrity...");
            for (int i = 0; i < bytes; i++)
            {
                if((i&0xFFFFF)==0)ct.ThrowIfCancellationRequested();
                bufA[i]=(byte)(i^(i>>12)^0x55);
            }
            for (int i = 0; i < bytes; i++)
            {
                if((i&0xFFFFF)==0)ct.ThrowIfCancellationRequested();
                byte expected=(byte)(i^(i>>12)^0x55);
                if(bufA[i]!=expected)errors++;
            }
            ct.ThrowIfCancellationRequested();

            progress?.Report($"Testing {sizeMb} MB RAM — Memory Copy bandwidth...");
            var swCopy = Stopwatch.StartNew();
            Buffer.BlockCopy(bufA, 0, bufB, 0, bytes);
            swCopy.Stop();

            // Verify all destination bytes, against the expected pattern too.
            for(int i=0;i<bytes;i++)
            {
                if((i&0xFFFFF)==0)ct.ThrowIfCancellationRequested();
                if(bufB[i]!=(byte)(i^(i>>12)^0x55))errors++;
            }
            ct.ThrowIfCancellationRequested();

            if (checksum == -1) errors++; // prevent dead-code elimination

            double gb = bytes / (1024.0 * 1024.0 * 1024.0);
            double writeGbS = gb / Math.Max(0.001, swWrite.Elapsed.TotalSeconds);
            double readGbS = gb / Math.Max(0.001, swRead.Elapsed.TotalSeconds);
            double copyGbS = gb / Math.Max(0.001, swCopy.Elapsed.TotalSeconds);

            return new RamTestResult
            {
                TestedMb = sizeMb,
                VerifiedBytes=(long)bytes*3,
                WriteGbPerSec = writeGbS,
                ReadGbPerSec = readGbS,
                CopyGbPerSec = copyGbS,
                ErrorCount = errors
            };
        }, ct);
    }

    /// <summary>
    /// Safely benchmarks Sequential Read/Write and Random 4K Read/Write on the selected drive using a temporary file.
    /// </summary>
    public static Task<DiskBenchResult> RunDiskBenchmarkAsync(
        string driveRoot,
        int testSizeMb,
        Func<float?> getDiskTempC,
        IProgress<string>? progress,
        CancellationToken ct,
        float thermalCutoffC=65f)
    {
        return Task.Run(() =>
        {
            testSizeMb = Math.Clamp(testSizeMb, 32, 512);
            ct.ThrowIfCancellationRequested();
            thermalCutoffC = Math.Clamp(thermalCutoffC,40f,75f);
            float? ValidTemp(float? t)=>t is >0 and <=150 && float.IsFinite(t.Value)?t:null;
            var startTemp=ValidTemp(getDiskTempC());
            if(startTemp>=thermalCutoffC)throw new InvalidOperationException("Disk benchmark blocked: storage thermal threshold reached.");
            string baseDir = ResolveWritableDir(driveRoot);
            var root=Path.GetPathRoot(Path.GetFullPath(baseDir)) ?? throw new IOException("Drive root unavailable");
            var targetDrive=new DriveInfo(root);
            if(targetDrive.AvailableFreeSpace < ((long)testSizeMb+256)*1024*1024)
                throw new IOException("Not enough drive free space (test file plus 256 MB safety reserve).");
            string tempFile = Path.Combine(baseDir, $"syspulse_bench_{Guid.NewGuid():N}.tmp");

            float? peakTemp = startTemp;
            bool owned=false;

            void SampleTemp()
            {
                ct.ThrowIfCancellationRequested();
                float? t=ValidTemp(getDiskTempC());
                if(t.HasValue)peakTemp=peakTemp.HasValue?Math.Max(peakTemp.Value,t.Value):t.Value;
                if(t>=thermalCutoffC)throw new InvalidOperationException("Disk benchmark stopped: storage thermal threshold reached.");
            }

            try
            {
                const int seqBlockSize = 1024 * 1024; // 1 MB
                byte[] block = new byte[seqBlockSize];
                new Random(42).NextBytes(block);

                // 1. Sequential Write
                progress?.Report($"Sequential Write ({testSizeMb} MB) on {driveRoot}...");
                var swSeqW = Stopwatch.StartNew();
                using (var fs = new FileStream(tempFile, FileMode.CreateNew, FileAccess.Write, FileShare.None, seqBlockSize, FileOptions.WriteThrough))
                {
                    owned=true;
                    for (int i = 0; i < testSizeMb; i++)
                    {
                        ct.ThrowIfCancellationRequested();
                        fs.Write(block, 0, block.Length);
                        if ((i & 15) == 0) SampleTemp();
                    }
                    fs.Flush(true);
                }
                swSeqW.Stop();
                double seqWriteMbS = testSizeMb / Math.Max(0.005, swSeqW.Elapsed.TotalSeconds);
                SampleTemp();

                // 2. Sequential Read
                progress?.Report($"Sequential Read ({testSizeMb} MB) on {driveRoot}...");
                var swSeqR = Stopwatch.StartNew();
                using (var fs = new FileStream(tempFile, FileMode.Open, FileAccess.Read, FileShare.None, seqBlockSize, FileOptions.SequentialScan))
                {
                    for(int i=0;i<testSizeMb;i++)
                    {
                        ct.ThrowIfCancellationRequested();
                        fs.ReadExactly(block);
                        if((i&15)==0)SampleTemp();
                    }
                }
                swSeqR.Stop();
                double seqReadMbS = testSizeMb / Math.Max(0.005, swSeqR.Elapsed.TotalSeconds);
                SampleTemp();

                // 3. Random 4K Read (512 ops = 2 MB)
                const int k4 = 4096;
                const int randOps = 512;
                byte[] smallBuf = new byte[k4];
                long totalBytes = (long)testSizeMb * seqBlockSize;
                long maxBlocks = Math.Max(1, totalBytes / k4);
                var rng = new Random(1337);

                progress?.Report($"Random 4K Read ({randOps} ops) on {driveRoot}...");
                var sw4kR = Stopwatch.StartNew();
                using (var fs = new FileStream(tempFile, FileMode.Open, FileAccess.Read, FileShare.None, k4, FileOptions.RandomAccess))
                {
                    for (int i = 0; i < randOps; i++)
                    {
                        ct.ThrowIfCancellationRequested();
                        long pos = rng.NextInt64(0, maxBlocks) * k4;
                        fs.Seek(pos, SeekOrigin.Begin);
                        fs.ReadExactly(smallBuf);
                        if((i&63)==0)SampleTemp();
                    }
                }
                sw4kR.Stop();
                double rand4kReadMbS = (randOps * 4.0 / 1024.0) / Math.Max(0.001, sw4kR.Elapsed.TotalSeconds);
                SampleTemp();

                // 4. Random 4K Write (256 ops = 1 MB)
                const int randWriteOps = 256;
                rng.NextBytes(smallBuf);
                progress?.Report($"Random 4K Write ({randWriteOps} ops) on {driveRoot}...");
                var sw4kW = Stopwatch.StartNew();
                using (var fs = new FileStream(tempFile, FileMode.Open, FileAccess.Write, FileShare.None, k4, FileOptions.RandomAccess | FileOptions.WriteThrough))
                {
                    for (int i = 0; i < randWriteOps; i++)
                    {
                        ct.ThrowIfCancellationRequested();
                        long pos = rng.NextInt64(0, maxBlocks) * k4;
                        fs.Seek(pos, SeekOrigin.Begin);
                        fs.Write(smallBuf, 0, k4);
                        if((i&31)==0)SampleTemp();
                    }
                    fs.Flush(true);
                }
                sw4kW.Stop();
                double rand4kWriteMbS = (randWriteOps * 4.0 / 1024.0) / Math.Max(0.001, sw4kW.Elapsed.TotalSeconds);
                SampleTemp();

                return new DiskBenchResult
                {
                    DrivePath = driveRoot,
                    TestSizeMb = testSizeMb,
                    SeqWriteMbPerSec = seqWriteMbS,
                    SeqReadMbPerSec = seqReadMbS,
                    Rand4KReadMbPerSec = rand4kReadMbS,
                    Rand4KWriteMbPerSec = rand4kWriteMbS,
                    StartTempC = startTemp,
                    PeakTempC = peakTemp
                };
            }
            finally
            {
                try { if (owned && File.Exists(tempFile)) File.Delete(tempFile); } catch { }
            }
        }, ct);
    }

    private static string ResolveWritableDir(string driveRoot)
    {
        if (!string.IsNullOrWhiteSpace(driveRoot))
        {
            string normalized = driveRoot.Trim();
            if (normalized.Length == 2 && normalized[1] == ':') normalized += Path.DirectorySeparatorChar;
            string[] candidates =
            {
                Path.Combine(normalized, "Users", Environment.UserName, "AppData", "Local", "Temp"),
                Path.Combine(normalized, "Temp"),
                normalized
            };
            foreach (var dir in candidates)
            {
                try
                {
                    if (!Directory.Exists(dir)) continue;
                    string probe = Path.Combine(dir, $".sp_probe_{Guid.NewGuid():N}");
                    using(var f=new FileStream(probe,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose))
                        f.WriteByte(1);
                    return dir;
                }
                catch { }
            }

            // Only fall back to system temp if target actually exists AND is the exact same Windows drive root as TempPath
            // (e.g. benchmarking C:\ without admin writes to C:\Users\...\Temp, never silently benchmarking C: when D: is read-only)
            string tempRoot = Path.GetPathRoot(Path.GetTempPath()) ?? "";
            string targetRoot = Path.GetPathRoot(normalized) ?? "";
            bool isSameDriveRoot = Directory.Exists(normalized)
                && !string.IsNullOrEmpty(targetRoot)
                && targetRoot.Equals(tempRoot, StringComparison.OrdinalIgnoreCase)
                && normalized.TrimEnd('\\', '/').Equals(targetRoot.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

            if (!isSameDriveRoot)
                throw new UnauthorizedAccessException($"Drive {driveRoot} is not writable or requires Administrator permission to write benchmark file.");
        }
        return Path.GetTempPath();
    }

    /// <summary>
    /// Measures Ping, Jitter, and Packet Loss to Local Gateway, Cloudflare 1.1.1.1, Google 8.8.8.8, and google.com.
    /// </summary>
    public static async Task<List<NetworkPingTargetResult>> RunNetworkDiagnosticAsync(IProgress<string>? progress, CancellationToken ct)
    {
        var targets = new List<(string Name, string Host)>();
        string? gw = DetectDefaultGateway();
        if (!string.IsNullOrWhiteSpace(gw))
            targets.Add(("Router / Gateway", gw));
        targets.Add(("Cloudflare DNS", "1.1.1.1"));
        targets.Add(("Google DNS", "8.8.8.8"));
        targets.Add(("Google Web", "google.com"));

        var results = new List<NetworkPingTargetResult>();
        const int count = 5;

        foreach (var (name, host) in targets)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report($"Ping {name} ({host})...");
            var rtts = new List<double>();
            using var ping = new Ping();

            for (int i = 0; i < count; i++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var reply = await ping.SendPingAsync(host, 1500).ConfigureAwait(false);
                    if (reply.Status == IPStatus.Success)
                        rtts.Add(reply.RoundtripTime);
                }
                catch { }
                await Task.Delay(120, ct).ConfigureAwait(false);
            }

            double? jitter = null;
            if (rtts.Count >= 2)
            {
                double diffSum = 0;
                for (int i = 1; i < rtts.Count; i++)
                    diffSum += Math.Abs(rtts[i] - rtts[i - 1]);
                jitter = diffSum / (rtts.Count - 1);
            }

            results.Add(new NetworkPingTargetResult
            {
                Name = name,
                Host = host,
                Sent = count,
                Received = rtts.Count,
                MinMs = rtts.Count > 0 ? rtts.Min() : null,
                AvgMs = rtts.Count > 0 ? rtts.Average() : null,
                MaxMs = rtts.Count > 0 ? rtts.Max() : null,
                JitterMs = jitter
            });
        }

        return results;
    }

    private static string? DetectDefaultGateway()
    {
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var gw = nic.GetIPProperties().GatewayAddresses
                    .FirstOrDefault(g => g.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
                if (gw != null) return gw.Address.ToString();
            }
        }
        catch { }
        return null;
    }

    /// <summary>
    /// Scans Windows System Event Log for last 30 days of BSOD, Kernel-Power 41, WHEA hardware, and Disk/NTFS errors.
    /// </summary>
    public static async Task<List<SystemErrorEntry>> ScanWindowsHardwareErrorsAsync(CancellationToken ct)
    {
        var list = new List<SystemErrorEntry>();
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows event logs required");

        const string xpath =
            "*[System[TimeCreated[timediff(@SystemTime) <= 2592000000] and (" +
            "(Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41) or " +
            "(Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001) or " +
            "(Provider[@Name='BugCheck']) or " +
            "(Provider[@Name='Microsoft-Windows-WHEA-Logger'] and (Level=1 or Level=2 or Level=3)) or " +
            "((Provider[@Name='disk'] or Provider[@Name='Ntfs'] or Provider[@Name='stornvme']) and (Level=1 or Level=2))" +
            ")]]";

        try
        {
            var psi = new ProcessStartInfo("wevtutil.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            psi.ArgumentList.Add("qe");
            psi.ArgumentList.Add("System");
            psi.ArgumentList.Add("/rd:true");
            psi.ArgumentList.Add("/c:30");
            psi.ArgumentList.Add("/f:xml");
            psi.ArgumentList.Add($"/q:{xpath}");

            using var proc = Process.Start(psi);
            if (proc == null) throw new IOException("Unable to start Windows event log query");
            using var reg = ct.Register(() => { try { if (!proc.HasExited) proc.Kill(true); } catch { } });

            var outTask = proc.StandardOutput.ReadToEndAsync(ct);
            var errTask = proc.StandardError.ReadToEndAsync(ct);
            await Task.WhenAll(outTask, errTask).ConfigureAwait(false);
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);

            if(proc.ExitCode!=0)throw new IOException("Windows event log query failed: "+proc.ExitCode);
            list.AddRange(ParseWevtutilXml(outTask.Result));
            if(!string.IsNullOrWhiteSpace(outTask.Result) && list.Count==0 && outTask.Result.Contains("<Event",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Windows event log response could not be parsed");
        }
        catch { throw; }

        return list;
    }

    public static List<SystemErrorEntry> ParseWevtutilXml(string xml)
    {
        var list = new List<SystemErrorEntry>();
        if (string.IsNullOrWhiteSpace(xml)) return list;

        var eventMatches = Regex.Matches(xml, @"<Event\b[^>]*>.*?</Event>", RegexOptions.Singleline);
        foreach (Match em in eventMatches)
        {
            string block = em.Value;
            string provider = Regex.Match(block, @"Provider\s+Name=['"" ]([^'"" ]+)['""]").Groups[1].Value;
            string eventId = Regex.Match(block, @"<EventID[^>]*>(\d+)</EventID>").Groups[1].Value;
            string timeRaw = Regex.Match(block, @"SystemTime=['""]([^'""]+)['""]").Groups[1].Value;

            string timeText = timeRaw;
            if (DateTime.TryParse(timeRaw, out var dt))
                timeText = dt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");

            string category = provider switch
            {
                "BugCheck" or "Microsoft-Windows-WER-SystemErrorReporting" => "BSOD (Màn hình xanh)",
                "Microsoft-Windows-Kernel-Power" => "Sập nguồn đột ngột",
                "Microsoft-Windows-WHEA-Logger" => "Lỗi phần cứng CPU/PCIe/RAM",
                _ => "Lỗi ổ cứng / NTFS"
            };

            string summary = (provider, eventId) switch
            {
                ("Microsoft-Windows-Kernel-Power", "41") => "Windows tắt đột ngột không đúng quy trình (mất điện / treo cứng / nguồn yếu).",
                ("BugCheck", _) or ("Microsoft-Windows-WER-SystemErrorReporting", "1001") => "Hệ thống ghi nhận lỗi màn hình xanh (BugCheck / Crash Dump).",
                ("Microsoft-Windows-WHEA-Logger", _) => "Cảnh báo lỗi phần cứng mức thấp (CPU, RAM hoặc khe PCIe/NVMe).",
                _ => $"Lỗi đọc/ghi ổ đĩa từ {provider} (Event ID {eventId})."
            };

            list.Add(new SystemErrorEntry
            {
                Category = category,
                Source = string.IsNullOrWhiteSpace(provider) ? "System" : provider,
                EventId = string.IsNullOrWhiteSpace(eventId) ? "-" : eventId,
                TimeText = timeText,
                Summary = summary
            });
        }
        return list;
    }

    /// <summary>
    /// Generates a 16-bit PCM Stereo WAV audio buffer in memory for native Left/Right speaker & sweep testing.
    /// </summary>
    public static byte[] GenerateStereoToneWav(double freqHz, double durationSec, bool leftChannel, bool rightChannel, bool sweep = false)
    {
        const int sampleRate = 44100;
        const short channels = 2;
        const short bitsPerSample = 16;
        int totalSamples = (int)(sampleRate * Math.Clamp(durationSec, 0.2, 5.0));
        int dataSize = totalSamples * channels * (bitsPerSample / 8);

        using var ms = new MemoryStream(44 + dataSize);
        using var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);

        // RIFF WAV header
        bw.Write(Encoding.ASCII.GetBytes("RIFF"));
        bw.Write(36 + dataSize);
        bw.Write(Encoding.ASCII.GetBytes("WAVE"));
        bw.Write(Encoding.ASCII.GetBytes("fmt "));
        bw.Write(16); // PCM chunk size
        bw.Write((short)1); // AudioFormat = PCM
        bw.Write(channels);
        bw.Write(sampleRate);
        bw.Write(sampleRate * channels * (bitsPerSample / 8));
        bw.Write((short)(channels * (bitsPerSample / 8)));
        bw.Write(bitsPerSample);
        bw.Write(Encoding.ASCII.GetBytes("data"));
        bw.Write(dataSize);

        double phase = 0;
        const double amplitude = 14000.0;
        for (int i = 0; i < totalSamples; i++)
        {
            double progress = (double)i / totalSamples;
            // Smooth fade-in/fade-out envelope (20ms) to avoid speaker clicks
            double env = 1.0;
            int fadeSamples = sampleRate / 50;
            if (i < fadeSamples) env = (double)i / fadeSamples;
            else if (i > totalSamples - fadeSamples) env = (double)(totalSamples - i) / fadeSamples;

            double curFreq = sweep ? (220.0 + progress * 660.0) : freqHz;
            phase += 2.0 * Math.PI * curFreq / sampleRate;
            short sample = (short)(Math.Sin(phase) * amplitude * env);

            bw.Write(leftChannel ? sample : (short)0);
            bw.Write(rightChannel ? sample : (short)0);
        }

        bw.Flush();
        return ms.ToArray();
    }

    /// <summary>
    /// Computes an overall 0..100 PC/Laptop health score from live telemetry and recent Windows hardware errors.
    /// </summary>
    public static SystemHealthReport EvaluateSystemHealth(HardwareSnapshot snap, IReadOnlyList<SystemErrorEntry> recentErrors, bool vi, bool useFahrenheit = false, bool errorsVerified = true)
    {
        int score = 100;
        var items = new List<HealthCheckItem>();

        // 1. CPU Thermal
        if (snap.Cpu.PackageTempC is float ct && float.IsFinite(ct) && ct>0 && ct<=150 && (snap.CpuThermal==null || snap.CpuThermal.Valid))
        {
            string ctStr = FormattingHelper.FormatTemp(ct, useFahrenheit);
            if (snap.CpuThermal != null ? snap.CpuThermal.Valid && snap.CpuThermal.Level >= 3 : ct >= 88f)
            {
                score -= 22;
                items.Add(new HealthCheckItem { Component = "CPU", Status = "Critical", Detail = vi ? $"Nhiệt độ CPU rất cao ({ctStr}) — nên vệ sinh tản nhiệt/keo." : $"CPU temperature critical ({ctStr}) — check cooling." });
            }
            else if (snap.CpuThermal != null ? snap.CpuThermal.Valid && snap.CpuThermal.Level >= 1 : ct >= 75f)
            {
                score -= 10;
                items.Add(new HealthCheckItem { Component = "CPU", Status = "Warn", Detail = vi ? $"Nhiệt độ CPU hơi ấm ({ctStr})." : $"CPU running warm ({ctStr})." });
            }
            else
            {
                items.Add(new HealthCheckItem { Component = "CPU", Status = "OK", Detail = vi ? $"Nhiệt độ CPU trong ngưỡng ({ctStr}, tải {FormattingHelper.FormatPercent(snap.Cpu.TotalLoadPercent)})." : $"CPU temperature within threshold ({ctStr}, load {FormattingHelper.FormatPercent(snap.Cpu.TotalLoadPercent)})." });
            }
        }
        else
        {
            items.Add(new HealthCheckItem { Component = "CPU", Status = "Unknown", Detail = vi ? "Chưa đọc được nhiệt độ CPU." : "CPU temperature unavailable." });
        }

        // 2. RAM Pressure
        if(!MaintenanceAdvisor.ValidMemory(snap.Memory))
            items.Add(new HealthCheckItem {Component="RAM",Status="Unknown",Detail=vi?"Chưa đọc được thông số RAM.":"RAM data unavailable."});
        else if (snap.Memory.LoadPercent >= 90f)
        {
            score -= 12;
            items.Add(new HealthCheckItem { Component = "RAM", Status = "Warn", Detail = vi ? $"RAM đang đầy ({snap.Memory.LoadPercent:0.#}% — {snap.Memory.UsedGb:0.0}/{snap.Memory.TotalGb:0.0} GB)." : $"RAM pressure high ({snap.Memory.LoadPercent:0.#}% — {snap.Memory.UsedGb:0.0}/{snap.Memory.TotalGb:0.0} GB)." });
        }
        else
        {
            items.Add(new HealthCheckItem { Component = "RAM", Status = "OK", Detail = vi ? $"Mức sử dụng RAM trong ngưỡng ({snap.Memory.UsedGb:0.0}/{snap.Memory.TotalGb:0.0} GB — {snap.Memory.LoadPercent:0.#}%)." : $"Memory usage within threshold ({snap.Memory.UsedGb:0.0}/{snap.Memory.TotalGb:0.0} GB — {snap.Memory.LoadPercent:0.#}%)." });
        }

        // 3. Storage Drives (Temp + SMART)
        var hotDisk = snap.Drives.FirstOrDefault(d => d.TempC is >= 55f);
        var wornDisk = snap.Drives.FirstOrDefault(d => MaintenanceAdvisor.ValidPercent(d.RemainingLifePercent)&&d.RemainingLifePercent is <= 20f);
        var unhealthyDisk = snap.Drives.FirstOrDefault(d => MaintenanceAdvisor.StorageLevel(d)>=MaintenanceLevel.Warning);
        if (unhealthyDisk != null || wornDisk != null)
        {
            score -= 25;
            var d = unhealthyDisk ?? wornDisk!;
            items.Add(new HealthCheckItem { Component = vi ? "Ổ cứng" : "Storage", Status = "Critical", Detail = vi ? $"{d.Name} cảnh báo SMART ({FormattingHelper.DriveHealthLabel(d.HealthStatus,true)}, tuổi thọ {d.RemainingLifePercent?.ToString("0") ?? "--"}%)." : $"{d.Name} SMART warning ({d.HealthStatus}, life {d.RemainingLifePercent?.ToString("0") ?? "--"}%)." });
        }
        else if (hotDisk != null)
        {
            score -= 10;
            string dtStr = FormattingHelper.FormatTemp(hotDisk.TempC, useFahrenheit);
            items.Add(new HealthCheckItem { Component = vi ? "Ổ cứng" : "Storage", Status = "Warn", Detail = vi ? $"{hotDisk.Name} hơi nóng ({dtStr})." : $"{hotDisk.Name} running warm ({dtStr})." });
        }
        else if(snap.Drives.Count==0 || snap.Drives.Any(d=>!MaintenanceAdvisor.ValidTemperature(d.TempC) || MaintenanceAdvisor.StorageLevel(d)==MaintenanceLevel.Unverified))
            items.Add(new HealthCheckItem {Component=vi?"Ổ cứng":"Storage",Status="Unknown",Detail=vi?"Thiếu dữ liệu nhiệt độ hoặc SMART.":"Storage thermal or SMART data incomplete."});
        else
        {
            items.Add(new HealthCheckItem { Component = vi ? "Ổ cứng" : "Storage", Status = "OK", Detail = vi ? $"Các ổ đã đọc ({snap.Drives.Count}) chưa báo cảnh báo SMART." : $"No SMART warning reported by the {snap.Drives.Count} observed drives." });
        }

        // 4. Battery Wear
        if (snap.Battery.Present && snap.Battery.WearLevelPercent is double wear)
        {
            if (wear >= 40.0)
            {
                score -= 18;
                items.Add(new HealthCheckItem { Component = vi ? "Pin máy tính" : "Battery", Status = "Critical", Detail = vi ? $"Pin chai nhiều ({wear:0.#}%), sức khỏe còn {snap.Battery.HealthPercent:0.#}%." : $"Heavy battery wear ({wear:0.#}%), health {snap.Battery.HealthPercent:0.#}%." });
            }
            else if (wear >= 20.0)
            {
                score -= 8;
                items.Add(new HealthCheckItem { Component = vi ? "Pin máy tính" : "Battery", Status = "Warn", Detail = vi ? $"Pin chai mức trung bình ({wear:0.#}%)." : $"Moderate battery wear ({wear:0.#}%)." });
            }
            else
            {
                items.Add(new HealthCheckItem { Component = vi ? "Pin máy tính" : "Battery", Status = "OK", Detail = vi ? $"Pin tốt — độ chai chỉ {wear:0.#}% (sức khỏe {snap.Battery.HealthPercent:0.#}%)." : $"Battery healthy — wear {wear:0.#}% (health {snap.Battery.HealthPercent:0.#}%)." });
            }
        }

        if(snap.Battery.Present && !snap.Battery.WearLevelPercent.HasValue)
            items.Add(new HealthCheckItem {Component=vi?"Pin":"Battery",Status="Unknown",Detail=vi?"Chưa đọc được độ chai pin.":"Battery wear unavailable."});
        foreach(var gpu in snap.Gpus)
        {
            if (gpu.CoreTempC is not float gt || !float.IsFinite(gt) || gt <= 0 || gt > 150 || (ReferenceEquals(gpu,snap.PrimaryGpu) && snap.GpuThermal is {Valid:false}))
                items.Add(new HealthCheckItem {Component="GPU",Status="Unknown",Detail=vi?$"{gpu.Name}: chưa đọc được nhiệt độ GPU.":$"{gpu.Name}: GPU temperature unavailable."});
            else if(ReferenceEquals(gpu,snap.PrimaryGpu) && snap.GpuThermal!=null ? snap.GpuThermal.Valid && snap.GpuThermal.Level>=3 : gt >= 88f)
            {
                score -= 22;
                items.Add(new HealthCheckItem {Component="GPU",Status="Critical",Detail=vi?$"{gpu.Name}: nhiệt độ {FormattingHelper.FormatTemp(gt,useFahrenheit)}, vượt ngưỡng kiểm tra.":$"{gpu.Name}: {FormattingHelper.FormatTemp(gt,useFahrenheit)}, above advisory threshold."});
            }
            else if(ReferenceEquals(gpu,snap.PrimaryGpu) && snap.GpuThermal!=null ? snap.GpuThermal.Valid && snap.GpuThermal.Level>=1 : gt >= 75f)
            {
                score -= 10;
                items.Add(new HealthCheckItem {Component="GPU",Status="Warn",Detail=vi?$"{gpu.Name}: nhiệt độ {FormattingHelper.FormatTemp(gt,useFahrenheit)}, cần theo dõi.":$"{gpu.Name}: {FormattingHelper.FormatTemp(gt,useFahrenheit)}, monitor temperature."});
            }
            else items.Add(new HealthCheckItem {Component="GPU",Status="OK",Detail=$"{gpu.Name}: {FormattingHelper.FormatTemp(gt,useFahrenheit)}"});
        }

        // 5. Recent Windows Crash / Hardware Event Errors
        int bsodCount = recentErrors.Count(e => e.Category.Contains("BSOD", StringComparison.OrdinalIgnoreCase));
        int wheaCount = recentErrors.Count(e => e.Source.Contains("WHEA", StringComparison.OrdinalIgnoreCase));
        int diskErrCount = recentErrors.Count(e => e.Category.Contains("ổ cứng", StringComparison.OrdinalIgnoreCase)
            || e.Source.Equals("disk", StringComparison.OrdinalIgnoreCase) || e.Source.Equals("Ntfs",StringComparison.OrdinalIgnoreCase)
            || e.Source.Equals("stornvme",StringComparison.OrdinalIgnoreCase));
        int uncleanCount = recentErrors.Count(e => e.Source.Equals("Microsoft-Windows-Kernel-Power",StringComparison.OrdinalIgnoreCase) && e.EventId=="41");
        if (bsodCount > 0 || wheaCount > 0 || diskErrCount > 0 || uncleanCount > 0)
        {
            score -= Math.Min(25, bsodCount * 8 + wheaCount * 6 + diskErrCount * 5 + uncleanCount * 3);
            items.Add(new HealthCheckItem
            {
                Component = vi ? "Nhật ký lỗi Windows" : "Windows Stability",
                Status = (bsodCount >= 2 || diskErrCount >= 2) ? "Critical" : "Warn",
                Detail = vi
                    ? $"Trong tối đa 30 sự kiện gần nhất của 30 ngày: {bsodCount} BSOD, {wheaCount} WHEA, {diskErrCount} lỗi đĩa, {uncleanCount} tắt đột ngột (chưa xác định nguyên nhân)."
                    : $"Up to 30 latest matching events in 30d: {bsodCount} BSOD, {wheaCount} WHEA, {diskErrCount} disk errors, {uncleanCount} unclean shutdowns (cause unknown)."
                
            });
        }
        else if(!errorsVerified)
            items.Add(new HealthCheckItem {Component=vi?"Nhật ký lỗi Windows":"Windows Stability",Status="Unknown",Detail=vi?"Chưa quét nhật ký Windows.":"Windows logs not scanned."});
        else
        {
            items.Add(new HealthCheckItem
            {
                Component = vi ? "Nhật ký lỗi Windows" : "Windows Stability",
                Status = "OK",
                Detail = vi ? "Không phát hiện lỗi BSOD, WHEA hay lỗi ổ cứng nghiêm trọng trong 30 ngày qua." : "No BSOD, WHEA hardware, or disk errors found in the last 30 days."
            });
        }

        score = Math.Clamp(score, 0, 100);
        bool critical=items.Any(i=>i.Status=="Critical");
        bool incomplete=items.Any(i=>i.Status=="Unknown");
        if (critical) score=Math.Min(score,69); // a serious known issue cannot be averaged away
        string grade = score >= 92 ? "A+" : score >= 82 ? "A" : score >= 70 ? "B" : score >= 55 ? "C" : "D";
        string summary = score >= 85
            ? (vi ? "Máy tính hoạt động rất tốt và ổn định." : "System is in excellent, stable condition.")
            : score >= 70
                ? (vi ? "Máy hoạt động ổn, có một vài điểm cần lưu ý bảo dưỡng." : "System is healthy with minor maintenance items.")
                : (vi ? "Phát hiện cảnh báo phần cứng/nhiệt độ cần kiểm tra sớm." : "Hardware or thermal warnings detected — attention recommended.");

        if(incomplete)
        {
            grade="—";
            summary=vi?"Chưa đủ dữ liệu để kết luận sức khỏe tổng thể.":"Incomplete data; overall health is unverified.";
        }
        if(critical)
            summary=(vi?"Có mục nghiêm trọng cần kiểm tra sớm.":"Critical finding requires attention.") + (incomplete ?
                (vi?" Chưa đủ dữ liệu cho các mục còn lại.":" Other readings are incomplete.") : "");
        return new SystemHealthReport { Score = score, Grade = grade, Summary = summary, Items = items };
    }
}
