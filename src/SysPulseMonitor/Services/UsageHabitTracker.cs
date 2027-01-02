using SysPulseMonitor.Models;

namespace SysPulseMonitor.Services;

// Estimates recent-input time; never sees content, key values, application names or titles.
public sealed record UsageDay(DateTime Date,double InputSeconds,double IdleSeconds,double HotSeconds,double HotObservedSeconds,double LongestSeconds,int LongIdleIntervals);
public sealed record UsageHabitView(bool Enabled,bool Available,bool RecentInput,double ContinuousSeconds,UsageDay[] Days,bool BreakDue)
{
    public static UsageHabitView Off { get; } = new(false,false,false,0,Array.Empty<UsageDay>(),false);
}
public sealed class UsageHabitTracker
{
    private readonly Dictionary<DateTime,UsageDay> _days=new();
    private long? _lastTick;
    private DateTime _lastLocal;
    private double _continuous;
    private bool _hadWork,_longIdleCounted;
    private long? _lastReminder;
    public void ResetInterval(){_lastTick=null;_continuous=0;_hadWork=false;_longIdleCounted=false;_lastReminder=null;}
    public void Import(IEnumerable<UsageDay> days,DateTime today)
    {
        _days.Clear();
        foreach(var d in days.Take(31))
            if(d.Date==d.Date.Date && d.Date>=today.Date.AddDays(-6) && d.Date<=today.Date
                && Valid(d.InputSeconds)&&Valid(d.IdleSeconds)&&Valid(d.HotSeconds)&&Valid(d.HotObservedSeconds)&&Valid(d.LongestSeconds)
                && d.InputSeconds+d.IdleSeconds<=90000 && d.HotSeconds<=d.HotObservedSeconds&&d.HotObservedSeconds<=d.InputSeconds+d.IdleSeconds&&d.LongIdleIntervals>=0)
                _days[d.Date]=d;
    }
    private static bool Valid(double s)=>double.IsFinite(s)&&s>=0&&s<=90000;
    public UsageDay[] Days(DateTime today)
    {
        foreach(var d in _days.Keys.Where(d=>d<today.Date.AddDays(-6)||d>today.Date).ToArray())_days.Remove(d);
        return _days.Values.OrderBy(d=>d.Date).ToArray();
    }
    public UsageHabitView Observe(bool enabled,DateTime local,long tick,double? idleSeconds,bool? hot,int reminderMinutes)
    {
        if(!enabled){ResetInterval();return UsageHabitView.Off;}
        bool available=idleSeconds is double n&&double.IsFinite(n)&&n>=0;
        bool recent=available&&idleSeconds!.Value<=60;
        if(!available){ResetInterval();return new(true,false,false,0,Days(local),false);}
        double seconds=_lastTick.HasValue?(tick-_lastTick.Value)/1000d:0;
        // No extrapolation over sleep, suspension, missing samples, wall-clock changes or midnight.
        bool validInterval=_lastTick.HasValue&&seconds>=0&&seconds<=20&&local.Date==_lastLocal.Date
            &&Math.Abs((local-_lastLocal).TotalSeconds-seconds)<=3;
        if(!validInterval){ResetInterval();seconds=0;}
        _lastTick=tick;_lastLocal=local;
        var date=local.Date;
        var day=_days.GetValueOrDefault(date,new(date,0,0,0,0,0,0));
        // Avoid repeated/rolled-back wall-clock samples increasing totals without bound.
        seconds=Math.Min(seconds<0?0:seconds,Math.Max(0,90000-day.InputSeconds-day.IdleSeconds));
        if(recent){_hadWork=true;_longIdleCounted=false;_continuous+=seconds;}
        else if(idleSeconds!.Value>=300)
        {
            if(_hadWork&&!_longIdleCounted){day=day with {LongIdleIntervals=day.LongIdleIntervals+1};_longIdleCounted=true;}
            _continuous=0;_hadWork=false;_lastReminder=null;
        }
        // Between 1 and 5 minutes of no recorded input, don't count as active
        // and don't claim the user has rested. Continue the same work interval.
        day=day with {InputSeconds=day.InputSeconds+(recent?seconds:0),IdleSeconds=day.IdleSeconds+(recent?0:seconds),
            HotSeconds=day.HotSeconds+(hot==true?seconds:0),HotObservedSeconds=day.HotObservedSeconds+(hot.HasValue?seconds:0),
            LongestSeconds=Math.Max(day.LongestSeconds,_continuous)};
        if(seconds>0)_days[date]=day;
        bool due=recent&&_continuous>=Math.Clamp(reminderMinutes,20,120)*60
            &&(!_lastReminder.HasValue||tick-_lastReminder.Value>=30*60*1000);
        return new(true,true,recent,_continuous,Days(local),due);
    }
    public void MarkReminder(long tick)=>_lastReminder=tick;
    public static string Describe(UsageHabitView view,bool vi)
    {
        if(!view.Enabled)return vi?"Theo dõi thói quen đang tắt. Bật trong Cài đặt > Pulse để bắt đầu.":"Usage habits are off. Enable them in Settings > Pulse.";
        string H(double s)=>$"{(int)(s/3600)}h {(int)(s%3600/60)}m";
        var today=view.Days.LastOrDefault(d=>d.Date==DateTime.Today);
        var lines=new List<string>{vi?"THÓI QUEN SỬ DỤNG":"USAGE HABITS",
            vi?"Ước tính theo tương tác chuột/bàn phím, không đo thời gian nhìn màn hình.":"Estimated from recent mouse/keyboard input, not actual screen-view time.",
            !view.Available?(vi?"Phiên không xác định hoặc đã khóa; đang tạm ngừng đo.":"Session unavailable or locked; measurement paused."):
            (vi?"Tương tác liên tục ước tính: ":"Estimated continuous interaction: ")+H(view.ContinuousSeconds)};
        if(today!=null)
        {
            lines.Add((vi?"Hôm nay có tương tác: ":"Recent input today: ")+H(today.InputSeconds));
            lines.Add((vi?"Không có tương tác: ":"No recent input: ")+H(today.IdleSeconds));
            lines.Add((vi?"Phiên dài nhất: ":"Longest interval: ")+H(today.LongestSeconds));
            lines.Add((vi?"Khoảng ngừng tương tác ≥5 phút: ":"Input gaps ≥5 min: ")+today.LongIdleIntervals);
            if(today.HotObservedSeconds>0)lines.Add((vi?"Có cảnh báo nhiệt / thời gian đo được: ":"Thermal warning / measured time: ")+H(today.HotSeconds)+" / "+H(today.HotObservedSeconds));
            else lines.Add(vi?"Chưa đủ số đo nhiệt để đánh giá.":"Not enough thermal readings to assess.");
        }
        lines.Add(vi?"7 ngày gần nhất (chỉ khi SysPulse theo dõi):":"Last 7 days (only while SysPulse monitored):");
        foreach(var d in view.Days)lines.Add($"{d.Date:dd/MM}: {H(d.InputSeconds)} | "+(vi?"phiên dài nhất ":"longest ")+H(d.LongestSeconds));
        var measured=view.Days.Where(d=>d.InputSeconds>=1800).ToArray();
        var longDays=measured.Count(d=>d.LongestSeconds>=7200);
        if(longDays>0)lines.Add(vi?$"Cần cải thiện: {longDays}/{measured.Length} ngày có phiên tương tác ≥2 giờ; ưu tiên chia nhỏ và đổi hoạt động.":$"Room to improve: {longDays}/{measured.Length} days had an input interval ≥2 hours; split sessions and vary activities.");
        else if(measured.Length>=3&&measured.All(d=>d.LongestSeconds<3600))
            lines.Add(vi?"Tín hiệu tích cực: các ngày có đủ mẫu đều không có phiên tương tác đến một giờ.":"Positive sign: sampled days had no input interval reaching an hour.");
        else lines.Add(vi?"Chưa đủ lịch sử để đánh giá xu hướng thói quen.":"Not enough history for a habit trend.");
        if(today!=null&&today.HotObservedSeconds>=900&&today.HotSeconds>=600)
            lines.Add(vi?"Cảnh báo nhiệt xuất hiện nhiều trong thời gian đo: kiểm tra tải nền, khe gió và tản nhiệt; chưa đủ để kết luận linh kiện hỏng.":"Thermal warnings accumulated during monitoring: review background load, airflow and cooling; this does not establish hardware failure.");
        lines.Add(vi?"Gợi ý: nghỉ 5–10 phút sau khoảng 50–60 phút, nhìn xa, đứng lên và đổi tư thế.":"Suggestion: take a 5–10 minute break after roughly 50–60 minutes, look away, stand and change posture.");
        lines.Add(vi?"Không tương tác không chứng minh đã nghỉ (ví dụ xem video/họp). Bật máy lâu không tự nó gây hỏng; nếu cảnh báo nhiệt kéo dài, giảm tải và kiểm tra thông gió.":"No input does not prove a break (e.g. watching video/meetings). Long uptime alone is not damaging; if thermal warnings persist, reduce load and check ventilation.");
        return string.Join(Environment.NewLine,lines);
    }
}
