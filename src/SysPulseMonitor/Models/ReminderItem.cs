namespace SysPulseMonitor.Models;

public enum ReminderScheduleType
{
    SolarOnce = 0,
    SolarDaily = 1,
    SolarMonthly = 2,
    SolarYearly = 3,
    LunarOnce = 4,
    LunarMonthly = 5,
    LunarYearly = 6,
    IntervalMinutes = 7
}

public class ReminderItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "";
    public string Note { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public ReminderScheduleType ScheduleType { get; set; } = ReminderScheduleType.LunarMonthly;

    // Date fields (meaning depends on Solar vs Lunar schedule)
    public int Day { get; set; } = 1;
    public int Month { get; set; } = 1;
    public int Year { get; set; } = DateTime.Today.Year;

    // Trigger time
    public int Hour { get; set; } = 8;
    public int Minute { get; set; } = 0;

    // For IntervalMinutes schedule
    public int IntervalMinutes { get; set; } = 45;

    // Optional advance notice (0 = on the day, 1..7 = remind N days before)
    public int RemindDaysBefore { get; set; } = 0;

    // Trigger tracking (prevents duplicate alerts in the same occurrence)
    public string LastTriggeredKey { get; set; } = "";
    public DateTime? LastIntervalTriggerUtc { get; set; }
    public DateTime? SnoozeUntilLocal { get; set; }

    // Compare only effective schedule fields, not hidden editor values or note/title.
    public bool HasSameSchedule(ReminderItem other)
    {
        if(ScheduleType!=other.ScheduleType)return false;
        if(ScheduleType==ReminderScheduleType.IntervalMinutes)return IntervalMinutes==other.IntervalMinutes;
        if(Hour!=other.Hour||Minute!=other.Minute)return false;
        if(ScheduleType==ReminderScheduleType.SolarDaily)return true;
        if(Day!=other.Day||RemindDaysBefore!=other.RemindDaysBefore)return false;
        if(ScheduleType is ReminderScheduleType.SolarMonthly or ReminderScheduleType.LunarMonthly)return true;
        if(Month!=other.Month)return false;
        return ScheduleType is ReminderScheduleType.SolarYearly or ReminderScheduleType.LunarYearly||Year==other.Year;
    }

    public ReminderItem Copy() => (ReminderItem)MemberwiseClone();

    public string FormatSchedule(bool vi)
    {
        string core = ScheduleType switch
        {
            ReminderScheduleType.SolarOnce => vi ? $"Dương lịch {Day:00}/{Month:00}/{Year} lúc {Hour:00}:{Minute:00}" : $"Solar {Year}-{Month:00}-{Day:00} at {Hour:00}:{Minute:00}",
            ReminderScheduleType.SolarDaily => vi ? $"Hàng ngày lúc {Hour:00}:{Minute:00}" : $"Daily at {Hour:00}:{Minute:00}",
            ReminderScheduleType.SolarMonthly => vi ? $"Ngày {Day} hàng tháng (DL) lúc {Hour:00}:{Minute:00}" : $"Monthly (Solar Day {Day}) at {Hour:00}:{Minute:00}",
            ReminderScheduleType.SolarYearly => vi ? $"Hàng năm {Day:00}/{Month:00} (DL) lúc {Hour:00}:{Minute:00}" : $"Yearly (Solar {Day:00}/{Month:00}) at {Hour:00}:{Minute:00}",
            ReminderScheduleType.LunarOnce => vi ? $"Âm lịch {Day:00}/{Month:00}/{Year} lúc {Hour:00}:{Minute:00}" : $"Lunar {Day:00}/{Month:00}/{Year} at {Hour:00}:{Minute:00}",
            ReminderScheduleType.LunarMonthly => vi ? $"Ngày {Day} Âm lịch hàng tháng lúc {Hour:00}:{Minute:00}" : $"Monthly (Lunar Day {Day}) at {Hour:00}:{Minute:00}",
            ReminderScheduleType.LunarYearly => vi ? $"Hàng năm {Day:00}/{Month:00} Âm lịch lúc {Hour:00}:{Minute:00}" : $"Yearly (Lunar {Day:00}/{Month:00}) at {Hour:00}:{Minute:00}",
            ReminderScheduleType.IntervalMinutes => vi ? $"Lặp lại mỗi {IntervalMinutes} phút" : $"Every {IntervalMinutes} minutes",
            _ => ""
        };
        if (RemindDaysBefore > 0 && ScheduleType is not (ReminderScheduleType.IntervalMinutes or ReminderScheduleType.SolarDaily))
            core += vi ? $" (báo trước {RemindDaysBefore} ngày)" : $" ({RemindDaysBefore}d early)";
        return core;
    }
}

public sealed record TriggeredReminder(string Id, string Title, string Message, bool IsHardwareAlert = false);
