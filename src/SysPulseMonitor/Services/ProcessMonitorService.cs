using System.Diagnostics;
using SysPulseMonitor.Models;

namespace SysPulseMonitor.Services;

/// <summary>
/// Lightweight process telemetry sampler computing delta CPU% and working-set RAM (MB)
/// for Top N active processes without blocking UI or throwing on protected system processes.
/// </summary>
public sealed class ProcessMonitorService
{
    private Dictionary<int, (TimeSpan CpuTime, DateTime SampleUtc)> _prevSamples = new();
    private readonly int _cpuCount = Math.Max(1, Environment.ProcessorCount);

    public List<TopProcessInfo> SampleTop(int count = 5)
    {
        var now = DateTime.UtcNow;
        var nextSamples = new Dictionary<int, (TimeSpan, DateTime)>();
        var results = new List<TopProcessInfo>();

        Process[] procs;
        try { procs = Process.GetProcesses(); }
        catch { return results; }

        foreach (var p in procs)
        {
            try
            {
                int pid = p.Id;
                if (pid <= 4) continue; // Skip System Idle / System kernel pseudo-processes

                TimeSpan totalCpu = p.TotalProcessorTime;
                double memMb = p.WorkingSet64 / (1024.0 * 1024.0);
                float cpuPct = 0f;

                if (_prevSamples.TryGetValue(pid, out var prev))
                {
                    double elapsedMs = (now - prev.SampleUtc).TotalMilliseconds;
                    if (elapsedMs > 100)
                    {
                        double cpuDeltaMs = (totalCpu - prev.CpuTime).TotalMilliseconds;
                        cpuPct = (float)Math.Clamp((cpuDeltaMs / (elapsedMs * _cpuCount)) * 100.0, 0.0, 100.0);
                    }
                }

                nextSamples[pid] = (totalCpu, now);
                results.Add(new TopProcessInfo
                {
                    Pid = pid,
                    Name = p.ProcessName,
                    CpuPercent = cpuPct,
                    MemoryMb = memMb
                });
            }
            catch
            {
                // Protected / exited process — safely ignore
            }
            finally
            {
                try { p.Dispose(); } catch { }
            }
        }

        _prevSamples = nextSamples;

        return results
            .OrderByDescending(x => x.CpuPercent >= 0.5f ? x.CpuPercent : 0f)
            .ThenByDescending(x => x.MemoryMb)
            .Take(count)
            .ToList();
    }
}
