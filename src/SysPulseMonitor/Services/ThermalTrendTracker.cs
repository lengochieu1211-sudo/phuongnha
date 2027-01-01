using SysPulseMonitor.Models;
namespace SysPulseMonitor.Services;

/// <summary>Time-based observation only. No hardware controls or persistent telemetry.</summary>
public sealed class ThermalTrendTracker
{
    private readonly Queue<(DateTime At, bool LowLoad)> _episodes = new();
    private DateTime? _last, _hotStart, _warmStart, _coolStart;
    private int _samples, _notifiedSeverity;
    private bool _episodeCounted, _hotStartedLowLoad;
    private string _source="";
    private float _previousWarn, _previousCritical, _peak;
    private ThermalObservation _lastResult = new();

    private void Reset()
    {
        _episodes.Clear(); _last = _hotStart = _warmStart = _coolStart = null;
        _samples=0; _notifiedSeverity=0; _episodeCounted=false; _peak=0; _lastResult=new();
    }

    public ThermalObservation Observe(DateTime sampleUtc, DateTime nowUtc, string source,
        float? temperature, float? load, float warning, float critical, int intervalMs)
    {
        // Missing, stale, future or changed source cannot extend a hot interval.
        var maxGap=TimeSpan.FromSeconds(Math.Clamp(intervalMs/1000.0*4,6,60));
        if (temperature is not float temp || !float.IsFinite(temp) || temp<=0 || temp>150 ||
            sampleUtc>nowUtc.AddSeconds(2) || nowUtc-sampleUtc>maxGap)
        { Reset(); return _lastResult; }
        if (_source!=source || _previousWarn!=warning || _previousCritical!=critical ||
            (_last.HasValue && (sampleUtc<_last.Value || sampleUtc-_last.Value>maxGap)))
        { Reset(); _source=source; _previousWarn=warning; _previousCritical=critical; }
        if (_last == sampleUtc)
            return new ThermalObservation{Valid=_lastResult.Valid,Level=_lastResult.Level,HotSeconds=_lastResult.HotSeconds,
                Episodes=_lastResult.Episodes,LowLoadEpisodes=_lastResult.LowLoadEpisodes,PeakC=_lastResult.PeakC,Samples=_lastResult.Samples};
        _last=sampleUtc; _samples++;
        while(_episodes.Count>0 && sampleUtc-_episodes.Peek().At>TimeSpan.FromMinutes(15)) _episodes.Dequeue();
        if(temp>=warning) _warmStart??=sampleUtc; else if(temp<warning-3) _warmStart=null;
        if(temp>=critical)
        {
            if(!_hotStart.HasValue){_hotStart=sampleUtc;_hotStartedLowLoad=load is >=0 and <=25;} _coolStart=null;
            _peak=Math.Max(_peak,temp);
            if (!_episodeCounted && sampleUtc-_hotStart.Value>=TimeSpan.FromSeconds(5))
            { _episodeCounted=true; _episodes.Enqueue((sampleUtc,_hotStartedLowLoad)); }
        }
        else
        {
            _hotStart=null;
            if(temp<warning-3)
            {
                _coolStart??=sampleUtc;
                if(sampleUtc-_coolStart.Value>=TimeSpan.FromSeconds(5))
                { _episodeCounted=false; _peak=0; }
                if(sampleUtc-_coolStart.Value>=TimeSpan.FromSeconds(30)) _notifiedSeverity=0;
            }
            else _coolStart=null;
        }
        double hotSeconds=_hotStart.HasValue?(sampleUtc-_hotStart.Value).TotalSeconds:0;
        double warmSeconds=_warmStart.HasValue?(sampleUtc-_warmStart.Value).TotalSeconds:0;
        int lowEpisodes=_episodes.Count(e=>e.LowLoad);
        // Absolute advisory escalation uses the configured critical threshold + 7, at most 95 C.
        // This is a conservative prompt to inspect, not a claim about chip limits or damage.
        bool urgent=temp>=Math.Min(95f,critical+7f) && temp>=critical;
        int severity=urgent || hotSeconds>=30 ? 3 :
            hotSeconds>=10 || warmSeconds>=120 || (lowEpisodes>=3 && temp>=warning) ? 2 :
            temp>=warning ? 1 : 0;
        bool newWarning=severity==2 && _notifiedSeverity<2;
        bool newCritical=severity==3 && _notifiedSeverity<3;
        if(severity>=2) _notifiedSeverity=Math.Max(_notifiedSeverity,severity);
        _lastResult=new ThermalObservation{ Valid=true,Level=severity,HotSeconds=hotSeconds,
            Episodes=_episodes.Count,LowLoadEpisodes=lowEpisodes,PeakC=Math.Max(temp,_peak),Samples=_samples,
            NewWarning=newWarning,NewCritical=newCritical };
        return _lastResult;
    }
}
