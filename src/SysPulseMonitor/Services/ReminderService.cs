using System.Text.Json;
using SysPulseMonitor.Models;

namespace SysPulseMonitor.Services;

public sealed class ReminderService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _lock = new();
    private readonly string _remindersPath;
    private List<ReminderItem> _items = new();
    private bool _writeBlocked;
    public string? LastPersistenceError { get; private set; }
    public string? LoadWarning { get; private set; }
    public string LoadWarningText(bool vi)=>_writeBlocked?(vi?"Không đọc được nhắc nhở. Đã khóa ghi để bảo toàn dữ liệu.":"Reminders could not be read. Writes are blocked to protect data."):(vi?"Không đọc được nhắc nhở. Đã giữ bản lỗi để khôi phục.":"Reminders could not be read. A recovery copy was preserved.");
    private DateTime _lastTempAlertUtc = DateTime.MinValue;
    private DateTime _lastGpuTempAlertUtc = DateTime.MinValue;
    private DateTime _lastDiskAlertUtc = DateTime.MinValue;
    private DateTime _lastLowBatAlertUtc = DateTime.MinValue;
    private DateTime _lastChargeLimitAlertUtc = DateTime.MinValue;
    private string _lastAutoMung1RamKey = "";

    public static string RemindersPath => Path.Combine(SettingsService.SettingsDirectory, "reminders.json");

    public ReminderService(string? customPath = null)
    {
        _remindersPath = string.IsNullOrWhiteSpace(customPath) ? RemindersPath : customPath;
    }

    public IReadOnlyList<ReminderItem> Items
    {
        get
        {
            lock (_lock) return _items.Select(r=>r.Copy()).ToList();
        }
    }

    public void Load()
    {
        lock (_lock)
        {
            _writeBlocked=false; LoadWarning=null; LastPersistenceError=null;
            try
            {
                if (File.Exists(_remindersPath))
                {
                    var loaded = JsonSerializer.Deserialize<List<ReminderItem>>(File.ReadAllText(_remindersPath), JsonOptions);
                    if (loaded == null) throw new InvalidDataException("Reminder file is empty");
                    BackupValidator.ValidateReminders(loaded);
                    _items=loaded;
                    return;
                }
            }
            catch(Exception ex)
            {
                _items=new();
                try
                {
                    var preserved=AtomicJsonFile.PreserveCorrupt(_remindersPath);
                    LoadWarning="Không đọc được nhắc nhở / Reminder file invalid; preserved: "+preserved;
                }
                catch
                {
                    _writeBlocked=true;
                    LoadWarning="Không đọc được nhắc nhở; khóa ghi để bảo toàn file / Reminder writes blocked: "+ex.Message;
                }
                return; // Never replace a corrupt source with default reminders on startup.
            }

            _items = new List<ReminderItem>
            {
                new()
                {
                    Title = "Ngày Mùng 1 Âm lịch",
                    Note = "Hôm nay là Mùng 1 Âm lịch hàng tháng.",
                    ScheduleType = ReminderScheduleType.LunarMonthly,
                    Day = 1,
                    Hour = 8,
                    Minute = 0,
                    RemindDaysBefore = 1,
                    Enabled = true
                },
                new()
                {
                    Title = "Ngày Rằm (15 Âm lịch)",
                    Note = "Hôm nay là Ngày Rằm (15 Âm lịch hàng tháng).",
                    ScheduleType = ReminderScheduleType.LunarMonthly,
                    Day = 15,
                    Hour = 8,
                    Minute = 0,
                    RemindDaysBefore = 1,
                    Enabled = true
                }
            };
            SaveLocked();
        }
    }

    public void Save()
    {
        lock (_lock) SaveLocked();
    }

    public void ReplaceAll(IEnumerable<ReminderItem> newItems)
    {
        lock(_lock) CommitLocked(newItems.Select(r=>r.Copy()).ToList());
    }
    private void CommitLocked(List<ReminderItem> next)
    {
        try
        {
            if(_writeBlocked)throw new IOException("Reminder writes blocked; preserve original file first.");
            BackupValidator.ValidateReminders(next);
            AtomicJsonFile.Write(_remindersPath,JsonSerializer.Serialize(next,JsonOptions));
            _items=next; LastPersistenceError=null;
        }
        catch(Exception ex){LastPersistenceError=ex.Message;throw;}
    }
    private void SaveLocked()
    {
        // Automatic schedule state remains in memory if disk unavailable; caller
        // can disclose the write failure rather than claim durable reminders.
        try { CommitLocked(_items); } catch { }
    }
    public void AddOrUpdate(ReminderItem item,bool requireExisting=false)
    {
        lock(_lock)
        {
            var next=_items.Select(r=>r.Copy()).ToList();
            int idx=next.FindIndex(r=>r.Id==item.Id);
            if(idx>=0)
            {
                var prior=next[idx];
                var updated=item.Copy();
                // Preserve the latest runtime state within the same lock. Metadata edits
                // must not re-arm an already fired occurrence or cancel a snooze.
                bool same=prior.HasSameSchedule(updated);
                updated.LastTriggeredKey=same?prior.LastTriggeredKey:"";
                updated.LastIntervalTriggerUtc=same?prior.LastIntervalTriggerUtc:null;
                updated.SnoozeUntilLocal=same?prior.SnoozeUntilLocal:null;
                next[idx]=updated;
            }
            else
            {
                if(requireExisting)throw new InvalidOperationException("Reminder no longer exists.");
                next.Add(item.Copy());
            }
            CommitLocked(next);
        }
    }
    public void Delete(string id)
    {
        lock(_lock)CommitLocked(_items.Where(r=>r.Id!=id).Select(r=>r.Copy()).ToList());
    }
    public void Snooze(string id,int minutes)
    {
        lock(_lock)
        {
            var next=_items.Select(r=>r.Copy()).ToList();
            var r=next.FirstOrDefault(x=>x.Id==id);
            if(r==null)return;
            r.SnoozeUntilLocal=DateTime.Now.AddMinutes(Math.Clamp(minutes,1,1440));
            CommitLocked(next);
        }
    }

    public static bool HasMatchingHardwareNotification(IEnumerable<TriggeredReminder> due,string pulseKey)
    {
        var id=pulseKey switch {
            "cpu-crit"=>"hw-cpu-temp","gpu-crit"=>"hw-gpu-temp","disk-crit"=>"hw-disk-temp",
            "bat-low"=>"hw-low-bat","bat-limit"=>"hw-bat-limit",_=>""
        };
        return id.Length>0 && due.Any(r=>r.IsHardwareAlert&&r.Id==id);
    }

    public bool MatchesDate(ReminderItem r, DateTime solarDate, LunarDate lunarDate)
    {
        if (!r.Enabled) return false;
        return r.ScheduleType switch
        {
            ReminderScheduleType.SolarOnce => solarDate.Day == r.Day && solarDate.Month == r.Month && solarDate.Year == r.Year,
            ReminderScheduleType.SolarDaily => true,
            ReminderScheduleType.SolarMonthly => solarDate.Day == r.Day,
            ReminderScheduleType.SolarYearly => solarDate.Day == r.Day && solarDate.Month == r.Month,
            ReminderScheduleType.LunarOnce => lunarDate.Day == r.Day && lunarDate.Month == r.Month && lunarDate.Year == r.Year && !lunarDate.IsLeapMonth,
            ReminderScheduleType.LunarMonthly => lunarDate.Day == r.Day,
            ReminderScheduleType.LunarYearly => lunarDate.Day == r.Day && lunarDate.Month == r.Month && !lunarDate.IsLeapMonth,
            _ => false
        };
    }

    public List<ReminderItem> GetRemindersForDate(DateTime solarDate)
    {
        var lunar = VietnameseLunarCalendar.FromSolar(solarDate);
        lock (_lock)
        {
            return _items.Where(r => MatchesDate(r, solarDate, lunar)).OrderBy(r => r.Hour).ThenBy(r => r.Minute).Select(r=>r.Copy()).ToList();
        }
    }

    // Calendar reminders must not depend on a successful sensor poll. The combined
    // entry point remains compatible with callers/tests; the app uses separate paths.
    public List<TriggeredReminder> EvaluateScheduled(DateTime nowLocal, AppSettings settings) =>
        EvaluateDue(nowLocal, null, settings);

    public List<TriggeredReminder> EvaluateHardware(DateTime nowLocal, HardwareSnapshot snap, AppSettings settings) =>
        EvaluateDue(nowLocal, snap, settings, includeScheduled: false);

    public List<TriggeredReminder> EvaluateDue(DateTime nowLocal, HardwareSnapshot? snap, AppSettings settings, bool includeScheduled = true)
    {
        var triggered = new List<TriggeredReminder>();
        bool vi = settings.IsVietnamese;

        lock (_lock)
        {
            if (includeScheduled)
            {
                var lunar = VietnameseLunarCalendar.FromSolar(nowLocal);
                bool changed = false;
                bool hasCustomLunarDayReminder = false;
                foreach (var r in _items)
                {
                    if (!r.Enabled) continue;

                    if (r.ScheduleType == ReminderScheduleType.LunarMonthly && r.Day == lunar.Day)
                        hasCustomLunarDayReminder = true;

                    // Snooze check
                    if (r.SnoozeUntilLocal.HasValue)
                    {
                        if (nowLocal >= r.SnoozeUntilLocal.Value)
                        {
                            r.SnoozeUntilLocal = null;
                            changed = true;
                            triggered.Add(new TriggeredReminder(
                                r.Id,
                                r.Title,
                                string.IsNullOrWhiteSpace(r.Note) ? r.FormatSchedule(vi) : r.Note));
                        }
                        continue;
                    }

                    if (r.ScheduleType == ReminderScheduleType.IntervalMinutes)
                    {
                        int mins = Math.Clamp(r.IntervalMinutes, 1, 1440);
                        if (!r.LastIntervalTriggerUtc.HasValue)
                        {
                            r.LastIntervalTriggerUtc = DateTime.UtcNow;
                            changed = true;
                        }
                        else if ((DateTime.UtcNow - r.LastIntervalTriggerUtc.Value).TotalMinutes >= mins)
                        {
                            r.LastIntervalTriggerUtc = DateTime.UtcNow;
                            changed = true;
                            triggered.Add(new TriggeredReminder(
                                r.Id,
                                r.Title,
                                string.IsNullOrWhiteSpace(r.Note) ? r.FormatSchedule(vi) : r.Note));
                        }
                        continue;
                    }

                    var scheduled = new DateTime(nowLocal.Year, nowLocal.Month, nowLocal.Day, Math.Clamp(r.Hour, 0, 23), Math.Clamp(r.Minute, 0, 59), 0);
                    double diffMin = (nowLocal - scheduled).TotalMinutes;
                    if (diffMin < 0 || diffMin > 15) continue;

                    // Check on-the-day match
                    bool matchToday = MatchesDate(r, nowLocal, lunar);
                    // Check advance notice (RemindDaysBefore) match
                    int earlyDays = Math.Clamp(r.RemindDaysBefore, 0, 7);
                    bool matchEarly = false;
                    if (!matchToday && earlyDays > 0 && r.ScheduleType != ReminderScheduleType.SolarDaily)
                    {
                        var targetSolar = nowLocal.Date.AddDays(earlyDays);
                        var targetLunar = VietnameseLunarCalendar.FromSolar(targetSolar);
                        matchEarly = MatchesDate(r, targetSolar, targetLunar);
                    }

                    if (!matchToday && !matchEarly) continue;

                    string suffix = matchEarly ? $"-early{earlyDays}" : "";
                    string key = $"{nowLocal:yyyyMMdd}-{r.Hour:00}{r.Minute:00}{suffix}";
                    if (!string.Equals(r.LastTriggeredKey, key, StringComparison.Ordinal))
                    {
                        r.LastTriggeredKey = key;
                        changed = true;

                        string title = matchEarly
                            ? (vi ? $"[Sắp tới - còn {earlyDays} ngày] {r.Title}" : $"[Upcoming in {earlyDays}d] {r.Title}")
                            : r.Title;
                        string body = string.IsNullOrWhiteSpace(r.Note)
                            ? $"{r.FormatSchedule(vi)} • {lunar.ShortLabel(vi)}"
                            : r.Note;
                        triggered.Add(new TriggeredReminder(r.Id, title, body));
                    }
                }

                if (changed) SaveLocked();

                // Built-in auto Mùng 1 / Rằm notification (only if user has no enabled LunarMonthly reminder for today)
                if (settings.EnableMung1RamAutoRemind && lunar.IsMung1OrRam && !hasCustomLunarDayReminder && nowLocal.Hour >= 8 && nowLocal.Hour <= 20)
                {
                    string autoKey = $"{nowLocal:yyyyMMdd}";
                    if (_lastAutoMung1RamKey != autoKey)
                    {
                        _lastAutoMung1RamKey = autoKey;
                        string title = lunar.IsMung1
                            ? (vi ? "Hôm nay là Mùng 1 Âm lịch" : "Today is Lunar 1st Day")
                            : (vi ? "Hôm nay là Ngày Rằm (15 Âm lịch)" : "Today is Lunar Full Moon (15th)");
                        triggered.Add(new TriggeredReminder("auto-lunar", title, lunar.FullLabel(vi)));
                    }
                }

            }

            if (snap is null) return triggered; // No sensor reading: never synthesize a hardware alert.

            // Hardware Alert 1: CPU / GPU Critical Temperature (5 min cooldown)
            if (settings.EnableTempAlertNotification)
            {
                if (snap.Cpu.PackageTempC is float ct && (snap.CpuThermal != null ? snap.CpuThermal.Valid && snap.CpuThermal.NewCritical : ct >= settings.TempCriticalC && (DateTime.UtcNow - _lastTempAlertUtc).TotalMinutes>=5))
                {
                    _lastTempAlertUtc = DateTime.UtcNow;
                    string critLabel = FormattingHelper.FormatTemp(settings.TempCriticalC, settings.UseFahrenheit);
                    triggered.Add(new TriggeredReminder(
                        "hw-cpu-temp",
                        vi ? "Cảnh báo nhiệt độ CPU cao!" : "High CPU Temperature Alert!",
                        vi ? $"CPU đang đạt {FormattingHelper.FormatTemp(ct, settings.UseFahrenheit)} (ngưỡng {critLabel})."
                           : $"CPU reached {FormattingHelper.FormatTemp(ct, settings.UseFahrenheit)} (threshold {critLabel}).",
                        IsHardwareAlert: true));
                }
                if (snap.PrimaryGpu?.CoreTempC is float gt && (snap.GpuThermal != null ? snap.GpuThermal.Valid && snap.GpuThermal.NewCritical : gt >= settings.TempCriticalC && (DateTime.UtcNow-_lastGpuTempAlertUtc).TotalMinutes>=5))
                {
                    _lastGpuTempAlertUtc = DateTime.UtcNow;
                    string critLabel = FormattingHelper.FormatTemp(settings.TempCriticalC, settings.UseFahrenheit);
                    triggered.Add(new TriggeredReminder(
                        "hw-gpu-temp",
                        vi ? "Cảnh báo nhiệt độ GPU cao!" : "High GPU Temperature Alert!",
                        vi ? $"GPU đang đạt {FormattingHelper.FormatTemp(gt, settings.UseFahrenheit)} (ngưỡng {critLabel})."
                           : $"GPU reached {FormattingHelper.FormatTemp(gt, settings.UseFahrenheit)} (threshold {critLabel}).",
                        IsHardwareAlert: true));
                }
            }

            // Hardware Alert 2: Storage HDD/SSD/NVMe Overheat (10 min cooldown)
            if (settings.EnableDiskTempAlertNotification && (snap.DriveThermal != null ? snap.DriveThermal.Valid&&snap.DriveThermal.NewCritical : (DateTime.UtcNow - _lastDiskAlertUtc).TotalMinutes >= 10))
            {
                var hotDrive = snap.Drives.Where(d=>d.TempC is float dt&&float.IsFinite(dt)&&dt>=settings.DiskTempAlertC).OrderByDescending(d=>d.TempC).FirstOrDefault();
                if (hotDrive != null)
                {
                    _lastDiskAlertUtc = DateTime.UtcNow;
                    string diskCritLabel = FormattingHelper.FormatTemp(settings.DiskTempAlertC, settings.UseFahrenheit);
                    triggered.Add(new TriggeredReminder(
                        "hw-disk-temp",
                        vi ? "Cảnh báo ổ cứng quá nóng!" : "Storage Drive Overheat Alert!",
                        vi ? $"{hotDrive.Name} đang đạt {FormattingHelper.FormatTemp(hotDrive.TempC, settings.UseFahrenheit)} (ngưỡng {diskCritLabel})."
                           : $"{hotDrive.Name} reached {FormattingHelper.FormatTemp(hotDrive.TempC, settings.UseFahrenheit)} (threshold {diskCritLabel}).",
                        IsHardwareAlert: true));
                }
            }

            // Hardware Alert 3: Low Battery Alert (10 min cooldown)
            if (settings.EnableLowBatteryAlert && snap.Battery.Present && snap.Battery.ConfirmedOnBattery &&
                snap.Battery.ChargePercent is float bp && bp <= 20f &&
                (DateTime.UtcNow - _lastLowBatAlertUtc).TotalMinutes >= 10)
            {
                _lastLowBatAlertUtc = DateTime.UtcNow;
                triggered.Add(new TriggeredReminder(
                    "hw-low-bat",
                    vi ? "Pin yếu — Hãy cắm sạc!" : "Low Battery — Plug In Soon!",
                    vi ? $"Pin còn {bp:0}% • Độ chai pin: {FormattingHelper.FormatPercent(snap.Battery.WearLevelPercent)}"
                       : $"Battery at {bp:0}% • Wear Level: {FormattingHelper.FormatPercent(snap.Battery.WearLevelPercent)}",
                    IsHardwareAlert: true));
            }

            // Hardware Alert 4: Battery Charge Limit Anti-Wear Reminder (20 min cooldown)
            // Trigger only when actively charging so laptops using BIOS 80% conservation mode (plugged in, not charging) are not spammed.
            if (settings.EnableBatteryChargeLimitAlert && snap.Battery.Present &&
                snap.Battery.ConfirmedCharging &&
                snap.Battery.ChargePercent is float curPct && curPct >= settings.BatteryChargeLimitPercent &&
                (DateTime.UtcNow - _lastChargeLimitAlertUtc).TotalMinutes >= 20)
            {
                _lastChargeLimitAlertUtc = DateTime.UtcNow;
                triggered.Add(new TriggeredReminder(
                    "hw-bat-limit",
                    vi ? $"Pin đang sạc ở {curPct:0}%" : $"Battery charging at {curPct:0}%",
                    vi ? $"Ngưỡng nhắc: {settings.BatteryChargeLimitPercent}%. Dùng giới hạn sạc của hãng nếu máy hỗ trợ."
                       : $"Advisory threshold: {settings.BatteryChargeLimitPercent}%. Use the manufacturer's charge limit if supported.",
                    IsHardwareAlert: true));
            }
        }

        return triggered;
    }
}
