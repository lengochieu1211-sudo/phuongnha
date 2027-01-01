namespace SysPulseMonitor.Services;

public enum LocalPowerAction { Shutdown, Restart, Sleep, Lock }
public enum PowerTickKind { Idle, Counting, Warning, Due, Interrupted }
public sealed record PowerTick(PowerTickKind Kind, LocalPowerAction? Action, TimeSpan Remaining);

/// <summary>Session-only schedule. Time anomalies, sleep/resume or a missed timer cancel rather than unexpectedly shutting down.</summary>
public sealed class PowerScheduleState
{
    private DateTimeOffset _last;
    private bool _warned;
    public LocalPowerAction? Action { get; private set; }
    public DateTimeOffset? DueUtc { get; private set; }

    public bool TrySchedule(LocalPowerAction action,int minutes,DateTimeOffset now)
    {
        if(Action.HasValue || action is not (LocalPowerAction.Shutdown or LocalPowerAction.Restart) || minutes is <1 or >1440) return false;
        return TryScheduleAt(action,now.ToUniversalTime().AddMinutes(minutes),now);
    }
    public bool TryScheduleAt(LocalPowerAction action,DateTimeOffset due,DateTimeOffset now)
    {
        if(Action.HasValue||action is not(LocalPowerAction.Shutdown or LocalPowerAction.Restart))return false;
        var delta=due-now;
        if(delta<TimeSpan.FromMinutes(1)||delta>TimeSpan.FromDays(1))return false;
        Action=action;DueUtc=due.ToUniversalTime();_last=now.ToUniversalTime();_warned=false;
        return true;
    }
    public bool Cancel()
    {
        bool active=Action.HasValue;
        Action=null; DueUtc=null; _warned=false;
        return active;
    }
    public PowerTick Tick(DateTimeOffset now)
    {
        if(!Action.HasValue || !DueUtc.HasValue) return new(PowerTickKind.Idle,null,TimeSpan.Zero);
        var action=Action.Value; now=now.ToUniversalTime();
        // Never execute a missed countdown after resume, long UI stalls or a clock jump.
        if(now<_last || now-_last>TimeSpan.FromSeconds(15))
        { Cancel(); return new(PowerTickKind.Interrupted,action,TimeSpan.Zero); }
        _last=now;
        var remaining=DueUtc.Value-now;
        if(remaining<=TimeSpan.Zero)
        {
            // Refuse execution when final warning has not been shown.
            bool warned=_warned; Cancel();
            return new(warned?PowerTickKind.Due:PowerTickKind.Interrupted,action,TimeSpan.Zero);
        }
        if(!_warned && remaining<=TimeSpan.FromMinutes(1))
        { _warned=true; return new(PowerTickKind.Warning,action,remaining); }
        return new(PowerTickKind.Counting,action,remaining);
    }
    public static string[] GracefulShutdownArgs(LocalPowerAction action)=>action switch
    {LocalPowerAction.Shutdown=>new[]{"/s","/t","0"},LocalPowerAction.Restart=>new[]{"/r","/t","0"},_=>Array.Empty<string>()};
}
