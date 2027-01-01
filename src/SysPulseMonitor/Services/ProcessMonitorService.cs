using System.Diagnostics;
using SysPulseMonitor.Models;

namespace SysPulseMonitor.Services;

/// <summary>Independent CPU and RAM rankings. PID reuse and first samples are not fabricated as zero CPU.</summary>
public sealed class ProcessMonitorService
{
    private Dictionary<int,(TimeSpan CpuTime,DateTime SampleUtc,DateTime StartUtc)> _prevSamples=new();
    private readonly int _cpuCount=Math.Max(1,Environment.ProcessorCount);
    public List<TopProcessInfo> SampleTop(int count=5)=>SampleGroups(count).Cpu;
    public (List<TopProcessInfo> Cpu,List<TopProcessInfo> Memory,TopProcessInfo? Own) SampleGroups(int count=5)
    {
        var now=DateTime.UtcNow;
        var next=new Dictionary<int,(TimeSpan,DateTime,DateTime)>();
        var results=new List<TopProcessInfo>();
        Process[] procs;
        try {procs=Process.GetProcesses();} catch{return(new(),new(),null);}
        foreach(var p in procs)
        {
            using(p)
            {
                try{
                    int pid=p.Id;if(pid<=4)continue;
                    TimeSpan total=p.TotalProcessorTime;
                    double mem=p.WorkingSet64/(1024.0*1024.0);
                    DateTime? start=null;
                    try{start=p.StartTime.ToUniversalTime();}catch{}
                    float cpu=0;bool known=false;
                    if(start.HasValue&&_prevSamples.TryGetValue(pid,out var prev)&&prev.StartUtc==start.Value)
                    {
                        double elapsed=(now-prev.SampleUtc).TotalMilliseconds,delta=(total-prev.CpuTime).TotalMilliseconds;
                        if(elapsed>100&&elapsed<=30000&&delta>=0)
                        { cpu=(float)Math.Clamp(delta/(elapsed*_cpuCount)*100.0,0,100);known=true; }
                    }
                    if(start.HasValue)next[pid]=(total,now,start.Value);
                    results.Add(new TopProcessInfo{Pid=pid,Name=p.ProcessName,CpuPercent=cpu,MemoryMb=mem,CpuSampleKnown=known,StartUtc=start});
                }catch{}
            }
        }
        _prevSamples=next;
        var cpuRank=results.OrderByDescending(x=>x.CpuSampleKnown).ThenByDescending(x=>x.CpuPercent).ThenByDescending(x=>x.MemoryMb).Take(count).ToList();
        var memoryRank=results.OrderByDescending(x=>x.MemoryMb).Take(count).ToList();
        // Window lookup can enumerate desktop windows; do this only for the at-most 10 displayed processes.
        foreach(var info in cpuRank.Concat(memoryRank).DistinctBy(x=>x.Pid))
        {try{using var p=Process.GetProcessById(info.Pid);info.HasWindow=info.StartUtc.HasValue&&p.StartTime.ToUniversalTime()==info.StartUtc.Value&&p.MainWindowHandle!=IntPtr.Zero;}catch{}}
        return (cpuRank,memoryRank,results.FirstOrDefault(x=>x.Pid==Environment.ProcessId));
    }
}
