using SysPulseMonitor.Models;
namespace SysPulseMonitor.Services;

/// <summary>Bounded, session-only rolling temperature observations. No extrapolation across gaps or hardware controls.</summary>
public sealed class ThermalTrendTracker
{
    private sealed class Bucket(DateTime at)
    {
        internal readonly DateTime At=at;
        internal int Samples,Gaps;
        internal double Sum,Covered,Warm,Critical,LoadKnown,LowWarm,HighWarm;
        internal float Min=float.PositiveInfinity,Max=float.NegativeInfinity;
    }
    private readonly SortedDictionary<DateTime,Bucket> _history=new();
    private readonly Queue<(DateTime At,bool LowLoad)> _episodes=new();
    private DateTime? _last,_lastValid,_hotStart,_warmStart,_lowWarmStart,_coolStart,_lastNotice;
    private int _notifiedSeverity;
    private double _episodeLowSeconds;
    private bool _episodeCounted,_episodeLowCounted,_inGap;
    private float? _lastTemp,_lastLoad;
    private string _source="";
    private float _previousWarn,_previousCritical;
    private ThermalObservation _lastResult=new();
    private ThermalMinutePoint[] _minutePoints=Array.Empty<ThermalMinutePoint>();
    private DateTime _lastPointRefresh=DateTime.MinValue;

    private void ResetContinuous()
    {
        _last = _hotStart = _warmStart = _lowWarmStart = _coolStart = null;
        _lastTemp=_lastLoad=null;
        _episodeLowSeconds=0;_episodeCounted=_episodeLowCounted=false;
    }
    private void ResetSource(string source,float warning,float critical)
    {
        _history.Clear();_episodes.Clear();ResetContinuous();_lastValid=_lastNotice=null;
        _notifiedSeverity=0;_inGap=false;_source=source;_previousWarn=warning;_previousCritical=critical;
        _lastResult=new();_minutePoints=Array.Empty<ThermalMinutePoint>();_lastPointRefresh=DateTime.MinValue;
    }
    private static DateTime Minute(DateTime t)=>new(t.Ticks-t.Ticks%TimeSpan.TicksPerMinute,DateTimeKind.Utc);
    private Bucket GetBucket(DateTime utc)
    {
        DateTime minute=Minute(utc);
        if(!_history.TryGetValue(minute,out var b)){b=new Bucket(minute);_history[minute]=b;}
        while(_history.Count>1440)_history.Remove(_history.First().Key);
        return b;
    }
    private void Prune(DateTime now)
    {
        var lower=Minute(now).AddMinutes(-1439);
        while(_history.Count>0&&_history.First().Key<lower)_history.Remove(_history.First().Key);
        while(_episodes.Count>0&&now-_episodes.Peek().At>TimeSpan.FromMinutes(15))_episodes.Dequeue();
    }
    private void MarkGap(DateTime now)
    {
        if(_lastValid.HasValue&&!_inGap){GetBucket(now).Gaps++;_inGap=true;}
        ResetContinuous();
        // A long interruption permits a new current warning, but never reconstructs a historical hot interval.
        if(_lastNotice.HasValue&&now-_lastNotice.Value>=TimeSpan.FromMinutes(5))_notifiedSeverity=0;
    }
    private void AddInterval(DateTime from,DateTime to,float previousTemp,float temp,float? previousLoad,float? load,float warning,float critical)
    {
        // Count duration only between adjacent verified samples. Both endpoints must support the classification.
        bool warm=previousTemp>=warning&&temp>=warning,hot=previousTemp>=critical&&temp>=critical;
        bool loadKnown=previousLoad.HasValue&&load.HasValue;
        bool low=loadKnown&&previousLoad is <=25&&load is <=25;
        bool high=loadKnown&&previousLoad is >=75&&load is >=75;
        for(var cursor=from;cursor<to;)
        {
            var end=Minute(cursor).AddMinutes(1);if(end>to)end=to;
            double seconds=(end-cursor).TotalSeconds;
            var b=GetBucket(cursor);
            b.Covered+=seconds;if(warm)b.Warm+=seconds;if(hot)b.Critical+=seconds;
            if(loadKnown)b.LoadKnown+=seconds;
            if(warm&&low)b.LowWarm+=seconds;if(warm&&high)b.HighWarm+=seconds;
            cursor=end;
        }
        if(hot&&low)_episodeLowSeconds+=(to-from).TotalSeconds;
    }
    private sealed class WindowAccumulator(int minutes,DateTime lower)
    {
        internal readonly DateTime Lower=lower;
        private int _samples,_gaps;
        private double _covered,_warm,_critical,_load,_low,_high,_sum;
        private float _min=float.PositiveInfinity,_max=float.NegativeInfinity;
        internal void Add(Bucket b)
        {
            _samples+=b.Samples;_gaps+=b.Gaps;_covered+=b.Covered;_warm+=b.Warm;_critical+=b.Critical;
            _load+=b.LoadKnown;_low+=b.LowWarm;_high+=b.HighWarm;_sum+=b.Sum;
            if(b.Samples>0){_min=Math.Min(_min,b.Min);_max=Math.Max(_max,b.Max);}
        }
        internal ThermalWindowSummary Build()=>new(){Minutes=minutes,Samples=_samples,Gaps=_gaps,CoveredSeconds=Math.Min(minutes*60,_covered),
            WarmSeconds=_warm,CriticalSeconds=_critical,LoadKnownSeconds=_load,LowLoadWarmSeconds=_low,HighLoadWarmSeconds=_high,
            MinC=_samples==0?null:_min,AverageC=_samples==0?null:(float)(_sum/_samples),MaxC=_samples==0?null:_max};
    }
    private List<ThermalWindowSummary> Summaries(DateTime now)
    {
        Prune(now);var current=Minute(now);
        var accum=new[]{new WindowAccumulator(15,current.AddMinutes(-14)),new WindowAccumulator(60,current.AddMinutes(-59)),new WindowAccumulator(1440,current.AddMinutes(-1439))};
        foreach(var b in _history.Values)
            foreach(var w in accum)if(b.At>=w.Lower)w.Add(b);
        return accum.Select(w=>w.Build()).ToList();
    }
    private ThermalMinutePoint[] GraphPoints(DateTime now)
    {
        // Reuse immutable point snapshots across sensor ticks; the graph is minute-resolution.
        if(_lastPointRefresh!=DateTime.MinValue&&now>=_lastPointRefresh&&now-_lastPointRefresh<TimeSpan.FromSeconds(10))return _minutePoints;
        _lastPointRefresh=now;
        _minutePoints=_history.Values.Where(b=>b.Samples>0).Select(b=>new ThermalMinutePoint{AtUtc=b.At,Samples=b.Samples,CoveredSeconds=b.Covered,Gaps=b.Gaps,
            MinC=b.Min,MeanC=(float)(b.Sum/b.Samples),MaxC=b.Max}).ToArray();
        return _minutePoints;
    }
    private ThermalObservation Result(DateTime now,bool valid,int severity=0,double hot=0,double warm=0,double lowWarm=0,double recovery=0,bool newWarning=false,bool newCritical=false)
    {
        var windows=Summaries(now);
        var recent=windows[0];
        _lastResult=new ThermalObservation{MinutePoints=GraphPoints(now),WarningThresholdC=_previousWarn,CriticalThresholdC=_previousCritical,Valid=valid,Level=severity,HotSeconds=hot,WarmSeconds=warm,LowLoadWarmSeconds=lowWarm,
            RecoverySeconds=recovery,LastValidSampleUtc=_lastValid,Windows=windows,Episodes=_episodes.Count,
            LowLoadEpisodes=_episodes.Count(e=>e.LowLoad),PeakC=recent.MaxC??0,Samples=recent.Samples,
            NewWarning=newWarning,NewCritical=newCritical};
        return _lastResult;
    }
    public ThermalObservation Observe(DateTime sampleUtc,DateTime nowUtc,string source,
        float? temperature,float? load,float warning,float critical,int intervalMs)
    {
        var maxGap=TimeSpan.FromSeconds(Math.Clamp(intervalMs/1000.0*4,6,60));
        // Threshold or sensor source changes are not a continuous comparable measurement series.
        if(_source!=source||_previousWarn!=warning||_previousCritical!=critical)
            ResetSource(source,warning,critical);
        if(temperature is not float temp||!float.IsFinite(temp)||temp<=0||temp>150||
           !float.IsFinite(warning)||!float.IsFinite(critical)||critical<=warning||
           sampleUtc>nowUtc.AddSeconds(2)||nowUtc-sampleUtc>maxGap||
           (_lastValid.HasValue&&sampleUtc<_lastValid.Value))
        {MarkGap(nowUtc);return Result(nowUtc,false);}
        if(_last==sampleUtc)
            return Result(nowUtc,true,_lastResult.Level,_lastResult.HotSeconds,_lastResult.WarmSeconds,_lastResult.LowLoadWarmSeconds,_lastResult.RecoverySeconds);
        float? validLoad=load is float l&&float.IsFinite(l)&&l>=0&&l<=100?l:null;
        if(_last.HasValue&&sampleUtc-_last.Value>maxGap)MarkGap(sampleUtc);
        if(_last.HasValue&&_lastTemp.HasValue)
            AddInterval(_last.Value,sampleUtc,_lastTemp.Value,temp,_lastLoad,validLoad,warning,critical);
        var bucket=GetBucket(sampleUtc);bucket.Samples++;bucket.Sum+=temp;
        bucket.Min=Math.Min(bucket.Min,temp);bucket.Max=Math.Max(bucket.Max,temp);
        _last=_lastValid=sampleUtc;_lastTemp=temp;_lastLoad=validLoad;_inGap=false;
        Prune(sampleUtc);
        if(temp>=warning)_warmStart??=sampleUtc;else _warmStart=null;
        if(temp>=warning&&validLoad is <=25)_lowWarmStart??=sampleUtc;else _lowWarmStart=null;
        if(temp>=critical)
        {
            if(!_hotStart.HasValue){_hotStart=sampleUtc;_episodeLowSeconds=0;}
            _coolStart=null;
            if(!_episodeCounted&&sampleUtc-_hotStart.Value>=TimeSpan.FromSeconds(5))
            {
                _episodeCounted=true;_episodeLowCounted=_episodeLowSeconds>=5;
                _episodes.Enqueue((sampleUtc,_episodeLowCounted));
            }
        }
        else
        {
            _hotStart=null;_episodeLowSeconds=0;
            if(temp<warning-3)
            {
                _coolStart??=sampleUtc;
                if(sampleUtc-_coolStart.Value>=TimeSpan.FromSeconds(5))_episodeCounted=_episodeLowCounted=false;
                if(sampleUtc-_coolStart.Value>=TimeSpan.FromSeconds(30))_notifiedSeverity=0;
            }
            else _coolStart=null;
        }
        double hot=_hotStart.HasValue?(sampleUtc-_hotStart.Value).TotalSeconds:0;
        double warm=_warmStart.HasValue?(sampleUtc-_warmStart.Value).TotalSeconds:0;
        double lowWarm=_lowWarmStart.HasValue?(sampleUtc-_lowWarmStart.Value).TotalSeconds:0;
        double recovery=_coolStart.HasValue?(sampleUtc-_coolStart.Value).TotalSeconds:0;
        // Advisory thresholds are user settings, not model-specific component limits.
        bool urgent=temp>=Math.Min(95f,critical+7f)&&temp>=critical;
        int severity=urgent||hot>=30?3:hot>=10||warm>=120||lowWarm>=60||(_episodes.Count>=3&&temp>=warning)?2:temp>=warning?1:0;
        bool newWarning=severity==2&&_notifiedSeverity<2;
        bool newCritical=severity==3&&_notifiedSeverity<3;
        if(severity>=2){_notifiedSeverity=Math.Max(_notifiedSeverity,severity);if(newWarning||newCritical)_lastNotice=sampleUtc;}
        return Result(sampleUtc,true,severity,hot,warm,lowWarm,recovery,newWarning,newCritical);
    }

    // Current reading unavailable: preserve prior measured history but break all continuous intervals.
    public ThermalObservation ObserveUnavailable(DateTime nowUtc)
    {
        MarkGap(nowUtc);return Result(nowUtc,false);
    }
}
