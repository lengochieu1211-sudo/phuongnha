using System.Text.Json;
using SysPulseMonitor.Models;
using SysPulseMonitor.Services;

int passed = 0;
int failed = 0;

void Assert(bool condition, string name)
{
    if (condition)
    {
        Console.WriteLine($"  [PASS] {name}");
        passed++;
    }
    else
    {
        Console.WriteLine($"  [FAIL] {name}");
        failed++;
    }
}

Console.WriteLine("=== SysPulse Monitor Full Feature & Audit Verification Suite ===");

// 1. Battery Wear Level (Độ chai pin)
var batHealthy = new BatteryInfo { Present = true, DesignCapacityMwh = 50000, FullChargeCapacityMwh = 45000 };
Assert(Math.Abs((batHealthy.WearLevelPercent ?? -1) - 10.0) < 0.01, "Battery wear 50000 -> 45000 mWh == 10.0%");
Assert(Math.Abs((batHealthy.HealthPercent ?? -1) - 90.0) < 0.01, "Battery health 50000 -> 45000 mWh == 90.0%");

var batNew = new BatteryInfo { Present = true, DesignCapacityMwh = 50000, FullChargeCapacityMwh = 51500 };
Assert(Math.Abs((batNew.WearLevelPercent ?? -1) - 0.0) < 0.01, "Brand new battery (Full > Design) clamps wear to 0%");
Assert(Math.Abs((batNew.HealthPercent ?? -1) - 100.0) < 0.01, "Brand new battery health clamps to 100%");

var batExplicit = new BatteryInfo { Present = true, ExplicitWearLevelPercent = 27.5 };
Assert(Math.Abs((batExplicit.WearLevelPercent ?? -1) - 27.5) < 0.01, "Explicit wear override returns 27.5%");

var batNone = new BatteryInfo { Present = false };
Assert(batNone.WearLevelPercent == null && batNone.HealthPercent == null, "No battery returns null wear/health");

// 2. Vietnamese Lunar Calendar exact astronomical verification (UTC+7), Tiết khí & Giờ Hoàng Đạo
var tet2024 = VietnameseLunarCalendar.FromSolar(10, 2, 2024);
Assert(tet2024.Day == 1 && tet2024.Month == 1 && tet2024.Year == 2024 && tet2024.YearCanChi == "Giáp Thìn" && !tet2024.IsLeapMonth,
    $"Tet 2024 (2024-02-10) -> {tet2024.Day}/{tet2024.Month}/{tet2024.Year} {tet2024.YearCanChi}");

var tet2025 = VietnameseLunarCalendar.FromSolar(29, 1, 2025);
Assert(tet2025.Day == 1 && tet2025.Month == 1 && tet2025.Year == 2025 && tet2025.YearCanChi == "Ất Tỵ",
    $"Tet 2025 (2025-01-29) -> {tet2025.Day}/{tet2025.Month}/{tet2025.Year} {tet2025.YearCanChi}");

var tet2026 = VietnameseLunarCalendar.FromSolar(17, 2, 2026);
Assert(tet2026.Day == 1 && tet2026.Month == 1 && tet2026.Year == 2026 && tet2026.YearCanChi == "Bính Ngọ" && tet2026.HolidayVi.Contains("Tết Nguyên Đán"),
    $"Tet 2026 (2026-02-17) -> {tet2026.Day}/{tet2026.Month}/{tet2026.Year} {tet2026.YearCanChi} ({tet2026.HolidayVi})");

var midAutumn2026 = VietnameseLunarCalendar.FromSolar(25, 9, 2026);
Assert(midAutumn2026.Day == 15 && midAutumn2026.Month == 8 && midAutumn2026.Year == 2026 && midAutumn2026.IsRam && midAutumn2026.HolidayVi.Contains("Trung Thu"),
    $"Mid-Autumn 2026 (2026-09-25) -> {midAutumn2026.Day}/{midAutumn2026.Month}/{midAutumn2026.Year} ({midAutumn2026.HolidayVi})");

var tet2027 = VietnameseLunarCalendar.FromSolar(6, 2, 2027);
Assert(tet2027.Day == 1 && tet2027.Month == 1 && tet2027.Year == 2027 && tet2027.YearCanChi == "Đinh Mùi",
    $"Tet 2027 (2027-02-06) -> {tet2027.Day}/{tet2027.Month}/{tet2027.Year} {tet2027.YearCanChi}");

// Solar Terms (Tiết khí) & Auspicious Hours (Giờ Hoàng Đạo)
var dongChi = VietnameseLunarCalendar.FromSolar(22, 12, 2026);
Assert(dongChi.SolarTermVi == "Đông chí" && dongChi.SolarTermEn == "Winter Solstice",
    $"Solar Term 2026-12-22 -> {dongChi.SolarTermVi} / {dongChi.SolarTermEn}");
Assert(dongChi.AuspiciousHoursVi.Split(',').Length == 6,
    $"Giờ Hoàng Đạo contains 6 auspicious hours: {dongChi.AuspiciousHoursVi}");

// Upcoming events countdown
var upcoming = VietnameseLunarCalendar.GetUpcomingEvents(new DateTime(2026, 2, 14), 10, true);
Assert(upcoming.Any(e => e.Name.Contains("Tết Nguyên Đán") && e.DaysRemaining == 3),
    "Event countdown from 2026-02-14 detects Tet 2026 in exactly 3 days");

// 3. Reminder formatting (including RemindDaysBefore)
var remLunar = new ReminderItem { Title = "Rằm", ScheduleType = ReminderScheduleType.LunarMonthly, Day = 15, Hour = 8, Minute = 0, RemindDaysBefore = 2 };
Assert(remLunar.FormatSchedule(true).Contains("báo trước 2 ngày"), "Lunar reminder VI format includes 2-day advance notice");
Assert(remLunar.FormatSchedule(false).Contains("2d early"), "Lunar reminder EN format includes 2-day advance notice");

// 4. ProcessMonitorService live sampling
var procMon = new ProcessMonitorService();
var procs = procMon.SampleTop(5);
Assert(procs.Count > 0 && procs.Count <= 5 && procs.All(p => !string.IsNullOrWhiteSpace(p.Name)),
    $"ProcessMonitorService returns Top {procs.Count} active processes safely");

// 5. CsvLoggerService end-to-end write & UTF-8 BOM verification
string tmpCsv = Path.Combine(Path.GetTempPath(), $"syspulse-test-{Guid.NewGuid():N}.csv");
try
{
    using (var csv = new CsvLoggerService())
    {
        csv.Start(tmpCsv);
        Assert(csv.IsLogging, "CsvLoggerService starts logging");
        var testSnap = new HardwareSnapshot
        {
            Cpu = new CpuInfo { PackageTempC = 58.5f, TotalLoadPercent = 32.1f, CurrentClockMhz = 4200f, PackagePowerW = 28.4f },
            Memory = new MemoryInfo { TotalGb=16, LoadPercent = 54.2f, UsedGb = 8.67 },
            Drives = new List<StorageDriveInfo> { new() { Name = "NVMe", TempC = 43f } },
            Battery = new BatteryInfo { Present = true, ChargePercent = 82f, DesignCapacityMwh = 50000, FullChargeCapacityMwh = 44000 }
        };
        csv.Append(testSnap);
        csv.Stop();
        Assert(!csv.IsLogging, "CsvLoggerService stops cleanly");
    }
    var csvLines = File.ReadAllLines(tmpCsv);
    Assert(csvLines.Length == 2 && csvLines[0].StartsWith("Timestamp,CPU_Temp_C") && csvLines[1].Contains("58.5") && csvLines[1].Contains("12"),
        "CsvLoggerService wrote valid header + telemetry row with battery wear");
}
finally
{
    if (File.Exists(tmpCsv)) File.Delete(tmpCsv);
}

// 6. Settings + Theme + Alerts + Multi-Monitor serialization round-trip
var settings = AppSettings.CreateDefault();
settings.Language = "en";
settings.ThemeMode = AppThemeMode.Light;
settings.EnableGlobalHotkeys = true;
settings.EnableBatteryChargeLimitAlert = true;
settings.BatteryChargeLimitPercent = 85;
settings.EnableDiskTempAlertNotification = true;
settings.DiskTempAlertC = 58f;
settings.TaskbarMonitorIndex = 2;

var restored = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings));
Assert(restored != null && !restored.IsVietnamese && restored.ThemeMode == AppThemeMode.Light &&
       restored.BatteryChargeLimitPercent == 85 && restored.DiskTempAlertC == 58f && restored.TaskbarMonitorIndex == 2,
    "Settings round-trip preserves ThemeMode, Hotkeys, ChargeLimit=85%, DiskAlert=58C, Multi-Monitor=2");

// Independent calendar tick: absent/stalled hardware cannot suppress a due reminder,
// and neither path consumes the other path's event or duplicates it.
var independentPath=Path.Combine(Path.GetTempPath(),"syspulse-schedule-"+Guid.NewGuid()+".json");
try
{
    var independent=new ReminderService(independentPath);
    var at=new DateTime(2026,5,10,14,0,0);
    independent.ReplaceAll(new[]{new ReminderItem{Id="daily",Title="Daily",Enabled=true,ScheduleType=ReminderScheduleType.SolarDaily,Hour=14,Minute=0}});
    var independentSettings=AppSettings.CreateDefault();
    independentSettings.EnableMung1RamAutoRemind=false;
    independentSettings.EnableTempAlertNotification=true;
    var hot=new HardwareSnapshot{Cpu=new CpuInfo{PackageTempC=99}};
    var hardwareOnly=independent.EvaluateHardware(at,hot,independentSettings);
    Assert(hardwareOnly.Any(r=>r.Id=="hw-cpu-temp") && hardwareOnly.All(r=>r.IsHardwareAlert),"Hardware tick does not consume calendar events");
    var calendarOnly=independent.EvaluateScheduled(at,independentSettings);
    Assert(calendarOnly.Count==1 && calendarOnly[0].Id=="daily" && !calendarOnly[0].IsHardwareAlert,
        "Calendar tick still fires without sensor data");
    Assert(independent.EvaluateScheduled(at.AddSeconds(5),independentSettings).Count==0 &&
        independent.EvaluateHardware(at,hot,independentSettings).Count==0,"Separate ticks preserve independent deduplication");
    var recovered=new ReminderService(independentPath); recovered.Load();
    Assert(recovered.EvaluateScheduled(at.AddSeconds(10),independentSettings).Count==0,"Calendar dedup survives reload");
}
finally { if(File.Exists(independentPath)) File.Delete(independentPath); }
var freshnessNow=DateTime.UtcNow;
Assert(SensorBridgeProtocol.IsFreshSample(freshnessNow.AddSeconds(-30),freshnessNow) &&
    SensorBridgeProtocol.IsFreshSample(freshnessNow.AddSeconds(2),freshnessNow) &&
    !SensorBridgeProtocol.IsFreshSample(freshnessNow.AddSeconds(-31),freshnessNow) &&
    !SensorBridgeProtocol.IsFreshSample(freshnessNow.AddSeconds(3),freshnessNow),"Sensor source timestamp rejects stale and future samples");

// Reminder editing must not re-arm a fired alert or discard a snooze.
var editPath=Path.Combine(Path.GetTempPath(),"syspulse-edit-"+Guid.NewGuid()+".json");
try
{
    var editing=new ReminderService(editPath);
    var at=new DateTime(2026,5,10,14,0,0);
    var daily=new ReminderItem{Id="edit-daily",Title="Before",Enabled=true,ScheduleType=ReminderScheduleType.SolarDaily,Hour=14,Minute=0};
    editing.AddOrUpdate(daily);
    var cfgEdit=AppSettings.CreateDefault();cfgEdit.EnableMung1RamAutoRemind=false;
    Assert(editing.EvaluateScheduled(at,cfgEdit).Any(x=>x.Id==daily.Id),"Original reminder fired");
    daily.Title="After";daily.Note="Edited note";daily.Day=17; // irrelevant for daily
    editing.AddOrUpdate(daily,requireExisting:true); // stale UI draft omitted prior trigger key
    Assert(editing.EvaluateScheduled(at.AddSeconds(5),cfgEdit).All(x=>x.Id!=daily.Id)&&editing.Items.Single().LastTriggeredKey!="",
        "Editing metadata preserves fired occurrence and ignores irrelevant calendar fields");
    editing.Snooze(daily.Id,15);var snooze=editing.Items.Single().SnoozeUntilLocal;
    daily.Note="Second edit";editing.AddOrUpdate(daily,requireExisting:true);
    Assert(snooze.HasValue&&editing.Items.Single().SnoozeUntilLocal==snooze,"Editing note preserves active snooze");
    var saved=editing.Items.Single();saved.Minute=10;editing.AddOrUpdate(saved,requireExisting:true);
    Assert(editing.Items.Single().SnoozeUntilLocal==null&&editing.Items.Single().LastTriggeredKey=="",
        "Changed effective schedule resets prior trigger and snooze state");
    var interval=new ReminderItem{Id="interval",Title="Interval",ScheduleType=ReminderScheduleType.IntervalMinutes,IntervalMinutes=45,
        LastIntervalTriggerUtc=DateTime.UtcNow.AddMinutes(-12)};
    editing.AddOrUpdate(interval);
    var oldAnchor=editing.Items.Single(x=>x.Id=="interval").LastIntervalTriggerUtc;
    var draft=interval.Copy();draft.LastIntervalTriggerUtc=null;draft.Hour=19;draft.Title="Renamed";
    editing.AddOrUpdate(draft,requireExisting:true);
    Assert(editing.Items.Single(x=>x.Id=="interval").LastIntervalTriggerUtc==oldAnchor,"Interval title edit preserves timer anchor");
    draft.IntervalMinutes=30;editing.AddOrUpdate(draft,requireExisting:true);
    Assert(editing.Items.Single(x=>x.Id=="interval").LastIntervalTriggerUtc==null,"Interval duration change starts new timing anchor");
    editing.Delete(draft.Id);bool rejected=false;try{editing.AddOrUpdate(draft,requireExisting:true);}catch(InvalidOperationException){rejected=true;}
    Assert(rejected&&editing.Items.All(x=>x.Id!=draft.Id),"Deleted reminder cannot be resurrected by stale edit");
    var reloaded=new ReminderService(editPath);reloaded.Load();
    Assert(reloaded.Items.Count==1&&reloaded.Items[0].Minute==10&&reloaded.Items[0].LastTriggeredKey=="","Reminder edit state durable after reload");
}
finally { if(File.Exists(editPath))File.Delete(editPath); }

// 7. ReminderService end-to-end verification (Round 3 audit fixes)
string tmpRem = Path.Combine(Path.GetTempPath(), $"syspulse-rem-{Guid.NewGuid():N}.json");
try
{
    var remSvc = new ReminderService(tmpRem);
    remSvc.Load();
    Assert(remSvc.Items.Count == 2, "ReminderService seeds default Mùng 1 & Rằm reminders");

    var cfg = AppSettings.CreateDefault();
    cfg.EnableMung1RamAutoRemind = true;
    var emptySnap = new HardwareSnapshot();

    // 7a. On Tet 2026 (2026-02-17 = 1/1 Lunar) at 08:05, custom Mùng 1 fires ONCE and auto-lunar does NOT duplicate it
    var dueTet = remSvc.EvaluateDue(new DateTime(2026, 2, 17, 8, 5, 0), emptySnap, cfg);
    Assert(dueTet.Count == 1 && dueTet[0].Id != "auto-lunar",
        $"Mùng 1 deduplication: fired {dueTet.Count} reminder (no duplicate auto-lunar)");

    // 7b. If user deletes custom Mùng 1/Rằm, auto-lunar fallback fires on Mid-Autumn 2026 (2026-09-25 = 15/8 Lunar)
    remSvc.ReplaceAll(Array.Empty<ReminderItem>());
    var dueAutoRam = remSvc.EvaluateDue(new DateTime(2026, 9, 25, 9, 0, 0), emptySnap, cfg);
    Assert(dueAutoRam.Count == 1 && dueAutoRam[0].Id == "auto-lunar",
        "Auto-lunar fallback fires on Rằm when no custom LunarMonthly Day 15 reminder exists");

    // 7c. RemindDaysBefore early notice fires 1 day before Tet 2026 (2026-02-16 08:02)
    remSvc.ReplaceAll(new[]
    {
        new ReminderItem
        {
            Title = "Cúng Mùng 1",
            ScheduleType = ReminderScheduleType.LunarMonthly,
            Day = 1,
            Hour = 8,
            Minute = 0,
            RemindDaysBefore = 1,
            Enabled = true
        }
    });
    var dueEarly = remSvc.EvaluateDue(new DateTime(2026, 2, 16, 8, 2, 0), emptySnap, cfg);
    Assert(dueEarly.Count == 1 && dueEarly[0].Title.Contains("Sắp tới - còn 1 ngày"),
        $"Advance notice fires 1 day early: '{dueEarly.FirstOrDefault()?.Title}'");

    // 7d. Fahrenheit hardware alert threshold formatting (CPU & Disk)
    var cfgF = AppSettings.CreateDefault();
    cfgF.UseFahrenheit = true;
    cfgF.Language = "en";
    cfgF.EnableMung1RamAutoRemind = false;
    cfgF.TempCriticalC = 85f;
    cfgF.DiskTempAlertC = 55f;
    cfgF.EnableTempAlertNotification = true;
    cfgF.EnableDiskTempAlertNotification = true;
    var hotSnap = new HardwareSnapshot
    {
        Cpu = new CpuInfo { PackageTempC = 90f },
        Drives = new List<StorageDriveInfo> { new() { Name = "Samsung 990 Pro", TempC = 60f } }
    };
    var hotSvc = new ReminderService(tmpRem);
    var hotAlerts = hotSvc.EvaluateDue(new DateTime(2026, 5, 10, 14, 0, 0), hotSnap, cfgF);
    var cpuAlert = hotAlerts.FirstOrDefault(a => a.Id == "hw-cpu-temp");
    var diskAlert = hotAlerts.FirstOrDefault(a => a.Id == "hw-disk-temp");
    Assert(cpuAlert != null && cpuAlert.Message.Contains("185°F") && !cpuAlert.Message.Contains("°C"),
        $"CPU alert uses Fahrenheit threshold (185°F): '{cpuAlert?.Message}'");
    Assert(diskAlert != null && diskAlert.Message.Contains("131°F") && !diskAlert.Message.Contains("°C"),
        $"Disk alert uses Fahrenheit threshold (131°F): '{diskAlert?.Message}'");

    // 7e. Battery Charge Limit Anti-Wear alert ignores BIOS-capped plugged-in (not charging), fires when actively charging
    var cfgBat = AppSettings.CreateDefault();
    cfgBat.EnableMung1RamAutoRemind = false;
    cfgBat.EnableBatteryChargeLimitAlert = true;
    cfgBat.BatteryChargeLimitPercent = 80;
    cfgBat.EnableLowBatteryAlert = true;

    var biosCappedSnap = new HardwareSnapshot
    {
        Battery = new BatteryInfo
        {
            Present = true,
            AcStateKnown = true, ChargeStateKnown = true, IsPluggedIn = true,
            IsCharging = false,
            ChargeDischargeRateW = 5f,
            ChargePercent = 87f,
            DesignCapacityMwh = 50000,
            FullChargeCapacityMwh = 46000
        }
    };
    var batSvc = new ReminderService(tmpRem);
    var biosAlerts = batSvc.EvaluateDue(new DateTime(2026, 5, 10, 14, 0, 0), biosCappedSnap, cfgBat);
    Assert(!biosAlerts.Any(a => a.Id == "hw-bat-limit"),
        "Known AC not charging at 87%, despite stale positive rate, does NOT trigger charge-limit alert");

    var unknownBatAlerts = batSvc.EvaluateDue(new DateTime(2026,5,10,14,0,0), new HardwareSnapshot { Battery = new BatteryInfo { Present=true, ChargePercent=18 } },cfgBat);
    Assert(!unknownBatAlerts.Any(a=>a.Id=="hw-low-bat" || a.Id=="hw-bat-limit"),"Unknown AC status cannot trigger low-battery or charging advisory");
    var chargingSnap = new HardwareSnapshot
    {
        Battery = new BatteryInfo
        {
            Present = true,
            AcStateKnown = true, ChargeStateKnown = true, IsPluggedIn = true,
            IsCharging = true,
            ChargeDischargeRateW = 28.5f,
            ChargePercent = 82f,
            DesignCapacityMwh = 50000,
            FullChargeCapacityMwh = 46000
        }
    };
    var chargingAlerts = batSvc.EvaluateDue(new DateTime(2026, 5, 10, 14, 1, 0), chargingSnap, cfgBat);
    Assert(chargingAlerts.Any(a => a.Id == "hw-bat-limit" && !a.Title.Contains("rút sạc") && !a.Message.Contains("gấp đôi")),
        "Active charging at 82% (>= 80%) triggers anti-wear charge-limit alert");

    // 7f. Low battery alert triggers on battery <= 20%
    var lowBatSnap = new HardwareSnapshot
    {
        Battery = new BatteryInfo
        {
            Present = true,
            AcStateKnown = true, ChargeStateKnown = true, IsPluggedIn = false,
            IsCharging = false,
            ChargePercent = 18f,
            DesignCapacityMwh = 50000,
            FullChargeCapacityMwh = 45000
        }
    };
    var lowBatAlerts = batSvc.EvaluateDue(new DateTime(2026, 5, 10, 14, 2, 0), lowBatSnap, cfgBat);
    Assert(lowBatAlerts.Any(a => a.Id == "hw-low-bat"),
        "Unplugged battery at 18% triggers low battery alert");
}
finally
{
    if (File.Exists(tmpRem)) File.Delete(tmpRem);
}

// 8. DiagnosticsService (PC & Laptop Diagnostics)
var ramRes = await DiagnosticsService.RunRamTestAsync(16, null, CancellationToken.None);
Assert(ramRes.Passed && ramRes.ErrorCount == 0 && ramRes.WriteGbPerSec > 0 && ramRes.CopyGbPerSec > 0,
    $"RAM pattern & bandwidth test (16 MB) PASSED: Write {ramRes.WriteGbPerSec:0.0} GB/s, Copy {ramRes.CopyGbPerSec:0.0} GB/s");

var diskRes = await DiagnosticsService.RunDiskBenchmarkAsync(Path.GetTempPath(), 32, () => 40f, null, CancellationToken.None);
Assert(diskRes.SeqWriteMbPerSec > 0 && diskRes.SeqReadMbPerSec > 0 && diskRes.Rand4KReadIops > 0,
    $"Disk benchmark (32 MB) PASSED: SeqR {diskRes.SeqReadMbPerSec:0.0} MB/s, SeqW {diskRes.SeqWriteMbPerSec:0.0} MB/s, 4K {diskRes.Rand4KReadIops:N0} IOPS");

byte[] leftWav = DiagnosticsService.GenerateStereoToneWav(440, 0.25, leftChannel: true, rightChannel: false);
byte[] rightWav = DiagnosticsService.GenerateStereoToneWav(523.25, 0.25, leftChannel: false, rightChannel: true);
Assert(leftWav.Length > 44 && leftWav[0] == 'R' && leftWav[1] == 'I' && leftWav[2] == 'F' && leftWav[3] == 'F',
    $"Stereo WAV generator produces valid RIFF PCM audio ({leftWav.Length} bytes)");
// Verify channel isolation at sample #1000 (offset 44 + 1000*4): Left has L!=0, R==0; Right has L==0, R!=0
short leftL = BitConverter.ToInt16(leftWav, 44 + 1000 * 4);
short leftR = BitConverter.ToInt16(leftWav, 44 + 1000 * 4 + 2);
short rightL = BitConverter.ToInt16(rightWav, 44 + 1000 * 4);
short rightR = BitConverter.ToInt16(rightWav, 44 + 1000 * 4 + 2);
Assert(leftL != 0 && leftR == 0 && rightL == 0 && rightR != 0,
    "Stereo WAV strictly isolates Left-only and Right-only speaker channels");

string sampleWevtXml = """
<Event><System><Provider Name='Microsoft-Windows-Kernel-Power'/><EventID>41</EventID><TimeCreated SystemTime='2026-12-20T10:15:00Z'/></System></Event>
<Event><System><Provider Name='BugCheck'/><EventID>1001</EventID><TimeCreated SystemTime='2026-12-22T09:00:00Z'/></System></Event>
<Event><System><Provider Name='Microsoft-Windows-WHEA-Logger'/><EventID>19</EventID><TimeCreated SystemTime='2026-12-25T14:30:00Z'/></System></Event>
""";
var parsedErrors = DiagnosticsService.ParseWevtutilXml(sampleWevtXml);
Assert(parsedErrors.Count == 3 && parsedErrors.Any(e => e.Category.Contains("BSOD")) && parsedErrors.Any(e => e.Source.Contains("WHEA")),
    $"Windows Event Log XML parser extracted {parsedErrors.Count} hardware/BSOD entries");

var healthySnap = new HardwareSnapshot
{
    Cpu = new CpuInfo { PackageTempC = 48f, TotalLoadPercent = 18f },
    Memory = new MemoryInfo { TotalGb = 16, UsedGb = 6, LoadPercent = 37.5f },
    Drives = new List<StorageDriveInfo> { new() { Name = "NVMe", TempC = 39f, RemainingLifePercent = 98f, HealthStatus = "Healthy" } },
    Battery = new BatteryInfo { Present = true, DesignCapacityMwh = 50000, FullChargeCapacityMwh = 47000 }
};
var healthyReport = DiagnosticsService.EvaluateSystemHealth(healthySnap, Array.Empty<SystemErrorEntry>(), true);
Assert(healthyReport.Score >= 95 && healthyReport.Grade == "A+",
    $"Healthy system scored {healthyReport.Score}/100 ({healthyReport.Grade})");

var sickSnap = new HardwareSnapshot
{
    Cpu = new CpuInfo { PackageTempC = 92f },
    Memory = new MemoryInfo { TotalGb = 8, UsedGb = 7.6, LoadPercent = 95f },
    Drives = new List<StorageDriveInfo> { new() { Name = "Old SSD", TempC = 62f, RemainingLifePercent = 10f, HealthStatus = "Warning" } },
    Battery = new BatteryInfo { Present = true, DesignCapacityMwh = 50000, FullChargeCapacityMwh = 24000 }
};
var sickReport = DiagnosticsService.EvaluateSystemHealth(sickSnap, parsedErrors, true);
Assert(sickReport.Score < 50 && sickReport.Items.Count(i => i.Status == "Critical") >= 3,
    $"Degraded system accurately flagged: {sickReport.Score}/100 ({sickReport.Grade})");

int tick = 0;
var throtRes = await DiagnosticsService.RunCpuStressAsync(
    threadCount: 1,
    durationSec: 5,
    getCpuTelemetry: () =>
    {
        tick++;
        return tick switch
        {
            1 => (72f, 4400f, 35f),
            2 => (88f, 3200f, 28f), // >15% drop at >=85C => Thermal Throttling!
            _ => (94f, 2900f, 25f)  // >=90C => Overheat Safety Cutoff!
        };
    },
    overheatCutoffC: 90f,
    progress: null,
    CancellationToken.None);
Assert(!throtRes.Completed && throtRes.ThermalThrottlingDetected && throtRes.OverheatStopped && throtRes.PeakClockMhz == 4400f && throtRes.PeakTempC == 94f,
    $"CPU Stress Test detects Thermal Throttling & triggers Overheat Safety Cutoff ({throtRes.PeakTempC}°C, Max {throtRes.PeakClockMhz} MHz)");

// 9. SoftwareCatalogService (85 curated apps & hardened winget parser)
var catalog = SoftwareCatalogService.Catalog;
int uniqueIds = catalog.Select(p => p.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count();
Assert(catalog.Count >= 85 && uniqueIds == catalog.Count,
    $"SoftwareCatalogService provides {catalog.Count} unique verified winget apps across {SoftwareCatalogService.Categories.Count - 1} categories");
Assert(catalog.All(p => !string.IsNullOrWhiteSpace(p.Name) && !string.IsNullOrWhiteSpace(p.Id) && !string.IsNullOrWhiteSpace(p.DescriptionVi) && !string.IsNullOrWhiteSpace(p.DescriptionEn)),
    "All curated apps have valid Winget ID + bilingual VI/EN descriptions");
Assert(SoftwareCatalogService.Filter("office", "PDF").Count() >= 2 && SoftwareCatalogService.Filter("chat", "Zalo").Any(),
    "SoftwareCatalogService category + keyword filter works accurately");
Assert(catalog.Count(p => p.RecommendedOffice) >= 6 && catalog.Count(p => p.RecommendedFreshWin) >= 10 && catalog.Count(p => p.RecommendedTech) >= 10 && catalog.Count(p => p.RecommendedDev) >= 6,
    "All 4 One-Click Software Presets (Office / Fresh Win / PC Tech / Dev) populated");

string sampleWingetUpgrade = """
Name                        Id                         Version    Available  Source
-----------------------------------------------------------------------------------
Google Chrome               Google.Chrome              131.0.1    132.0.0    winget
Microsoft Visual Studio Co… Microsoft.VisualStudioCode 1.95.0     1.96.2     winget
2 upgrades available.
""";
var parsedUpgrades = SoftwareCatalogService.ParseWingetTable(sampleWingetUpgrade, hasAvailableColumn: true);
Assert(parsedUpgrades.Count == 2 && parsedUpgrades[0].Id == "Google.Chrome" && parsedUpgrades[1].Id == "Microsoft.VisualStudioCode" && parsedUpgrades[1].AvailableVersion == "1.96.2",
    $"Winget table parser handles both normal and single-space truncated long names ({parsedUpgrades.Count} apps)");

// 10. Round 4 Audit Verifications: Fahrenheit Health Check & Cross-Drive Benchmark Integrity
var healthF = DiagnosticsService.EvaluateSystemHealth(
    new HardwareSnapshot
    {
        Cpu = new CpuInfo { PackageTempC = 90f },
        Drives = new List<StorageDriveInfo> { new() { Name = "SSD", TempC = 60f, RemainingLifePercent = 95f, HealthStatus = "Healthy" } }
    },
    Array.Empty<SystemErrorEntry>(),
    vi: false,
    useFahrenheit: true);
var cpuHealthItem = healthF.Items.FirstOrDefault(i => i.Component == "CPU");
var diskHealthItem = healthF.Items.FirstOrDefault(i => i.Component == "Storage");
Assert(cpuHealthItem != null && cpuHealthItem.Detail.Contains("194°F") && !cpuHealthItem.Detail.Contains("°C"),
    $"Health Check CPU alert formats in Fahrenheit (194°F): '{cpuHealthItem?.Detail}'");
Assert(diskHealthItem != null && diskHealthItem.Detail.Contains("140°F") && !diskHealthItem.Detail.Contains("°C"),
    $"Health Check Storage alert formats in Fahrenheit (140°F): '{diskHealthItem?.Detail}'");

bool rejectedFakeDrive = false;
try
{
    await DiagnosticsService.RunDiskBenchmarkAsync("/nonexistent-readonly-drive-z", 32, () => null, null, CancellationToken.None);
}
catch (Exception)
{
    rejectedFakeDrive = true;
}
Assert(rejectedFakeDrive, "Disk benchmark rejects non-writable target path instead of silently benchmarking Temp drive");

// 11. Round 5 Audit Verifications: Atomic Save, Thread-Safe Cooldowns & Lunar Leap Month Accuracy
string atomicRemPath = Path.Combine(Path.GetTempPath(), $"syspulse_atomic_{Guid.NewGuid():N}.json");
try
{
    var remAtomic = new ReminderService(atomicRemPath);
    remAtomic.Load();
    remAtomic.AddOrUpdate(new ReminderItem { Id = "atomic-1", Title = "Atomic Test", ScheduleType = ReminderScheduleType.SolarDaily, Hour = 9, Minute = 30 });
    bool noStrayTmp = !File.Exists(atomicRemPath + ".tmp") && File.Exists(atomicRemPath);
    var remReload = new ReminderService(atomicRemPath);
    remReload.Load();
    Assert(noStrayTmp && remReload.Items.Any(i => i.Id == "atomic-1" && i.Title == "Atomic Test"),
        "ReminderService atomic save writes cleanly with zero stray .tmp files and survives reload");

    // Concurrent EvaluateDue calls must fire CPU overheat alert exactly once (thread-safe cooldown lock)
    var hotSnap = new HardwareSnapshot { Cpu = new CpuInfo { PackageTempC = 95f } };
    var alertSettings = new AppSettings { EnableTempAlertNotification = true, TempCriticalC = 88f, EnableMung1RamAutoRemind = false };
    var concurrentTasks = Enumerable.Range(0, 8)
        .Select(_ => Task.Run(() => remAtomic.EvaluateDue(new DateTime(2026, 3, 10, 14, 0, 0), hotSnap, alertSettings)))
        .ToArray();
    var allTriggered = (await Task.WhenAll(concurrentTasks)).SelectMany(x => x).Where(t => t.Id == "hw-cpu-temp").ToList();
    Assert(allTriggered.Count == 1, $"Concurrent EvaluateDue (8 threads) triggers CPU overheat alert exactly once ({allTriggered.Count})");
}
finally
{
    try { File.Delete(atomicRemPath); } catch { }
    try { File.Delete(atomicRemPath + ".tmp"); } catch { }
}

var leap2025Regular = VietnameseLunarCalendar.FromSolar(new DateTime(2025, 6, 25)); // 1/6/2025
var leap2025Leap = VietnameseLunarCalendar.FromSolar(new DateTime(2025, 7, 25));    // 1/6N/2025 (Tháng 6 nhuận)
Assert(leap2025Regular.Day == 1 && leap2025Regular.Month == 6 && !leap2025Regular.IsLeapMonth
    && leap2025Leap.Day == 1 && leap2025Leap.Month == 6 && leap2025Leap.IsLeapMonth,
    $"Vietnamese Lunar Calendar distinguishes 2025 regular vs leap Month 6 ({leap2025Regular.ShortLabel(true)} vs {leap2025Leap.ShortLabel(true)})");

var yearlyLunarRem = new ReminderItem { ScheduleType = ReminderScheduleType.LunarYearly, Day = 1, Month = 6, Enabled = true };
var remLeapCheck = new ReminderService();
Assert(remLeapCheck.MatchesDate(yearlyLunarRem, new DateTime(2025, 6, 25), leap2025Regular)
    && !remLeapCheck.MatchesDate(yearlyLunarRem, new DateTime(2025, 7, 25), leap2025Leap),
    "LunarYearly reminder triggers on regular Month 6 and skips leap Month 6N");

// 12. Round 6 Audit Verifications: Redesigned Multi-Size ICO & PNG Assets + Relative-Capacity Battery Fallback
string icoPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "SysPulseMonitor", "Resources", "app.ico"));
string pngPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "SysPulseMonitor", "Resources", "logo.png"));
byte[] icoBytes = File.ReadAllBytes(icoPath);
byte[] pngBytes = File.ReadAllBytes(pngPath);
int icoImageCount = icoBytes.Length >= 6 ? BitConverter.ToUInt16(icoBytes, 4) : 0;
bool validIco = icoBytes.Length > 10000 && icoBytes[0] == 0 && icoBytes[1] == 0 && icoBytes[2] == 1 && icoBytes[3] == 0 && icoImageCount >= 7;
bool validPng = pngBytes.Length > 10000 && pngBytes[0] == 0x89 && pngBytes[1] == 0x50 && pngBytes[2] == 0x4E && pngBytes[3] == 0x47;
Assert(validIco && validPng, $"Redesigned app.ico ({icoImageCount} resolutions, {icoBytes.Length / 1024} KB) and logo.png ({pngBytes.Length / 1024} KB) are valid");

var relBat = new BatteryInfo { Present = true, DesignCapacityMwh = null, FullChargeCapacityMwh = null, ExplicitWearLevelPercent = 18.4 };
Assert(relBat.WearLevelPercent.HasValue && Math.Abs(relBat.WearLevelPercent.Value - 18.4) < 0.01 && Math.Abs(relBat.HealthPercent!.Value - 81.6) < 0.01,
    "Relative-capacity battery preserves ExplicitWearLevelPercent (18.4% wear / 81.6% health)");

// 13. Pulse Virtual Assistant NLU, Direct Actions & Proactive Sentinel Alerts (v1.2.0)
var jarvis = new JarvisAssistantService();
var jSettingsVi = new AppSettings { Language = "vi", TempWarningC = 75f, TempCriticalC = 88f, DiskTempAlertC = 60f, JarvisProactiveAlerts = true };
var jSettingsEn = new AppSettings { Language = "en", TempWarningC = 75f, TempCriticalC = 88f, DiskTempAlertC = 60f, JarvisProactiveAlerts = true };
var jSnapHot = new HardwareSnapshot
{
    Cpu = new CpuInfo { Name = "Intel Core i7-13700H", PackageTempC = 93f, TotalLoadPercent = 82f, CurrentClockMhz = 4200f },
    Memory = new MemoryInfo { TotalGb = 16.0, UsedGb = 15.1, AvailableGb = 0.9, LoadPercent = 94.4f },
    Drives = new List<StorageDriveInfo> { new() { Name = "Samsung 990 Pro", MediaType = "NVMe SSD", TempC = 64f, RemainingLifePercent = 96f, HealthStatus = "Healthy" } },
    Partitions = new List<DiskPartitionInfo> { new() { DriveLetter = "C:\\", FileSystem = "NTFS", TotalGb = 500, FreeGb = 5.2 } },
    Battery = new BatteryInfo { Present = true, AcStateKnown = true, ChargeStateKnown = true, IsPluggedIn = true, IsCharging = true, ChargePercent = 84f, ChargeDischargeRateW = 28f, DesignCapacityMwh = 60000, FullChargeCapacityMwh = 36000 },
    TopProcesses = new List<TopProcessInfo> { new() { Pid = 4242, Name = "blender.exe", CpuPercent = 68.5f, MemoryMb = 6400 } },
    TopMemoryProcesses = new List<TopProcessInfo> { new() { Pid = 4242, Name = "blender.exe", CpuPercent = 68.5f, MemoryMb = 6400 } }
};

var jRespTemp = jarvis.ProcessQuery("nhiet do may nong qua", jSnapHot, jSettingsVi, Array.Empty<ReminderItem>());
Assert(jRespTemp.Text.Contains("93°C") && jRespTemp.Text.Contains("blender.exe") && jRespTemp.Severity == JarvisSeverity.Critical && !string.IsNullOrWhiteSpace(jRespTemp.SpokenTextVi),
    "Pulse diacritic-free VI thermal query diagnoses 93°C + names blender.exe + speaks guidance");

var jRespLag = jarvis.ProcessQuery("why is pc slow", jSnapHot, jSettingsEn, Array.Empty<ReminderItem>());
Assert(jRespLag.Text.Contains("blender.exe") && jRespLag.Text.Contains("94.4%"),
    "Pulse EN lag query identifies top resource-hungry process (blender.exe) & 94.4% RAM");

var jRespAct1 = jarvis.ProcessQuery("test man hinh", jSnapHot, jSettingsVi, Array.Empty<ReminderItem>());
var jRespAct2 = jarvis.ProcessQuery("cai phan mem", jSnapHot, jSettingsVi, Array.Empty<ReminderItem>());
var jRespAct3 = jarvis.ProcessQuery("tat tieng", jSnapHot, jSettingsVi, Array.Empty<ReminderItem>());
Assert(jRespAct1.DirectAction == JarvisActionType.RunDeadPixelTest
    && jRespAct2.DirectAction == JarvisActionType.OpenTab && jRespAct2.DirectTabIndex == 7
    && jRespAct3.DirectAction == JarvisActionType.SetVoiceOff,
    "Pulse direct commands map cleanly to DeadPixelTest, App Manager Tab 7, and Mute");

var jRespLunar = jarvis.ProcessQuery("am lich hom nay", jSnapHot, jSettingsVi, Array.Empty<ReminderItem>());
Assert(jRespLunar.Text.Contains("Can Chi") && jRespLunar.Text.Contains("Giờ Hoàng Đạo"),
    "Pulse lunar query returns Can Chi & Giờ Hoàng Đạo");

var t0 = new DateTime(2026, 12, 31, 10, 0, 0, DateTimeKind.Utc);
var sentinel1 = jarvis.EvaluateProactiveAlerts(jSnapHot, jSettingsVi, t0);
Assert(sentinel1.Any(a => a.Key == "cpu-crit" && a.Message.Contains("blender.exe"))
    && sentinel1.Any(a => a.Key == "disk-crit")
    && sentinel1.Any(a => a.Key == "ram-high" && a.Message.Contains("blender.exe"))
    && sentinel1.Any(a => a.Key == "disk-space")
    && sentinel1.Any(a => a.Key == "bat-limit")
    && sentinel1.Any(a => a.Key == "bat-wear"),
    $"Pulse Sentinel fires all 6 proactive hardware alerts with culprit process ({sentinel1.Count} alerts)");

var sentinel2 = jarvis.EvaluateProactiveAlerts(jSnapHot, jSettingsVi, t0.AddSeconds(30));
Assert(sentinel2.Count == 0, "Pulse Sentinel respects cooldowns (0 duplicate alerts within 30s)");

var coolSnap = new HardwareSnapshot
{
    Cpu = new CpuInfo { PackageTempC = 46f },
    Memory = new MemoryInfo { TotalGb = 16, UsedGb = 6, LoadPercent = 37.5f }
};
var warmSnap = new HardwareSnapshot
{
    Cpu = new CpuInfo { PackageTempC = 79f },
    Memory = new MemoryInfo { TotalGb = 16, UsedGb = 6, LoadPercent = 37.5f }
};
Assert(jarvis.ComputeOrbSeverity(coolSnap, jSettingsVi) == JarvisSeverity.Nominal
    && jarvis.ComputeOrbSeverity(warmSnap, jSettingsVi) == JarvisSeverity.Warning
    && jarvis.ComputeOrbSeverity(jSnapHot, jSettingsVi) == JarvisSeverity.Critical,
    "Pulse Pulse Orb severity accurately transitions Nominal -> Warning -> Critical");

var jGreeting = jarvis.BuildStartupGreeting(coolSnap, jSettingsVi);
Assert(jGreeting.Text.Contains("Pulse") && jGreeting.Actions.Count >= 4 && !string.IsNullOrWhiteSpace(jGreeting.SpokenTextEn),
    "Pulse startup greeting builds bilingual voice scripts and quick action chips");

// 61. WinForms startup crash regression guard: CreateParams runs inside Control..ctor() BEFORE derived fields initialize
var uiDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "SysPulseMonitor", "UI"));
var createParamsViolations = new List<string>();
foreach (var csFile in Directory.GetFiles(uiDir, "*.cs"))
{
    var content = File.ReadAllText(csFile);
    int idx = content.IndexOf("override CreateParams CreateParams", StringComparison.Ordinal);
    if (idx < 0) continue;
    int endIdx = Math.Min(content.Length, idx + 500);
    string snippet = content[idx..endIdx];
    int closeIdx = snippet.IndexOf("return cp;", StringComparison.Ordinal);
    if (closeIdx > 0) snippet = snippet[..closeIdx];
    if (snippet.Contains("_settings.", StringComparison.Ordinal))
        createParamsViolations.Add(Path.GetFileName(csFile));
}
Assert(createParamsViolations.Count == 0,
    $"All WinForms CreateParams overrides are null-safe during Control..ctor() (violations: {createParamsViolations.Count})");

// 62. Liquid Glass theme modes round-trip cleanly via JSON & SettingsService validates ThemeMode enum
var lgJson = JsonSerializer.Serialize(new AppSettings { ThemeMode = AppThemeMode.LiquidGlass });
var lgRoundTrip = JsonSerializer.Deserialize<AppSettings>(lgJson);
var lgDarkJson = JsonSerializer.Serialize(new AppSettings { ThemeMode = AppThemeMode.LiquidGlassDark });
var lgDarkRoundTrip = JsonSerializer.Deserialize<AppSettings>(lgDarkJson);
var settingsSvcSrc = File.ReadAllText(Path.GetFullPath(Path.Combine(uiDir, "..", "Services", "SettingsService.cs")));
Assert(lgRoundTrip?.ThemeMode == AppThemeMode.LiquidGlass
    && lgDarkRoundTrip?.ThemeMode == AppThemeMode.LiquidGlassDark
    && settingsSvcSrc.Contains("Enum.IsDefined(typeof(AppThemeMode)", StringComparison.Ordinal),
    "LiquidGlass / LiquidGlassDark settings round-trip cleanly and SettingsService validates ThemeMode enum");

// 63. Pulse NLU handles iPhone Liquid Glass Light & Dark commands
var jGlassLight = jarvis.ProcessQuery("bat giao dien liquid glass nhu iphone", coolSnap, jSettingsVi, Array.Empty<ReminderItem>());
var jGlassDark = jarvis.ProcessQuery("chuyen sang liquid glass toi", coolSnap, jSettingsVi, Array.Empty<ReminderItem>());
Assert(jGlassLight.DirectAction == JarvisActionType.SetLiquidGlass
    && jGlassDark.DirectAction == JarvisActionType.SetLiquidGlassDark,
    "Pulse NLU routes Vietnamese Liquid Glass Light & Dark commands accurately");

// 64. Overlay OnPaint null/size safety guard across FloatingOverlayForm, TaskbarOverlayForm, ReminderToastForm
var paintFiles = new[] { "FloatingOverlayForm.cs", "TaskbarOverlayForm.cs", "ReminderToastForm.cs" };
bool allOverlaysGuarded = paintFiles.All(f =>
{
    var txt = File.ReadAllText(Path.Combine(uiDir, f));
    int pIdx = txt.IndexOf("override void OnPaint(", StringComparison.Ordinal);
    if (pIdx < 0) return false;
    string head = txt[pIdx..Math.Min(txt.Length, pIdx + 180)];
    return head.Contains("== null", StringComparison.Ordinal) && head.Contains("Width < 4", StringComparison.Ordinal);
});
Assert(allOverlaysGuarded, "All overlay OnPaint overrides guard null state and zero-size bounds");

// 65. Zero-lag theme switch guard: MainForm.ApplyCurrentTheme uses WM_SETREDRAW freeze and ZERO RebuildUi() calls
var mainFormSrc = File.ReadAllText(Path.Combine(uiDir, "MainForm.cs"));
int actIdx = mainFormSrc.IndexOf("public void ApplyCurrentTheme()", StringComparison.Ordinal);
int actEnd = mainFormSrc.IndexOf("public void RefreshLanguage()", actIdx, StringComparison.Ordinal);
string applyThemeBody = mainFormSrc[actIdx..actEnd];
Assert(applyThemeBody.Contains("BeginRedrawFreeze", StringComparison.Ordinal)
    && applyThemeBody.Contains("EndRedrawFreeze", StringComparison.Ordinal)
    && !applyThemeBody.Contains("RebuildUi()", StringComparison.Ordinal),
    "MainForm.ApplyCurrentTheme uses atomic WM_SETREDRAW freeze and zero RebuildUi() calls (instant theme switching)");

// 66. Scrollable tab visibility & layout guard (DiagnosticsPanel & SettingsPanel)
var diagSrc = File.ReadAllText(Path.Combine(uiDir, "DiagnosticsPanel.cs"));
var setSrc = File.ReadAllText(Path.Combine(uiDir, "SettingsPanel.cs"));
var themeSrc = File.ReadAllText(Path.Combine(uiDir, "ThemePalette.cs"));
Assert(!diagSrc.Contains("ApplyBackdropPaint(this)", StringComparison.Ordinal)
    && !setSrc.Contains("ApplyBackdropPaint(this)", StringComparison.Ordinal)
    && diagSrc.Contains("VisibleChanged +=", StringComparison.Ordinal)
    && setSrc.Contains("VisibleChanged +=", StringComparison.Ordinal)
    && diagSrc.Contains("AutoSizeMode.GrowAndShrink", StringComparison.Ordinal)
    && setSrc.Contains("AutoSizeMode.GrowAndShrink", StringComparison.Ordinal)
    && themeSrc.Contains("BackColor.A == 255", StringComparison.Ordinal),
    "Scrollable DiagnosticsPanel & SettingsPanel use deterministic GrowAndShrink layout + opaque card clear + VisibleChanged relayout");

// 67. Pulse dedicated Vietnamese/English/Auto language selector & NLU commands
var jLangViOnEnApp = new AppSettings { Language = "en", JarvisVoiceLanguage = "vi" };
var jLangEnOnViApp = new AppSettings { Language = "vi", JarvisVoiceLanguage = "en" };
var jLangAutoEn = new AppSettings { Language = "en", JarvisVoiceLanguage = "auto" };
var jLangAutoVi = new AppSettings { Language = "vi", JarvisVoiceLanguage = "auto" };
var jRespViOnEn = jarvis.BuildStartupGreeting(coolSnap, jLangViOnEnApp);
var workerSnap = new HardwareSnapshot { IsAdministrator = true, Cpu = new CpuInfo { Name="Fixture CPU", PackageTempC=58, PawnIoInstalled=true },
    Fans = new List<FanInfo> { new() { Name="Stopped fan", Rpm=0 } } };
var wireBytes=SensorBridgeProtocol.Encode(workerSnap);
using(var frame=new MemoryStream())
{
    SensorBridgeProtocol.WriteFrameAsync(frame,wireBytes,CancellationToken.None).GetAwaiter().GetResult();
    frame.Position=0;
    var roundtrip=SensorBridgeProtocol.Decode(SensorBridgeProtocol.ReadFrameAsync(frame,SensorBridgeProtocol.MaxFrame,CancellationToken.None).GetAwaiter().GetResult());
    Assert(roundtrip.IsAdministrator && !roundtrip.SensorWorkerActive && roundtrip.Cpu.PackageTempC==58 && roundtrip.PrimaryFanRpm==0,
        "Read-only sensor worker protocol roundtrip preserves real values and zero RPM");
}
using(var invalidFrame=new MemoryStream(new byte[]{255,255,255,127}))
{
    bool rejected=false;
    try { SensorBridgeProtocol.ReadFrameAsync(invalidFrame,SensorBridgeProtocol.MaxFrame,CancellationToken.None).GetAwaiter().GetResult(); }
    catch(InvalidDataException){rejected=true;}
    Assert(rejected,"Sensor worker frame has strict bounded length");
}
using(var truncated=new MemoryStream(new byte[]{5,0,0,0,1,2}))
{
    bool rejected=false;
    try { SensorBridgeProtocol.ReadFrameAsync(truncated,64,CancellationToken.None).GetAwaiter().GetResult(); }
    catch(EndOfStreamException){rejected=true;}
    Assert(rejected,"Truncated sensor worker frame fails closed");
}
Assert(new HardwareSnapshot{IsAdministrator=false, SensorWorkerActive=true}.SensorAccessElevated, "Worker privilege separate from UI Admin");
var partialThermal = jarvis.ProcessQuery("Nhiệt độ máy", new HardwareSnapshot { Cpu=new CpuInfo { PackageTempC=58 } }, jSettingsVi, Array.Empty<ReminderItem>());
Assert(partialThermal.Text.Contains("Chưa đủ dữ liệu") && partialThermal.Text.Contains("Quạt: chưa đọc được RPM") && !partialThermal.Text.Contains("toàn máy đang mát"), "Missing hardware readings cannot certify overall thermal health");
var jMixedQuery = jarvis.ProcessQuery("Kiểm tra nhiệt độ CPU, quạt tản nhiệt\r\nTiếng Việt có dấu: Ắ Ề Ỹ Đ", jSnapHot, jSettingsVi, Array.Empty<ReminderItem>());
Assert(jMixedQuery.DirectAction == JarvisActionType.None && jMixedQuery.Text.Contains("93"), "Vietnamese text in thermal question does not switch language");
var jAdminQuestion = jarvis.ProcessQuery("CPU nhiệt độ không đọc, có cần quyền admin không?", coolSnap, jSettingsVi, Array.Empty<ReminderItem>());
Assert(jAdminQuestion.DirectAction != JarvisActionType.ElevateAdmin, "Informational CPU question does not trigger elevation");
var jCmdSwitchVi = jarvis.ProcessQuery("noi tieng viet", coolSnap, jLangEnOnViApp, Array.Empty<ReminderItem>());
var jCmdSwitchEn = jarvis.ProcessQuery("jarvis english", coolSnap, jLangViOnEnApp, Array.Empty<ReminderItem>());
var jCmdInstallVoice = jarvis.ProcessQuery("cai giong tieng viet", coolSnap, jLangViOnEnApp, Array.Empty<ReminderItem>());
Assert(jLangViOnEnApp.UseJarvisVietnamese
    && !jLangEnOnViApp.UseJarvisVietnamese
    && !jLangAutoEn.UseJarvisVietnamese
    && jLangAutoVi.UseJarvisVietnamese
    && jRespViOnEn.Text.Contains("Sức khỏe máy", StringComparison.Ordinal)
    && jCmdSwitchVi.DirectAction == JarvisActionType.SetJarvisVietnamese
    && jCmdSwitchEn.DirectAction == JarvisActionType.SetJarvisEnglish
    && jCmdInstallVoice.DirectAction == JarvisActionType.OpenTab && jCmdInstallVoice.DirectTabIndex == 9,
    "Pulse Vietnamese/English/Auto selector and Vietnamese voice NLU commands work independently of app UI language");

// 68. Pulse OneCore Vietnamese TTS (Microsoft An) & visible VI/EN controls in HUD, Orb, and Settings
var voiceSvcSrc = File.ReadAllText(Path.GetFullPath(Path.Combine(uiDir, "..", "Services", "JarvisVoiceService.cs")));
var hudSrc = File.ReadAllText(Path.Combine(uiDir, "JarvisHudForm.cs"));
var orbSrc = File.ReadAllText(Path.Combine(uiDir, "JarvisFloatingOrbForm.cs"));
Assert(voiceSvcSrc.Contains("Speech_OneCore", StringComparison.Ordinal)
    && voiceSvcSrc.Contains("ms-settings:speech", StringComparison.Ordinal)
    && hudSrc.Contains("_btnLang", StringComparison.Ordinal)
    && hudSrc.Contains("ToggleJarvisLanguage", StringComparison.Ordinal)
    && orbSrc.Contains("Ngôn ngữ Pulse", StringComparison.Ordinal)
    && setSrc.Contains("Ngôn ngữ Pulse", StringComparison.Ordinal)
    && setSrc.Contains("Nghe thử giọng tiếng Việt", StringComparison.Ordinal),
    "Pulse integrates Windows OneCore vi-VN TTS and visible VI/EN controls across HUD, Orb menu, and Settings");

// 69. Light/Dark/Liquid Glass button & HUD theme consistency guard (no stuck dark buttons in Light mode)
var uiFilesExceptPalette = Directory.GetFiles(uiDir, "*.cs")
    .Where(f => !Path.GetFileName(f).Equals("ThemePalette.cs", StringComparison.OrdinalIgnoreCase))
    .ToList();
var hardcodedDarkBtnFiles = uiFilesExceptPalette
    .Where(f =>
    {
        string c = File.ReadAllText(f);
        return c.Contains("Color.FromArgb(14, 116, 144)", StringComparison.Ordinal)
            || c.Contains("Color.FromArgb(185, 28, 28)", StringComparison.Ordinal)
            || c.Contains("Color.FromArgb(20, 32, 56)", StringComparison.Ordinal)
            || c.Contains("Color.FromArgb(22, 36, 62)", StringComparison.Ordinal);
    })
    .Select(Path.GetFileName)
    .ToList();
Assert(hardcodedDarkBtnFiles.Count == 0
    && themeSrc.Contains("BgButton", StringComparison.Ordinal)
    && themeSrc.Contains("AccentPrimaryBg", StringComparison.Ordinal)
    && themeSrc.Contains("StyleNeutralButton", StringComparison.Ordinal)
    && themeSrc.Contains("StylePrimaryButton", StringComparison.Ordinal)
    && mainFormSrc.Contains("UpdateHeaderLunarPill();", StringComparison.Ordinal)
    && hudSrc.Contains("ThemePalette.BgHeader", StringComparison.Ordinal)
    && hudSrc.Contains("lightGlass: ThemePalette.IsLiquidGlassLight", StringComparison.Ordinal),
    $"All UI buttons & Pulse HUD adapt cleanly to Light/Dark/Liquid Glass with zero stuck dark buttons (violations: {hardcodedDarkBtnFiles.Count})");

// Regression: out-of-order settings persistence and malformed backups.
string orderDir = Path.Combine(Path.GetTempPath(), $"syspulse-order-{Guid.NewGuid():N}");
try
{
    var writer = new OrderedSettingsWriter();
    string settingsPath = Path.Combine(orderDir, "settings.json");
    long oldSequence = writer.Reserve(), newSequence = writer.Reserve();
    Assert(writer.Write(newSequence, settingsPath, "new")
        && !writer.Write(oldSequence, settingsPath, "old")
        && File.ReadAllText(settingsPath) == "new", "Queued old save cannot overwrite newer settings");
    Assert(writer.Write(writer.Reserve(), settingsPath, "final")
        && File.ReadAllText(settingsPath) == "final", "Final settings save persists after queued work");
}
finally { if (Directory.Exists(orderDir)) Directory.Delete(orderDir, true); }
var backupOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
var backup = new BackupBundle { Reminders = new List<ReminderItem> { new() { Title = "Reminder" } } };
Assert(BackupValidator.Parse(JsonSerializer.Serialize(backup), backupOptions).Reminders.Count == 1,
    "Valid backup restores settings and reminders");
foreach (string invalid in new[] { "{}", "[]",
    "{\"SchemaVersion\":\"1.0\",\"Settings\":{},\"Reminders\":[]}",
    "{\"SchemaVersion\":\"2.0\",\"Settings\":{\"Language\":\"vi\",\"ThemeMode\":0,\"RefreshIntervalMs\":1000},\"Reminders\":[]}",
    "{\"SchemaVersion\":\"1.0\",\"Settings\":null,\"Reminders\":[]}",
    "{\"SchemaVersion\":\"1.0\",\"Settings\":{\"Language\":\"vi\",\"ThemeMode\":0,\"RefreshIntervalMs\":1000},\"Reminders\":[null]}",
    "{\"SchemaVersion\":\"1.0\",\"Settings\":{\"Language\":\"vi\",\"ThemeMode\":0,\"RefreshIntervalMs\":1000},\"Reminders\":[{\"Id\":\"dup\"},{\"Id\":\"dup\"}]}" })
{
    bool rejected = false;
    try { BackupValidator.Parse(invalid, backupOptions); }
    catch (InvalidDataException) { rejected = true; }
    Assert(rejected, "Malformed or incompatible backup rejected: " + invalid);
}

// Source-wiring checks (Windows runtime/winget side effects are not executed).
var wingetUi = File.ReadAllText(Path.Combine(uiDir, "SoftwareInstallerPanel.cs"));
var wingetCore = File.ReadAllText(Path.Combine(uiDir, "..", "Services", "SoftwareCatalogService.cs"));
Assert(wingetUi.Contains("MessageBoxDefaultButton.Button2") 
    && wingetUi.Contains("Upgrade every eligible app detected by winget?")
    && wingetUi.Contains("Install apps listed in"), "Bulk upgrade/import require an explicit confirmation");
Assert(wingetUi.Contains("result.Success ? ThemePalette.AccentEmerald : ThemePalette.AccentAmber")
    && wingetUi.Contains("catch (Exception ex)") && !wingetCore.Contains("--ignore-unavailable"),
    "Winget UI marks failure/partial results and does not silently skip unavailable apps");

// CPU readings must come from actual CPU sensors; never mislabel thermal zones.
SensorEntry CpuTemp(string name, float? v, string hardware = "Cpu") => new()
    { HardwareType = hardware, SensorType = "Temperature", Name = name, Value = v };
var monitorSrc = File.ReadAllText(Path.Combine(uiDir, "..", "Services", "HardwareMonitorService.cs"));
Assert(monitorSrc.Contains("EnumerateSensors(hw)") && monitorSrc.Contains("pending.Push(child)") && monitorSrc.Contains("HardwareType = owner.HardwareType.ToString()"), "Nested hardware sensors retain their actual source and full tree traversal");
Assert(monitorSrc.Contains("s.SensorType == SensorType.Fan && val is >= 0") && monitorSrc.Contains("float.IsFinite(val.Value)"), "Zero RPM distinct from missing fan reading");
var selectedCpuTemp = CpuTemperatureSelector.Select(new[] { CpuTemp("CPU Package", 64), CpuTemp("Core Max", 68), CpuTemp("Distance to TjMax", 99), CpuTemp("CPU", 90, "Motherboard") });
Assert(selectedCpuTemp.Value == 64 && selectedCpuTemp.Source == "CPU Package", "Real CPU package preferred over per-core, motherboard and headroom");
var maxCpuCore = CpuTemperatureSelector.Select(new[] { CpuTemp("Core #1", 61), CpuTemp("P-Core #2", 71), CpuTemp("Core #3", 64) });
Assert(maxCpuCore.Value == 71 && maxCpuCore.Source == "P-Core #2", "Core-only sensors return highest real core and source");
Assert(CpuTemperatureSelector.Select(new[] { CpuTemp("CPU Package", null), CpuTemp("CPU Die", float.NaN), CpuTemp("CPU", 0), CpuTemp("CPU", 70, "Motherboard"), CpuTemp("Distance to TjMax", 44) }).Value == null,
    "Missing/invalid CPU sensors stay unknown, not fabricated from board or distance");
Assert(CpuTemperatureSelector.Select(new[] { CpuTemp("CPU (Tctl/Tdie)", 57) }).Value == 57, "AMD Tctl/Tdie recognized");
Assert(mainFormSrc.Contains("ReferenceEquals(_renderedSnapshots[index], _lastSnapshot)")
    && mainFormSrc.Contains("BeginInvoke((Action)RefreshSelected)")
    && mainFormSrc.Contains("Rows.AddRange(newRows)"), "Tab switch reuses existing samples and defers grid updates");
Assert(themeSrc.Contains("ResolveOpaqueSurface") && themeSrc.Contains("MaxBackdropCache"), "Opaque theme parent and bounded multiple-size backdrop cache");

Assert(themeSrc.Contains("g.Clear(ThemePalette.ResolveOpaqueSurface(Parent))")
    && setSrc.Contains("ApplyOpaqueFormSurface"), "Navigation uses opaque themed pixels; Settings interior avoids cascading transparent paints");
Assert(setSrc.Contains("internal void ExpandSection") && setSrc.Contains("isOpen && section.Body == null")
    && setSrc.Contains("section.Body.Visible = isOpen"), "Settings lazily constructs controls with one expanded group");
var roundedSrc = File.ReadAllText(Path.Combine(uiDir, "RoundedChrome.cs"));
Assert(roundedSrc.Contains("ConditionalWeakTable") && roundedSrc.Contains("ControlAdded")
    && roundedSrc.Contains("control.Region = new Region(path)")
    && mainFormSrc.Contains("LayoutHeaderActions"), "Shared rounded chrome and responsive header alignment are wired");
var inventorySource = File.ReadAllText(Path.Combine(uiDir,"..","Services","SystemInventoryService.cs"));
Assert(inventorySource.Contains("IsInstalled=0 and IsHidden=0 and Type='Driver'") && inventorySource.Contains("status!=2") && !inventorySource.Contains("CreateUpdateInstaller"), "Driver update search is read-only and incomplete status is not success");
Assert(inventorySource.Contains("\"28\" =>") && inventorySource.Contains("KMS may be legitimate") && !inventorySource.Contains("ProductKey FROM"), "Missing driver and licensing uncertainty are distinguished");
Assert(roundedSrc.Contains("InputChromeWindow") && roundedSrc.Contains("GetWindowDC") && setSrc.Contains("index == _expandedSection ? -1 : index"), "Native input outline and collapsible section header wired");
Assert(!mainFormSrc.Contains("CPU (CPU-Z)") && mainFormSrc.Contains("Quạt: chưa đọc được"), "CPU labels simplified and unavailable fan readings explicit");
Assert(JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(new AppSettings { JarvisVietnameseVoiceMode = "local" }))!.JarvisVietnameseVoiceMode == "local", "Local Vietnamese choice survives settings serialization");
var barRect = new System.Drawing.Rectangle(0,720,1365,48);
var used = new[] { new System.Drawing.Rectangle(380,720,610,48),new System.Drawing.Rectangle(1090,720,275,48),new System.Drawing.Rectangle(0,720,90,48) };
var place=TaskbarGapSelector.Find(barRect,used,252,42,828,8);
Assert(place.HasValue && place.Value.Right<=372 && !used.Any(r=>r.IntersectsWith(place.Value)), "Taskbar automatically moves from crowded right to confirmed left gap");
Assert(TaskbarGapSelector.Find(barRect,used,400,42,828,8)==null,"Taskbar hides when no gap fits complete metrics");
Assert(TaskbarGapSelector.Find(barRect,Array.Empty<System.Drawing.Rectangle>(),100,40,10)==null,"Taskbar hides when occupied layout unknown");
var leftMonitor=new System.Drawing.Rectangle(-1920,1040,1920,40);
var leftOccupied=new[]{new System.Drawing.Rectangle(-1920,1040,900,40),new System.Drawing.Rectangle(-350,1040,350,40)};
Assert(TaskbarGapSelector.Find(leftMonitor,leftOccupied,240,34,-500) is { X: <0 },"Negative-coordinate secondary monitor supports gap geometry");
Assert(jGreeting.Text.Contains("Pulse") && jGreeting.SpokenTextVi.Contains("Pulse") && jGreeting.SpokenTextEn.Contains("Pulse"), "Pulse branding used in displayed and spoken greetings");
Assert(jarvis.ProcessQuery("Pulse", coolSnap, jSettingsVi, Array.Empty<ReminderItem>()).Text.Contains("Pulse"),"Pulse name accepted by local assistant");
var unknownHealth=DiagnosticsService.EvaluateSystemHealth(new HardwareSnapshot(),Array.Empty<SystemErrorEntry>(),true,errorsVerified:false);
Assert(!unknownHealth.IsComplete && unknownHealth.DisplayScore=="—" && unknownHealth.Items.Any(i=>i.Status=="Unknown"),"Missing CPU, RAM, SMART and event log data cannot certify healthy PC");
Assert(!DiagnosticsService.EvaluateSystemHealth(healthySnap,Array.Empty<SystemErrorEntry>(),true,errorsVerified:false).IsComplete,"Pulse live briefing cannot claim Windows logs scanned");
var noThermal=await DiagnosticsService.RunCpuStressAsync(1,5,()=> (null,null,null),90,null,CancellationToken.None);
Assert(noThermal.SensorUnavailable && !noThermal.Completed && noThermal.EstimatedScore==0,"CPU stress refuses to start without thermal reading");
int calls=0;
var lost=await DiagnosticsService.RunCpuStressAsync(1,5,()=> ++calls==1?(55f,3000f,20f):(null,null,null),90,null,CancellationToken.None);
Assert(lost.SensorUnavailable && !lost.Completed,"CPU test stops when sensor disappears");
using(var cancelled=new CancellationTokenSource()){cancelled.Cancel();var result=await DiagnosticsService.RunCpuStressAsync(1,5,()=> (55f,3000f,20f),90,null,cancelled.Token);Assert(result.Cancelled&&!result.Completed,"CPU test cancelled before start not marked complete");}
string auditDir=Path.Combine(Path.GetTempPath(),"syspulse-persistence-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(auditDir);
try
{
    string corrupt=Path.Combine(auditDir,"reminders-corrupt.json");
    File.WriteAllText(corrupt,"{truncated");
    var recovering=new ReminderService(corrupt); recovering.Load();
    Assert(recovering.Items.Count==0 && recovering.LoadWarning!=null && File.ReadAllText(corrupt)=="{truncated" &&
        Directory.GetFiles(auditDir,"*.bak").Any(b=>File.ReadAllText(b)=="{truncated"),"Corrupt reminder source preserved and not overwritten on startup");
    string target=Path.Combine(auditDir,"reminders.json");
    var durable=new ReminderService(target);durable.ReplaceAll(new[]{new ReminderItem{Id="old",Title="Original"}});
    var detached=durable.Items.First();detached.Title="Uncommitted";
    Assert(durable.Items.First().Title=="Original","Reminder item read is a detached copy");
    File.Move(target,target+".saved");Directory.CreateDirectory(target);
    bool writeFailed=false;
    try{durable.AddOrUpdate(new ReminderItem{Id="new",Title="Should not commit"});}catch{writeFailed=true;}
    Assert(writeFailed && durable.Items.Count==1 && durable.Items[0].Title=="Original" && durable.LastPersistenceError!=null
        && File.ReadAllText(target+".saved").Contains("Original") && Directory.GetFiles(auditDir,"*.tmp-*").Length==0,
        "Reminder write failure retains prior state and removes temp file");
    var old=AppSettings.CreateDefault();old.Language="vi";var next=AppSettings.CreateDefault();next.Language="en";
    string savedLang=old.Language;bool rollback=false;
    try{RestoreTransaction.Apply(old,next,Array.Empty<ReminderItem>(),cfg=>savedLang=cfg.Language,_=>throw new IOException("Injected reminder write error"));}catch(IOException){rollback=true;}
    Assert(rollback && savedLang=="vi","Backup restore rolls back settings on reminder commit failure");
    using var failLogger=new CsvLoggerService(); bool csvFail=false;
    try{failLogger.Start(target);}catch{csvFail=true;}
    Assert(csvFail && !failLogger.IsLogging && failLogger.CurrentFilePath==null,"CSV start failure never reports active recording");
}
finally{Directory.Delete(auditDir,true);}
Assert(ramRes.VerifiedBytes==16L*1024*1024*3,"RAM verifies every byte across both patterns and copied destination");
string benchSafeDir=Path.Combine(Path.GetTempPath(),"syspulse-thermal-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(benchSafeDir);
try
{
    var sentinel=Path.Combine(benchSafeDir,"keep.txt");File.WriteAllText(sentinel,"unchanged");
    bool blockedHot=false;
    try{await DiagnosticsService.RunDiskBenchmarkAsync(benchSafeDir,32,()=>70f,null,CancellationToken.None,60f);}catch(InvalidOperationException){blockedHot=true;}
    Assert(blockedHot&&Directory.GetFiles(benchSafeDir).Length==1,"Hot storage benchmark blocked before creating any file");
    bool hotStopped=false;int samples=0;
    try{await DiagnosticsService.RunDiskBenchmarkAsync(benchSafeDir,32,()=>++samples==1?40f:70f,null,CancellationToken.None,60f);}catch(InvalidOperationException){hotStopped=true;}
    Assert(hotStopped&&Directory.GetFiles(benchSafeDir).Length==1&&File.ReadAllText(sentinel)=="unchanged","Storage thermal stop removes own file, preserves existing file");
}
finally{Directory.Delete(benchSafeDir,true);}
var dual=new HardwareSnapshot{Cpu=new CpuInfo{PackageTempC=93},Gpus=new List<GpuInfo>{new(){Name="Synthetic GPU",CoreTempC=92}}};
var dualCfg=new AppSettings{EnableTempAlertNotification=true,TempCriticalC=88,EnableMung1RamAutoRemind=false};
var dualAlerts=new ReminderService(Path.Combine(Path.GetTempPath(),"unused-rem-"+Guid.NewGuid().ToString("N"))).EvaluateDue(DateTime.Now,dual,dualCfg);
Assert(dualAlerts.Any(x=>x.Id=="hw-cpu-temp")&&dualAlerts.Any(x=>x.Id=="hw-gpu-temp"),"CPU and GPU independent simultaneous overheating alerts");
Assert(ReminderService.HasMatchingHardwareNotification(dualAlerts,"cpu-crit") && ReminderService.HasMatchingHardwareNotification(dualAlerts,"gpu-crit") && !ReminderService.HasMatchingHardwareNotification(dualAlerts,"disk-crit"),"Duplicate Pulse tray events filtered by exact event type only");
// Driver installation policy: no real driver, network, or UAC in tests.
Assert(PawnIoInstallPolicy.BeforeLaunch(false,PawnIoPresence.Missing)==PawnIoInstallStatus.Declined,"PawnIO default decline blocks launch");
Assert(PawnIoInstallPolicy.BeforeLaunch(true,PawnIoPresence.Installed)==PawnIoInstallStatus.Existing,"PawnIO shared existing installation never replaced");
Assert(PawnIoInstallPolicy.BeforeLaunch(true,PawnIoPresence.Unknown)==PawnIoInstallStatus.UnknownPresence,"PawnIO unknown system state fails closed");
Assert(PawnIoInstallPolicy.BeforeLaunch(true,PawnIoPresence.Missing)==PawnIoInstallStatus.Ready,"PawnIO launch requires both consent and confirmed absence");
using(var invalidPackage=new MemoryStream(new byte[PawnIoInstallPolicy.SizeBytes]))
    Assert(!PawnIoInstallPolicy.Verify(invalidPackage),"PawnIO tampered same-size package hash rejected");
using(var truncatedPackage=new MemoryStream(new byte[16]))
    Assert(!PawnIoInstallPolicy.Verify(truncatedPackage),"PawnIO truncated package rejected");
Assert(PawnIoInstallPolicy.AfterExit(0,PawnIoPresence.Installed).Status==PawnIoInstallStatus.Installed &&
    PawnIoInstallPolicy.AfterExit(0,PawnIoPresence.Unknown).Status==PawnIoInstallStatus.Unverified &&
    PawnIoInstallPolicy.AfterExit(0,PawnIoPresence.Missing).Status==PawnIoInstallStatus.Unverified,
    "PawnIO success requires independently detected installation");
Assert(PawnIoInstallPolicy.AfterExit(3010,PawnIoPresence.Missing).Status==PawnIoInstallStatus.RestartRequired &&
    PawnIoInstallPolicy.AfterExit(1223,PawnIoPresence.Missing).Status==PawnIoInstallStatus.Cancelled &&
    PawnIoInstallPolicy.AfterExit(5,PawnIoPresence.Missing).Status==PawnIoInstallStatus.Failed,
    "PawnIO distinguishes restart, cancellation and failure");
// Pulse intent, idempotent controls and data provenance.
var noActionQueries = new[] {
    "taskbar là gì?", "không bật taskbar", "cách tắt cửa sổ nổi", "liquid glass có đẹp không?",
    "test bàn phím như thế nào?", "mute?", "unmute?", "tôi không muốn tắt tiếng",
    "phần mềm nào đang chạy nặng?", "có cần cài phần mềm không?", "ghi CSV là gì?",
    "cách mở quyền cảm biến", "đừng đổi giao diện", "có nên bật tiếng không", "nhiệt độ CPU?" };
Assert(noActionQueries.All(q=>jarvis.ProcessQuery(q,jSnapHot,jSettingsVi,Array.Empty<ReminderItem>()).DirectAction==JarvisActionType.None),
    "Questions, explanations and negated requests never invoke a direct action");
var state=AppSettings.CreateDefault();
foreach(var (command,action) in new[]{
    ("tắt tiếng",JarvisActionType.SetVoiceOff),("bật tiếng",JarvisActionType.SetVoiceOn),
    ("tắt taskbar",JarvisActionType.SetTaskbarOff),("bật taskbar",JarvisActionType.SetTaskbarOn),
    ("tắt cửa sổ nổi",JarvisActionType.SetFloatingOff),("bật cửa sổ nổi",JarvisActionType.SetFloatingOn)})
{
    var routed=jarvis.ProcessQuery(command,jSnapHot,state,Array.Empty<ReminderItem>());
    Assert(routed.DirectAction==action,"Explicit Pulse command maps to fixed state: "+command);
    JarvisAssistantService.ApplyStateAction(routed.DirectAction,state);
    string once=JsonSerializer.Serialize(state);
    JarvisAssistantService.ApplyStateAction(routed.DirectAction,state);
    Assert(JsonSerializer.Serialize(state)==once,"Repeated command is idempotent: "+command);
}
Assert(jarvis.ProcessQuery("dark mode",coolSnap,jSettingsVi,Array.Empty<ReminderItem>()).DirectAction==JarvisActionType.SetThemeDark &&
    jarvis.ProcessQuery("light mode",coolSnap,jSettingsVi,Array.Empty<ReminderItem>()).DirectAction==JarvisActionType.SetThemeLight,
    "Pulse explicit themes are fixed choices rather than cycling");
Assert(jarvis.ProcessQuery("ghi csv",coolSnap,jSettingsVi,Array.Empty<ReminderItem>()).DirectAction==JarvisActionType.StartCsvLogging &&
    jarvis.ProcessQuery("dừng csv",coolSnap,jSettingsVi,Array.Empty<ReminderItem>()).DirectAction==JarvisActionType.StopCsvLogging,
    "Pulse explicit CSV start/stop are separate actions");
Assert(jarvis.ProcessQuery("lịch rằm",coolSnap,jSettingsVi,Array.Empty<ReminderItem>()).Text.Contains("LỊCH ÂM") &&
    jarvis.ProcessQuery("RAM",jSnapHot,jSettingsVi,Array.Empty<ReminderItem>()).Text.Contains("94.4"),
    "Rằm/date context is distinguished from RAM memory");
var absent=new HardwareSnapshot { Cpu=new CpuInfo { PawnIoInstalled=false }, Battery=new BatteryInfo { Present=true }};
var absentPin=jarvis.ProcessQuery("độ chai pin",absent,jSettingsVi,Array.Empty<ReminderItem>());
Assert(absentPin.SpokenTextVi.Contains("Chưa đọc được độ chai pin") && !absentPin.SpokenTextVi.Contains("0 phần trăm"),"Unknown battery wear/charge is never spoken as zero");
var absentPerf=jarvis.ProcessQuery("RAM",absent,jSettingsVi,Array.Empty<ReminderItem>());
Assert(absentPerf.SpokenTextVi.Contains("Chưa đọc được RAM") && absentPerf.SpokenTextVi.Contains("Chưa đọc được tải CPU"),"Unavailable memory/CPU load spoken as unavailable");
var driverInfo=jarvis.ProcessQuery("driver PawnIO",absent,jSettingsVi,Array.Empty<ReminderItem>());
Assert(driverInfo.DirectAction==JarvisActionType.None && driverInfo.Text.Contains("Chưa phát hiện PawnIO"),"Driver query reports detection without installing or elevating");
var oldReading=new HardwareSnapshot { Timestamp=DateTime.Now.AddMinutes(-5), Cpu=new CpuInfo { PackageTempC=42 }};
Assert(jarvis.ProcessQuery("nhiệt độ",oldReading,jSettingsVi,Array.Empty<ReminderItem>()).Text.Contains("chưa có mẫu mới"),"Stale telemetry not reported as live");
Assert(jarvis.ProcessQuery("làm thơ",jSnapHot,jSettingsVi,Array.Empty<ReminderItem>()).Text.Contains("theo quy tắc") &&
    jarvis.ProcessQuery("làm thơ",jSnapHot,jSettingsVi,Array.Empty<ReminderItem>()).DirectAction==JarvisActionType.None,
    "Unknown topics produce honest local-assistant capability fallback");
var detectedNoFan=new HardwareSnapshot{ SensorWorkerActive=true, Cpu=new CpuInfo{PawnIoInstalled=true},
    AllSensors=new List<SensorEntry>{new(){SensorType="Fan",Name="Fan #1",Unit="RPM",Value=null}} };
var noExposedFan=new HardwareSnapshot{ SensorWorkerActive=true, Cpu=new CpuInfo{PawnIoInstalled=true}};
var stoppedFan=new HardwareSnapshot{ Fans=new List<FanInfo>{new(){Source="EmbeddedController",Name="Fan #1",Rpm=0}}};
Assert(detectedNoFan.PrimaryFanRpm==null && detectedNoFan.DescribeFanTelemetry(true).Contains("Thấy 1 cảm biến") &&
    noExposedFan.DescribeFanTelemetry(true).Contains("chưa công bố RPM") && stoppedFan.PrimaryFanRpm==0 &&
    stoppedFan.DescribeFanTelemetry(true).Contains("EmbeddedController / Fan #1: 0 RPM"),
    "Fan status distinguishes exposed-null, no exposed RPM and real zero RPM with owner");
Assert(new AppSettings().JarvisVietnameseVoiceMode=="bundled","New settings prefer bundled Vietnamese voice");
var powerState = new BatteryInfo { Present=true, ChargePercent=87, AcStateKnown=true, ChargeStateKnown=true, IsPluggedIn=true, IsCharging=true };
powerState.ApplyWindowsPowerFlags(1, 0);
Assert(powerState.ConfirmedOnAc && !powerState.ConfirmedCharging && powerState.DescribePowerState(true).Contains("không sạc"),"AC not charging clears previous charging flag");
var unknownPower = new BatteryInfo{ Present=true, ChargePercent=87 };
unknownPower.ApplyWindowsPowerFlags(255,255);
Assert(!unknownPower.ConfirmedCharging && !unknownPower.ConfirmedOnBattery && unknownPower.DescribePowerState(true).Contains("Chưa rõ"),"Unknown power flags never imply discharging/charging");
powerState.ApplyWindowsPowerFlags(1,8);
Assert(powerState.ConfirmedCharging,"Actual AC and charging flag enables advisory");
var sensorGate = new SensorAccessLaunchGate();
Assert(!new AppSettings().RememberSensorAccess, "Remembered sensor request defaults off");
Assert(!sensorGate.TryConsume(false,true,true,true,false,false) && !sensorGate.TryConsume(true,false,true,true,false,false)
    && !sensorGate.TryConsume(true,true,false,true,false,false) && !sensorGate.TryConsume(true,true,true,false,false,false)
    && !sensorGate.TryConsume(true,true,true,true,true,false) && !sensorGate.TryConsume(true,true,true,true,false,true),
    "No automated sensor UAC for off/not initialized/hidden/portable/admin/running");
Assert(sensorGate.TryConsume(true,true,true,true,false,false) && !sensorGate.TryConsume(true,true,true,true,false,false),
    "Remembered sensor request is once per UI process; cancellation does not retry");
var manualGate=new SensorAccessLaunchGate(); manualGate.MarkManualAttempt();
Assert(!manualGate.TryConsume(true,true,true,true,false,false), "Manual attempt suppresses later automatic request");
var hpNoFan=new HardwareSnapshot{SensorWorkerActive=true,Cpu=new CpuInfo{PawnIoInstalled=true},Motherboard=new MotherboardInfo{Manufacturer="HP",Product="87FE"}};
Assert(hpNoFan.PrimaryFanRpm==null && hpNoFan.DescribeFanTelemetry(true).Contains("HP:") && hpNoFan.DescribeFanTelemetry(true).Contains("chưa công bố RPM"),"HP without exposed fan retains unavailable state; no invented RPM");
foreach(var mode in new[]{"local","windows","bundled"})
{
    var prefs=new AppSettings{JarvisVietnameseVoiceMode=mode,JarvisVoiceEnabled=false,RememberSensorAccess=false,JarvisStartupGreeting=false};
    var round=System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(prefs))!;
    Assert(round.JarvisVietnameseVoiceMode==mode && !round.JarvisVoiceEnabled && !round.RememberSensorAccess && !round.JarvisStartupGreeting,
        $"Compact update preserves selected {mode}, mute, disabled UAC and greeting preferences");
}
Assert(OperationalFanReading.Decode("CPU Fan",5,18,0,2300,2,"Normal")==2300 &&
    OperationalFanReading.Decode("Fan 1",1,18,-1,12340,2,"Normal")==1234 &&
    OperationalFanReading.Decode("Fan 1",5,18,0,0,10,"Stopped")==0,
    "HP CMI decodes verified RPM and decimal scale, including real stopped zero");
Assert(OperationalFanReading.Decode("Fan 1",5,65,0,65,2,"Normal")==null &&
    OperationalFanReading.Decode("Fan 1",5,18,0,2200,13,"Lost Communication")==null &&
    OperationalFanReading.Decode("Fan 1",5,18,0,0,2,"Not Present")==null &&
    OperationalFanReading.Decode("Fan 1",5,18,null,1200,2,"Normal")==null &&
    OperationalFanReading.Decode("Fan 1",5,18,0,4294967295,2,"Normal")==null,
    "HP CMI rejects percent, unavailable, missing scaling and sentinel/absurd readings");
var gpuOnlyFan=new HardwareSnapshot{Fans=new(){new(){Source="GPU",Name="Fan",HardwareType="GpuNvidia",Rpm=1800}}};
Assert(gpuOnlyFan.PrimaryFanRpm==1800 && gpuOnlyFan.PrimarySystemFanRpm==null &&
    gpuOnlyFan.DescribeFanTelemetry(true).Contains("quạt hệ thống chưa đọc được"),"GPU fan cannot certify system fan availability");
gpuOnlyFan.Fans.Add(new(){Source="HP CMI",Name="CPU Fan",HardwareType="Motherboard",Rpm=900});
Assert(gpuOnlyFan.PrimaryFanRpm==900 && gpuOnlyFan.PrimarySystemFanRpm==900 &&
    !gpuOnlyFan.DescribeFanTelemetry(true).Contains("chưa đọc được"), "System fan takes precedence over a faster GPU fan");
var fanResponse=jarvis.ProcessQuery("Nhiệt độ máy",gpuOnlyFan,jSettingsVi,Array.Empty<ReminderItem>());
Assert(fanResponse.Text.Contains("900 RPM") && !fanResponse.Text.Contains("Quạt: chưa đọc được RPM"),"Pulse no longer reports known fan RPM and missing fan RPM together");
var onlyGpuHot = new HardwareSnapshot { Cpu=healthySnap.Cpu, Memory=healthySnap.Memory, Drives=healthySnap.Drives,
    Battery=healthySnap.Battery, Gpus=new(){new(){Name="GPU hot",CoreTempC=93}} };
var gpuHealth=DiagnosticsService.EvaluateSystemHealth(onlyGpuHot,Array.Empty<SystemErrorEntry>(),true);
Assert(gpuHealth.HasCritical && gpuHealth.Score<=69 && gpuHealth.Items.Any(i=>i.Component=="GPU"&&i.Status=="Critical"),
    "Known hot GPU is included and cannot be averaged into healthy summary");
onlyGpuHot.Cpu=new CpuInfo();
var incompleteCritical=DiagnosticsService.EvaluateSystemHealth(onlyGpuHot,Array.Empty<SystemErrorEntry>(),true);
Assert(!incompleteCritical.IsComplete && incompleteCritical.HasCritical && incompleteCritical.Summary.Contains("nghiêm trọng"),
    "Missing data does not hide a known critical observation");
var event41=DiagnosticsService.EvaluateSystemHealth(healthySnap,new[]{new SystemErrorEntry{Source="Microsoft-Windows-Kernel-Power",EventId="41"}},true);
Assert(event41.Items.Any(i=>i.Status=="Warn"&&i.Detail.Contains("1 tắt đột ngột")), "Kernel-Power 41 counted without assuming root cause");
var trendClock=DateTime.UtcNow;
var trendTracker=new ThermalTrendTracker();
ThermalObservation ObserveTrend(int sec,float? temp,float? load=10,string source="CPU")=>trendTracker.Observe(trendClock.AddSeconds(sec),trendClock.AddSeconds(sec),source,temp,load,75,88,1000);
Assert(ObserveTrend(0,55).Level==0 && ObserveTrend(1,90).Level==1 && ObserveTrend(2,60).Level==0,"Brief CPU heat peak is monitored without warning");
for(int i=3;i<=34;i++) ObserveTrend(i,90,80);
Assert(ObserveTrend(34,90,80).Level==3,"Sustained hot CPU reaches critical after elapsed seconds; duplicate does not advance");
Assert(!ObserveTrend(35,null).Valid && ObserveTrend(36,90).Level==1,"Missing sample breaks sustained episode");
Assert(ObserveTrend(37,96).Level==3,"Very high configured advisory escalates immediately");
Assert(ObserveTrend(100,90).Level==1 && ObserveTrend(101,90,10,"alternate").Level==1,"Gap and source switch reset durations");
var recurrence=new ThermalTrendTracker(); ThermalObservation repeated=new();
for(int cycle=0;cycle<3;cycle++) for(int i=0;i<14;i++)
{
    var mark=trendClock.AddSeconds(cycle*14+i);
    repeated=recurrence.Observe(mark,mark,"CPU",i<7?90:60,10,75,88,1000);
}
var latest=trendClock.AddSeconds(42);
repeated=recurrence.Observe(latest,latest,"CPU",90,10,75,88,1000);
Assert(repeated.Episodes==3 && repeated.LowLoadEpisodes==3 && repeated.Level==2,"Recurring low-load heat produces consolidated warning");
var briefSnap=new HardwareSnapshot{Cpu=new CpuInfo{PackageTempC=90},CpuThermal=new ThermalObservation{Valid=true,Level=1}};
var trendAlerts=new JarvisAssistantService().EvaluateProactiveAlerts(briefSnap,jSettingsVi,trendClock);
Assert(!trendAlerts.Any(a=>a.Key=="cpu-crit") && new JarvisAssistantService().ComputeOrbSeverity(briefSnap,jSettingsVi)!=JarvisSeverity.Critical,
    "Pulse honors transient-monitor classification rather than immediate threshold alarm");
Assert(inventorySource.Contains("DriverHardwareID") && inventorySource.Contains("CompatibleID") && inventorySource.Contains("matches.Count==1") && inventorySource.Contains("Device not present"),"Driver offers associated only with unique matching IDs; disconnected hardware distinguished");
Assert(monitorSrc.Contains("HP_BIOSNumericSensor WHERE BaseUnits=18") && monitorSrc.Contains("Task.Run(()=>ReadOemFanSensors(vendor))") && !monitorSrc.Contains("SELECT DesiredSpeed"),"HP fan fallback is read-only, background, actual RPM only");
Assert(OperationalFanReading.DecodeDell("CPU Fan",5,19,0,2,0,1450,2,5,"Normal")==1450 &&
    OperationalFanReading.DecodeDell("CPU Fan",5,18,0,2,0,1450,2,5,"Normal")==null &&
    OperationalFanReading.DecodeDell("CPU Fan",5,19,0,3,0,1450,2,5,"Normal")==null &&
    OperationalFanReading.DecodeDell("CPU Fan",5,19,3,2,0,1450,2,5,"Normal")==null, "Dell DCIM accepts measured RPM only, separate unit/rate/formulation");
Assert(OperationalFanReading.Vendor("LENOVO","Other","ThinkPad T14")=="ThinkPad" &&
    OperationalFanReading.Vendor("Dell Inc.","Other","Latitude")=="Dell" &&
    OperationalFanReading.Vendor("HP Inc.","Other","HP 15s")=="HP" &&
    OperationalFanReading.Vendor("System manufacturer","ASUSTeK COMPUTER INC.","Custom")=="ASUS" &&
    OperationalFanReading.Vendor("Acer","Generic","Nitro")=="Acer" &&
    OperationalFanReading.Vendor("","Micro-Star International","")=="MSI", "Vendor classification for laptop and custom desktop families");
var windowsFanOnly=new HardwareSnapshot{SensorWorkerActive=true,WindowsFanDeviceCount=2};
Assert(windowsFanOnly.PrimaryFanRpm==null && windowsFanOnly.DescribeFanTelemetry(true).Contains("2 thiết bị quạt"),
    "Windows fan device detection never creates an RPM reading");
var gateTrend=new ThermalTrendTracker(); ThermalObservation At(int sec,float temp)=>gateTrend.Observe(trendClock.AddSeconds(sec),trendClock.AddSeconds(sec),"CPU",temp,20,75,88,1000);
Assert(At(0,96).NewCritical && !At(0,96).NewCritical && !At(1,96).NewCritical,"Thermal notification is once per state, even duplicated or prolonged samples");
for(int i=2;i<=33;i++) At(i,55);
Assert(At(34,96).NewCritical,"New critical event after sustained recovery re-arms notification");
var powerSchedule=new PowerScheduleState();var powerNow=DateTimeOffset.UtcNow;
Assert(!powerSchedule.TrySchedule(LocalPowerAction.Shutdown,0,powerNow)&&!powerSchedule.TrySchedule(LocalPowerAction.Sleep,30,powerNow)&&powerSchedule.TrySchedule(LocalPowerAction.Shutdown,2,powerNow)&&!powerSchedule.TrySchedule(LocalPowerAction.Restart,3,powerNow),"Power schedule validates action/range and does not overwrite active plan");
PowerTick powTick=new(PowerTickKind.Idle,null,TimeSpan.Zero);int warns=0;
for(int second=1;second<=120;second++){powTick=powerSchedule.Tick(powerNow.AddSeconds(second));if(powTick.Kind==PowerTickKind.Warning)warns++;}
Assert(powTick.Kind==PowerTickKind.Due&&warns==1&&powerSchedule.Tick(powerNow.AddSeconds(121)).Kind==PowerTickKind.Idle,"Power countdown warns once and consumes once (fake time, no OS action)");
Assert(powerSchedule.TrySchedule(LocalPowerAction.Restart,1,powerNow)&&powerSchedule.Tick(powerNow.AddSeconds(40)).Kind==PowerTickKind.Interrupted&&powerSchedule.Action==null,"Sleep/stall clock gap cancels schedule");
Assert(powerSchedule.TrySchedule(LocalPowerAction.Shutdown,5,powerNow)&&powerSchedule.Cancel()&&powerSchedule.Tick(powerNow.AddMinutes(5)).Kind==PowerTickKind.Idle,"Cancellation disarms power schedule entirely");
Assert(PowerScheduleState.GracefulShutdownArgs(LocalPowerAction.Shutdown).SequenceEqual(new[]{"/s","/t","0"})&&PowerScheduleState.GracefulShutdownArgs(LocalPowerAction.Restart).SequenceEqual(new[]{"/r","/t","0"}),"No forced Windows timed shutdown argument");
Assert(powerSchedule.TryScheduleAt(LocalPowerAction.Shutdown,powerNow.AddHours(3),powerNow)&&powerSchedule.Cancel()&&!powerSchedule.TryScheduleAt(LocalPowerAction.Shutdown,powerNow.AddSeconds(20),powerNow),"Exact-time schedule supports only future confirmed 1-minute to 24-hour window");
var powerQuery=jarvis.ProcessQuery("hẹn giờ tắt máy 30 phút",coolSnap,jSettingsVi,Array.Empty<ReminderItem>());
Assert(powerQuery.DirectAction==JarvisActionType.None&&powerQuery.Actions.Any(a=>a.Action==JarvisActionType.OpenPowerTools&&a.TabIndex==30),"Pulse power request only pre-fills a user-confirmed dialog");
var stopQuery=jarvis.ProcessQuery("buộc dừng ứng dụng bị treo",coolSnap,jSettingsVi,Array.Empty<ReminderItem>());
Assert(stopQuery.DirectAction==JarvisActionType.None&&stopQuery.Actions.Any(a=>a.Action==JarvisActionType.OpenProcessTools),"Pulse process request is a preview only");
var profileSnap=new HardwareSnapshot{Cpu=new CpuInfo{Name="11th Gen Intel Core i5",PhysicalCores=4,LogicalProcessors=8},Motherboard=new MotherboardInfo{SystemManufacturer="HP",SystemModel="15s",BiosDate="2023-10-04",Uptime=TimeSpan.FromDays(5)},Memory=new MemoryInfo{TotalGb=8,LoadPercent=45}};
string reportAdvice=WorkloadAdviceService.Describe(profileSnap,true,"cad");
Assert(reportAdvice.Contains("Gen 11")&&reportAdvice.Contains("Chưa xác minh ngày sản xuất")&&reportAdvice.Contains("chưa cần tắt máy")&&reportAdvice.Contains("TPM 2.0"),"Workload advice distinguishes firmware date, unverified compatibility and healthy long uptime");
profileSnap.CpuThermal=new ThermalObservation{Valid=true,Level=2};
Assert(WorkloadAdviceService.DescribeUptime(profileSnap,true).Contains("cân nhắc khởi động lại"),"Long uptime with measured heat advises save/review, not auto shutdown");
Assert(WorkloadAdviceService.PollInterval(500,true,false,false)==5000&&WorkloadAdviceService.PollInterval(1000,true,false,true)==2000&&WorkloadAdviceService.PollInterval(500,true,true,false)==500&&WorkloadAdviceService.PollInterval(500,false,false,false)==500,"Eco polling retains responsive foreground and user off switch");

// Cloud AI uses synthetic HTTP only: no keys, no outbound network, no system actions.
using(var fake=new AiFixtureHandler(r=>r.RequestUri!.Query.Contains("pageToken")
    ? """{"models":[{"name":"models/gemini-b","supportedGenerationMethods":["generateContent"]}]}"""
    : """{"models":[{"name":"models/gemini-a","supportedGenerationMethods":["generateContent"]},{"name":"models/embed","supportedGenerationMethods":["embedContent"]}],"nextPageToken":"p 2"}"""))
using(var ai=new CloudAiClient(fake))
{
    var listed=await ai.ListModelsAsync(CloudAiProvider.Gemini,"test-key",CancellationToken.None);
    Assert(listed.SequenceEqual(new[]{"gemini-a","gemini-b"})&&fake.Count==2,"Gemini catalog follows all pages and filters generation capability");
    Assert(fake.LastUri.Contains("pageToken=p%202")&&fake.LastKey=="test-key"&&!fake.LastUri.Contains("test-key"),"Gemini key header only; cursor encoded");
}
using(var fake=new AiFixtureHandler(r=>r.RequestUri!.Query.Contains("after")
    ? """{"data":[{"id":"claude-b"}],"has_more":false}"""
    : """{"data":[{"id":"claude-a"}],"has_more":true,"last_id":"claude-a"}"""))
using(var ai=new CloudAiClient(fake))
{
    Assert((await ai.ListModelsAsync(CloudAiProvider.Claude,"test-key",CancellationToken.None)).Count==2&&fake.Count==2&&fake.LastKey=="test-key","Claude follows cursor and separate credential header");
}
using(var fake=new AiFixtureHandler(_=>"""{"data":[{"id":"gpt-a"},{"id":"gpt-a"}],"has_more":false}"""))
using(var ai=new CloudAiClient(fake))
{
    Assert((await ai.ListModelsAsync(CloudAiProvider.OpenAI,"test-key",CancellationToken.None)).SequenceEqual(new[]{"gpt-a"})&&fake.LastKey=="Bearer test-key","OpenAI exact catalog, dedup and Bearer auth");
}
using(var fake=new AiFixtureHandler(_=>"""{"data":[{"id":"groq-a"}]}"""))
using(var ai=new CloudAiClient(fake))
{
    Assert((await ai.ListModelsAsync(CloudAiProvider.Groq,"test-key",CancellationToken.None)).Single()=="groq-a"&&fake.LastUri.StartsWith("https://api.groq.com/"),"Groq uses its own endpoint");
}
var committedTurns=new List<CloudAiTurn>{new("user","Previous question"),new("assistant","Previous response")};
var changedModel=CloudAiClient.PrepareTurns(committedTurns,"old-model","new-model","Next question");
Assert(changedModel.Count==1&&changedModel[0].Text=="Next question"&&committedTurns.Count==2,
    "Model boundary prepares new request without mutating prior chat on decline/failure");
var sameModel=CloudAiClient.PrepareTurns(committedTurns,"old-model","old-model","Next question");
Assert(sameModel.Count==3&&sameModel[0].Text=="Previous question"&&committedTurns.Count==2,
    "Same model includes prior context without changing committed state before success");
var longContext=Enumerable.Range(0,20).SelectMany(i=>new[]{new CloudAiTurn("user","Q"+i),new CloudAiTurn("assistant",new string('x',2000))}).ToList();
var bounded=CloudAiClient.PrepareTurns(longContext,"m","m","Latest");
Assert(bounded.Count<=21&&bounded.Sum(t=>t.Text.Length)<=32000&&bounded[0].Role=="user"&&bounded[^1].Text=="Latest"&&longContext.Count==40,
    "Chat context removes whole old pairs while preserving original history");

var aiTurns=new[]{new CloudAiTurn("user","Nhiệt độ CPU?")};
foreach(var provider in Enum.GetValues<CloudAiProvider>())
{
    string answer=provider switch{
        CloudAiProvider.Gemini=>"""{"candidates":[{"content":{"parts":[{"thought":true,"text":"hidden"},{"text":"Tiếng Việt"}]}}]}""",
        CloudAiProvider.Claude=>"""{"content":[{"type":"text","text":"Tiếng Việt"}]}""",
        _=>"""{"choices":[{"message":{"content":"Tiếng Việt"}}]}"""};
    using var fake=new AiFixtureHandler(_=>answer);
    using var ai=new CloudAiClient(fake);
    var result=await ai.AskAsync(provider,"test-key","model-a",aiTurns,CancellationToken.None);
    Assert(result=="Tiếng Việt"&&fake.Count==1&&(fake.LastBody.Contains("model-a")== (provider!=CloudAiProvider.Gemini))&&!fake.LastBody.Contains("test-key")&&!fake.LastBody.Contains("tool_calls"),$"{provider}: one text-only request, native response extraction, no key or tool payload");
}
using(var fake=new AiFixtureHandler(_=>"""{"data":[{"id":"repeat"}],"has_more":true,"last_id":"repeat"}"""))
using(var ai=new CloudAiClient(fake))
{
    bool rejected=false;try{await ai.ListModelsAsync(CloudAiProvider.OpenAI,"test-key",CancellationToken.None);}catch(CloudAiException){rejected=true;}
    Assert(rejected&&fake.Count==2,"Repeated catalog cursor rejects partial result");
}
using(var fake=new AiFixtureHandler(_=>"""{"secret":"test-key"}""",System.Net.HttpStatusCode.Unauthorized))
using(var ai=new CloudAiClient(fake))
{
    bool safe=false;try{await ai.AskAsync(CloudAiProvider.OpenAI,"test-key","model-a",aiTurns,CancellationToken.None);}catch(CloudAiException ex){safe=ex.Message.Contains("401")&&!ex.Message.Contains("test-key");}
    Assert(safe&&fake.Count==1,"401 reports status without key or raw response; no retry");
}
using(var fake=new AiFixtureHandler(_=>new string('x',2*1024*1024+1)))
using(var ai=new CloudAiClient(fake))
{
    bool rejected=false;try{await ai.ListModelsAsync(CloudAiProvider.Groq,"test-key",CancellationToken.None);}catch(CloudAiException){rejected=true;}
    Assert(rejected,"Oversized response safely rejected");
}
using(var fake=new AiFixtureHandler(_=>"{}"))
using(var ai=new CloudAiClient(fake))
{
    bool invalid=false;try{await ai.AskAsync(CloudAiProvider.Gemini,"test-key","../bad",aiTurns,CancellationToken.None);}catch(CloudAiException){invalid=true;}
    Assert(invalid&&fake.Count==0,"Unsafe model path rejected before HTTP");
    invalid=false;try{await ai.AskAsync(CloudAiProvider.OpenAI,"bad\r\nkey","model-a",aiTurns,CancellationToken.None);}catch(CloudAiException){invalid=true;}
    Assert(invalid&&fake.Count==0,"Invalid key rejected before HTTP");
    invalid=false;try{await ai.AskAsync(CloudAiProvider.OpenAI,"test-key","model-a",new[]{new CloudAiTurn("system","not allowed")},CancellationToken.None);}catch(CloudAiException){invalid=true;}
    Assert(invalid&&fake.Count==0,"Untrusted role cannot become system message");
}

// AI local-navigation and redacted telemetry: no Windows action or network executed.
Assert(LocalAiActionPlan.Available.Count==7&&LocalAiActionPlan.Available.All(LocalAiActionPlan.IsAllowed),"Seven reviewed local tool destinations");
Assert(LocalAiActionPlan.FromUserInput("Mở CPU")?.TabIndex==1&&LocalAiActionPlan.FromUserInput("open processes")?.Action==JarvisActionType.OpenProcessTools,"Vietnamese and English exact local action aliases");
Assert(LocalAiActionPlan.FromUserInput("không mở CPU")==null&&LocalAiActionPlan.FromUserInput("mở CPU?")==null&&LocalAiActionPlan.FromUserInput("mở cpu; tắt máy")==null&&LocalAiActionPlan.FromUserInput("mở cpu\nmở cảm biến")==null,"Negation, questions, chained commands are never interpreted");
Assert(LocalAiActionPlan.FromUserInput("shutdown -f")==null&&LocalAiActionPlan.FromUserInput("powershell")==null&&!LocalAiActionPlan.IsAllowed(new(JarvisActionType.ElevateAdmin,-1,"x","x")),"No shell, shutdown execution or elevation on local plan");
var previewNow=DateTime.Now;
var privacyFixture=new HardwareSnapshot{Timestamp=previewNow,Cpu=new CpuInfo{Name="PRIVATE_CPU_NAME",PackageTempC=58,TotalLoadPercent=10},Memory=new MemoryInfo{TotalGb=8,LoadPercent=35},Motherboard=new MotherboardInfo{ComputerName="PRIVATE_PC_NAME",SerialNumber="PRIVATE_SERIAL",Uptime=TimeSpan.FromHours(33)},TopProcesses=new(){new(){Name="PRIVATE_PROCESS",Pid=123}},Fans=new(){new(){HardwareType="GpuNvidia",Name="PRIVATE_GPU_FAN",Rpm=1800}},Drives=new(){new(){SerialNumber="PRIVATE_DISK",TempC=42}}};
string preview=LocalAiSnapshotPreview.Build(privacyFixture,previewNow,true)!;
Assert(preview.Contains("58 °C")&&preview.Contains("8 GB")&&preview.Contains("42 °C")&&!preview.Contains("PRIVATE_")&&!preview.Contains("1800 RPM"),"Preview only whitelisted measurements, no identifiers or GPU fan mislabeled");
Assert(LocalAiSnapshotPreview.Build(privacyFixture,previewNow.AddSeconds(31),true)==null&&LocalAiSnapshotPreview.Build(privacyFixture,previewNow.AddSeconds(-1),true)==null,"Stale and future snapshot not shared");
Assert(LocalAiSnapshotPreview.Build(new HardwareSnapshot{Timestamp=previewNow},previewNow,true)==null,"Empty readings never presented as zero measurements");
privacyFixture.Cpu.PackageTempC=float.PositiveInfinity;privacyFixture.Cpu.TotalLoadPercent=-1;privacyFixture.Memory.LoadPercent=101;
preview=LocalAiSnapshotPreview.Build(privacyFixture,previewNow,false)!;
Assert(preview.Contains("unavailable")&&!preview.Contains("Infinity")&&!preview.Contains("101%")&&!preview.Contains("-1%"),"Invalid readings shown unavailable rather than fabricated");

// SysPulse Connect: actual encrypted loopback sockets only, never user data or LAN.
Assert(LanFileTransfer.IsPrivate(System.Net.IPAddress.Parse("192.168.1.20"))&&LanFileTransfer.IsPrivate(System.Net.IPAddress.Parse("10.0.0.2"))&&!LanFileTransfer.IsPrivate(System.Net.IPAddress.Parse("8.8.8.8"))&&!LanFileTransfer.IsPrivate(System.Net.IPAddress.Loopback),"LAN endpoint scope; loopback fixture opt-in only");
Assert(LanFileTransfer.ValidName("Ảnh thử.jpg")&&!LanFileTransfer.ValidName("../secret")&&!LanFileTransfer.ValidName(@"..\secret")&&!LanFileTransfer.ValidName("CON.txt")&&!LanFileTransfer.ValidName("bad:stream"),"Filename traversal, ADS and device names rejected");
bool invalidPair=false;
try{LanFileTransfer.DecodeTicket("SP1:not-base64");}catch(InvalidDataException){invalidPair=true;}
Assert(invalidPair,"Malformed pairing rejected");
string lanRoot=Path.Combine(Path.GetTempPath(),"syspulse-lan-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(lanRoot);
try
{
    string inputPath=Path.Combine(lanRoot,"fixture.bin"),outputPath=Path.Combine(lanRoot,"received.bin");
    byte[] payload=System.Security.Cryptography.RandomNumberGenerator.GetBytes(256*1024);
    File.WriteAllBytes(inputPath,payload);
    using(var session=new LanReceiveSession(System.Net.IPAddress.Loopback,true))
    using(var cts=new CancellationTokenSource(TimeSpan.FromSeconds(20)))
    {
        string code=LanFileTransfer.EncodeTicket(session.Ticket);
        Assert(LanFileTransfer.DecodeTicket(code,true)==session.Ticket,"One-time code roundtrip and cryptographic identity");
        bool offered=false;
        var receive=session.ReceiveAsync((offer,_)=>{offered=offer.Name=="fixture.bin"&&offer.Size==payload.Length&&offer.Token=="";return Task.FromResult<string?>(outputPath);},null,cts.Token);
        var send=LanFileTransfer.SendAsync(code,inputPath,null,cts.Token,true);
        try{await Task.WhenAll(send,receive);}
        catch{Console.WriteLine($"TLS sender: {send.Exception}; receiver: {receive.Exception}");throw;}
        Assert(await receive==outputPath&&offered&&File.ReadAllBytes(outputPath).SequenceEqual(payload),"Actual TLS loopback transfer, explicit receiver approval and exact file content");
        bool oneTime=false;try{await session.ReceiveAsync((_,_)=>Task.FromResult<string?>(null),null,cts.Token);}catch(InvalidOperationException){oneTime=true;}
        Assert(oneTime,"Pairing enforces one connection/session");
    }
    using(var session=new LanReceiveSession(System.Net.IPAddress.Loopback,true))
    using(var cts=new CancellationTokenSource(TimeSpan.FromSeconds(20)))
    {
        var recv=session.ReceiveAsync((_,_)=>Task.FromResult<string?>(outputPath),null,cts.Token);
        bool refused=false;try{await LanFileTransfer.SendAsync(LanFileTransfer.EncodeTicket(session.Ticket),inputPath,null,cts.Token,true);}catch(IOException){refused=true;}
        Assert(refused&&await recv==null&&File.ReadAllBytes(outputPath).SequenceEqual(payload),"Existing destination never overwritten");
    }
    using(var session=new LanReceiveSession(System.Net.IPAddress.Loopback,true))
    using(var cts=new CancellationTokenSource(TimeSpan.FromSeconds(20)))
    {
        var recv=session.ReceiveAsync((_,_)=>Task.FromResult<string?>(null),null,cts.Token);
        bool refused=false;try{await LanFileTransfer.SendAsync(LanFileTransfer.EncodeTicket(session.Ticket),inputPath,null,cts.Token,true);}catch(IOException){refused=true;}
        Assert(refused&&await recv==null,"Receiver decline halts transfer");
    }
    using(var session=new LanReceiveSession(System.Net.IPAddress.Loopback,true))
    using(var cts=new CancellationTokenSource(TimeSpan.FromSeconds(20)))
    {
        bool offered=false;
        var bad=session.Ticket with{Token=new string('0',32)};
        var recv=session.ReceiveAsync((_,_)=>{offered=true;return Task.FromResult<string?>(null);},null,cts.Token);
        bool refused=false;try{await LanFileTransfer.SendAsync(LanFileTransfer.EncodeTicket(bad),inputPath,null,cts.Token,true);}catch{refused=true;}
        bool rejected=false;try{await recv;}catch{rejected=true;}
        Assert(refused&&rejected&&!offered,"Wrong token rejected before receiver consent");
    }
    using(var session=new LanReceiveSession(System.Net.IPAddress.Loopback,true))
    using(var cts=new CancellationTokenSource(TimeSpan.FromSeconds(20)))
    {
        bool offered=false;var wrong=session.Ticket with{CertificateSha256=new string('0',64)};
        var recv=session.ReceiveAsync((_,_)=>{offered=true;return Task.FromResult<string?>(null);},null,cts.Token);
        bool refused=false;try{await LanFileTransfer.SendAsync(LanFileTransfer.EncodeTicket(wrong),inputPath,null,cts.Token,true);}catch{refused=true;}
        bool rejected=false;try{await recv;}catch{rejected=true;}
        Assert(refused&&rejected&&!offered,"Certificate fingerprint mismatch rejects connection and metadata");
    }
    using(var session=new LanReceiveSession(System.Net.IPAddress.Loopback,true))
    using(var cts=new CancellationTokenSource(TimeSpan.FromSeconds(20)))
    {
        var badPath=Path.Combine(lanRoot,"bad-integrity.bin");
        var recv=session.ReceiveAsync((_,_)=>Task.FromResult<string?>(badPath),null,cts.Token);
        using var tcp=new System.Net.Sockets.TcpClient();await tcp.ConnectAsync(System.Net.IPAddress.Loopback,session.Ticket.Port,cts.Token);
        using var ssl=new System.Net.Security.SslStream(tcp.GetStream(),false,(_,cert,_,_)=>cert!=null&&Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(cert.GetRawCertData()))==session.Ticket.CertificateSha256);
        await ssl.AuthenticateAsClientAsync(new System.Net.Security.SslClientAuthenticationOptions{TargetHost="SysPulseConnect"},cts.Token);
        await LanFileTransfer.WriteFrame(ssl,new LanOffer(session.Ticket.Token,"fake.bin",3,new string('0',64)),cts.Token);
        var accept=await LanFileTransfer.ReadFrame<LanReply>(ssl,cts.Token);
        if(accept.Accepted){await ssl.WriteAsync(new byte[]{1,2,3},cts.Token);await ssl.FlushAsync(cts.Token);}
        bool rejected=false;try{await recv;}catch(IOException){rejected=true;}
        Assert(rejected&&!File.Exists(badPath)&&!Directory.EnumerateFiles(lanRoot,"*.part").Any(),"Hash mismatch discards incomplete temp and never commits file");
    }
    using(var session=new LanReceiveSession(System.Net.IPAddress.Loopback,true))
    using(var cts=new CancellationTokenSource())
    {
        var recv=session.ReceiveAsync((_,_)=>Task.FromResult<string?>(null),null,cts.Token);
        cts.Cancel();bool cancelled=false;try{await recv;}catch(OperationCanceledException){cancelled=true;}
        Assert(cancelled,"Cancellation closes waiting listener");
    }
}
finally{Directory.Delete(lanRoot,true);}

// UDP discovery is never authorization. Loopback fixture verifies actual query/reply.
var discoveryTicket=new LanTicket("192.168.1.3",5555,new string('A',64),new string('B',32));
string discoveryQuery=LanDiscovery.NewQuery();
string discoveryReply=LanDiscovery.ReplyFor(discoveryQuery,discoveryTicket)!;
Assert(!discoveryReply.Contains(discoveryTicket.Token)&&LanDiscovery.ReplyFor("unrelated",discoveryTicket)==null,"Discovery response omits pairing secret and ignores other protocols");
var discovered=LanDiscovery.ParseReply(discoveryReply,discoveryQuery,System.Net.IPAddress.Parse("192.168.1.3"));
Assert(discovered!=null&&discovered.Matches(discoveryTicket)&&!discovered.Matches(discoveryTicket with{Port=5556})&&!discovered.Matches(discoveryTicket with{CertificateSha256=new string('C',64)}),"Discovered device must match separately supplied full ticket");
Assert(LanDiscovery.ParseReply(discoveryReply,LanDiscovery.NewQuery(),System.Net.IPAddress.Parse("192.168.1.3"))==null&&LanDiscovery.ParseReply(discoveryReply,discoveryQuery,System.Net.IPAddress.Parse("8.8.8.8"))==null,"Discovery rejects wrong nonce and public source");
Assert(LanDiscovery.SameSubnet(System.Net.IPAddress.Parse("192.168.1.3"),System.Net.IPAddress.Parse("192.168.1.9"),System.Net.IPAddress.Parse("255.255.255.0"))&&!LanDiscovery.SameSubnet(System.Net.IPAddress.Parse("192.168.1.3"),System.Net.IPAddress.Parse("192.168.2.9"),System.Net.IPAddress.Parse("255.255.255.0")),"Discovery scoped to chosen subnet");
using(var responder=new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback,0)))
using(var seeker=new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback,0)))
using(var discoverCts=new CancellationTokenSource(TimeSpan.FromSeconds(10)))
{
    var mask=System.Net.IPAddress.Parse("255.0.0.0");
    var replyLoop=LanDiscovery.RespondAsync(responder,discoveryTicket,System.Net.IPAddress.Loopback,mask,discoverCts.Token,true);
    var peers=await LanDiscovery.FindCoreAsync(seeker,(System.Net.IPEndPoint)responder.Client.LocalEndPoint!,System.Net.IPAddress.Loopback,mask,discoverCts.Token,true);
    Assert(peers.Count==1&&peers[0].Port==5555&&peers[0].CertificateSha256==discoveryTicket.CertificateSha256,"Actual UDP loopback query and nonce-bound response");
    discoverCts.Cancel();try{await replyLoop;}catch(OperationCanceledException){}
}

// PC-to-PC short code: independently read certificate prefix plus one-use PIN.
var samplePeer=new LanPeer(System.Net.IPAddress.Parse("192.168.1.7"),5555,new string('A',64));
string shortCode=LanFileTransfer.ShortCode(samplePeer.CertificateSha256,"01234567");
var shortTicket=LanFileTransfer.FromShortCode(samplePeer,shortCode);
Assert(shortCode=="AAAA-AAAA-AAAA-01234567"&&shortTicket.Token=="PIN:01234567","Short code includes certificate prefix and 8-digit PIN");
bool wrongPrefix=false;try{LanFileTransfer.FromShortCode(samplePeer,"BBBB-AAAA-AAAA-01234567");}catch(InvalidDataException){wrongPrefix=true;}
Assert(wrongPrefix,"Mismatched discovered certificate prefix rejected before connection");
Assert(LanFileTransfer.TokenMatches(new string('B',32),"01234567","PIN:01234567")&&!LanFileTransfer.TokenMatches(new string('B',32),"01234567","PIN:01234568"),"Short PIN match is exact and full SP1 token remains separate");
string shortRoot=Path.Combine(Path.GetTempPath(),"syspulse-short-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(shortRoot);
try
{
    var inputFile=Path.Combine(shortRoot,"input.bin");var dest=Path.Combine(shortRoot,"out.bin");File.WriteAllBytes(inputFile,new byte[]{9,8,7});
    using(var session=new LanReceiveSession(System.Net.IPAddress.Loopback,true))
    using(var cts=new CancellationTokenSource(TimeSpan.FromSeconds(20)))
    {
        var peer=new LanPeer(System.Net.IPAddress.Loopback,session.Ticket.Port,session.Ticket.CertificateSha256);
        var recv=session.ReceiveAsync((_,_)=>Task.FromResult<string?>(dest),null,cts.Token);
        var send=LanFileTransfer.SendShortAsync(peer,session.PairingShortCode,inputFile,null,cts.Token,true);
        try{await Task.WhenAll(send,recv);}catch{Console.WriteLine($"Short sender: {send.Exception}; receiver: {recv.Exception}");throw;}
        Assert(await recv==dest&&File.ReadAllBytes(dest).SequenceEqual(new byte[]{9,8,7}),"Actual TLS PC short pairing transfer byte-for-byte");
    }
    using(var session=new LanReceiveSession(System.Net.IPAddress.Loopback,true))
    using(var cts=new CancellationTokenSource(TimeSpan.FromSeconds(20)))
    {
        bool offered=false;var peer=new LanPeer(System.Net.IPAddress.Loopback,session.Ticket.Port,session.Ticket.CertificateSha256);
        var recv=session.ReceiveAsync((_,_)=>{offered=true;return Task.FromResult<string?>(null);},null,cts.Token);
        var wrong=session.PairingShortCode[..^1]+(session.PairingShortCode[^1]=='9'?"8":"9");
        bool refused=false,receiverRejected=false;
        try{await LanFileTransfer.SendShortAsync(peer,wrong,inputFile,null,cts.Token,true);}catch{refused=true;}
        try{await recv;}catch{receiverRejected=true;}
        Assert(refused&&receiverRejected&&!offered,"Wrong short PIN rejected before consent; one session consumed");
    }
}
finally{Directory.Delete(shortRoot,true);}
// Non-finite provider values are missing, not zero or an export failure.
Assert(TelemetryValues.Finite(float.PositiveInfinity)==null && TelemetryValues.Finite(float.NaN)==null &&
       TelemetryValues.Finite(float.NegativeInfinity)==null && TelemetryValues.Finite(0f)==0f,
       "Finite telemetry preserves real zero and rejects invalid floats");
Assert(TelemetryValues.Finite(double.PositiveInfinity)==null && TelemetryValues.Finite(double.NaN)==null &&
       TelemetryValues.Finite(0d)==0d,"Finite telemetry preserves real zero and rejects invalid doubles");
var badTelemetry = new HardwareSnapshot {
    Cpu=new CpuInfo { PackageTempC=float.PositiveInfinity, TotalLoadPercent=0f },
    Memory=new MemoryInfo { UsedGb=double.NaN, TotalGb=8d },
    CpuTempHistory=new[]{58f,float.NaN,0f},
    AllSensors=new(){new SensorEntry{Value=null,Min=float.NegativeInfinity,Max=float.PositiveInfinity}}
};
using (var reportJson=JsonDocument.Parse(TelemetryValues.SerializeReport(badTelemetry)))
{
    var r=reportJson.RootElement;
    Assert(r.GetProperty("Cpu").GetProperty("PackageTempC").ValueKind==JsonValueKind.Null &&
           r.GetProperty("Cpu").GetProperty("TotalLoadPercent").GetSingle()==0f &&
           r.GetProperty("Memory").GetProperty("UsedGb").ValueKind==JsonValueKind.Null &&
           r.GetProperty("CpuTempHistory")[1].ValueKind==JsonValueKind.Null &&
           r.GetProperty("CpuTempHistory")[2].GetSingle()==0f &&
           r.GetProperty("AllSensors")[0].GetProperty("Min").ValueKind==JsonValueKind.Null,
           "Standards-compliant JSON report keeps keys and values while invalid observations are null");
}
Assert(FormattingHelper.FormatTempShort(float.PositiveInfinity,false)=="--" &&
       FormattingHelper.FormatPercent(float.NegativeInfinity)=="--" &&
       FormattingHelper.FormatPercent(double.PositiveInfinity)=="--" &&
       FormattingHelper.FormatClock(float.NaN)=="--" &&
       FormattingHelper.FormatNetSpeed(float.PositiveInfinity)=="--" &&
       FormattingHelper.FormatPercent(0f)=="0%",
       "Presentation hides invalid values without hiding measured zero");
var invalidCsvPath=Path.Combine(Path.GetTempPath(),"syspulse-nonfinite-"+Guid.NewGuid()+".csv");
try
{
    using(var log=new CsvLoggerService())
    {
        log.Start(invalidCsvPath);
        log.Append(new HardwareSnapshot { Network=new NetworkInfo { DownloadBytesPerSec=float.PositiveInfinity, UploadBytesPerSec=0f }});
        log.Stop();
    }
    var cells=File.ReadAllLines(invalidCsvPath)[1].Split(',');
    Assert(cells.Length==14 && cells[7]=="" && cells[8]=="" && cells[12]=="" && cells[13]=="0",
           "CSV blanks unavailable RAM and invalid network while retaining measured zero");
}
finally { File.Delete(invalidCsvPath); }
Assert(FormattingHelper.OnOff(true,true)=="Bật" && FormattingHelper.OnOff(false,true)=="Tắt" &&
       FormattingHelper.OnOff(true,false)=="On" && FormattingHelper.OnOff(false,false)=="Off",
       "VI/EN toggle states are localized consistently");
Assert(FormattingHelper.SensorTypeLabel("Fan",true)=="Quạt" && FormattingHelper.SensorTypeLabel("Temperature",true)=="Nhiệt độ" &&
       FormattingHelper.SensorTypeLabel("Fan",false)=="Fan" && FormattingHelper.SensorTypeLabel("VendorSpecial",true)=="VendorSpecial",
       "Known sensor category labels translated while vendor-provided identifiers stay verbatim");
Assert(FormattingHelper.DriveHealthLabel("Unknown",true)=="Chưa xác minh" &&
       FormattingHelper.DriveHealthLabel("Healthy",true)=="Tốt" && FormattingHelper.DriveHealthLabel("Warning",false)=="Warning" &&
       FormattingHelper.DriveHealthLabel("Vendor status",true)=="Vendor status",
       "Drive health wording preserves diagnostic uncertainty and unknown vendor text");
Assert(FormattingHelper.YesNo(null,true)=="Chưa xác minh" && FormattingHelper.YesNo(false,true)=="Không" &&
       FormattingHelper.YesNo(true,false)=="Yes","Localized nullable flag distinguishes false from unknown");
var originalCulture=System.Globalization.CultureInfo.CurrentCulture;
try
{
    System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
    Assert(FormattingHelper.MonthTitle(new DateTime(2027,1,1),false)=="January 2027" &&
           FormattingHelper.MonthTitle(new DateTime(2027,1,1),true)=="Tháng 1 / 2027",
           "Month display follows the selected application language instead of OS culture");
}
finally { System.Globalization.CultureInfo.CurrentCulture=originalCulture; }
// Time-aware session history: no interpolation through sleep, missing sensors or changed source.
var hist=new ThermalTrendTracker();
var ht=new DateTime(2027,1,1,0,0,0,DateTimeKind.Utc);
ThermalObservation Hist(int seconds,float? temp,float? load=10,string src="CPU")
    =>hist.Observe(ht.AddSeconds(seconds),ht.AddSeconds(seconds),src,temp,load,75,88,1000);
Hist(0,60);Hist(1,80);var histBefore=Hist(2,90,15);
Assert(histBefore.Windows.Count==3&&histBefore.Windows[0].Samples==3&&histBefore.Windows[0].CoveredSeconds==2&&
       histBefore.Windows[0].MinC==60&&Math.Abs(histBefore.Windows[0].AverageC!.Value-76.6667f)<.01f&&histBefore.Windows[0].MaxC==90,
       "Thermal history summarizes actual per-minute samples and observed intervals");
var histMissing=Hist(3,null);var histAfter=Hist(20,60);
Assert(!histMissing.Valid&&histMissing.Windows[0].Samples==3&&histAfter.Windows[0].CoveredSeconds==2&&
       histAfter.Windows[0].Gaps==1&&histAfter.Windows[0].Samples==4,
       "Missing telemetry breaks intervals but retains measured history and one gap; no sleep interpolation");
Assert(Hist(20,60).Windows[0].Samples==4,"Duplicate sensor sample does not inflate history");
Assert(Hist(21,65,10,"other").Windows[0].Samples==1,"Changed source starts a separate temperature baseline");
var lowWarmTrack=new ThermalTrendTracker(); ThermalObservation lowWarmResult=new();
for(int i=0;i<=65;i++)lowWarmResult=lowWarmTrack.Observe(ht.AddSeconds(i),ht.AddSeconds(i),"CPU",80,10,75,88,1000);
Assert(lowWarmResult.Level==2&&lowWarmResult.LowLoadWarmSeconds>=60&&lowWarmResult.Windows[0].LowLoadWarmSeconds>=60&&
       ThermalAdviser.Status(lowWarmResult,true).Contains("tải thấp")&&ThermalAdviser.Recommendation(lowWarmResult,false,"CPU").Contains("dust"),
       "Warm CPU at confirmed low load triggers maintenance advice, not a fabricated fault");
var highTrack=new ThermalTrendTracker();ThermalObservation highWarm=new();
for(int i=0;i<=65;i++)highWarm=highTrack.Observe(ht.AddSeconds(i),ht.AddSeconds(i),"CPU",80,95,75,88,1000);
Assert(highWarm.Level==1&&highWarm.LowLoadWarmSeconds==0&&highWarm.Windows[0].HighLoadWarmSeconds>=60,
       "Heat at verified high load is monitored without premature low-load cooling claim");
var unknownLoadTrack=new ThermalTrendTracker();ThermalObservation unknownWarm=new();
for(int i=0;i<=65;i++)unknownWarm=unknownLoadTrack.Observe(ht.AddSeconds(i),ht.AddSeconds(i),"CPU",80,null,75,88,1000);
Assert(unknownWarm.Level==1&&unknownWarm.Windows[0].LoadKnownSeconds==0&&unknownWarm.LowLoadWarmSeconds==0,
       "Missing load cannot be treated as low load");
var briefLow=new ThermalTrendTracker();ThermalObservation briefLowEnd=new();
for(int i=0;i<=7;i++)briefLowEnd=briefLow.Observe(ht.AddSeconds(i),ht.AddSeconds(i),"CPU",90,i==0?10:90,75,88,1000);
Assert(briefLowEnd.Episodes==1&&briefLowEnd.LowLoadEpisodes==0,"A single low-load sample at heat onset does not classify the episode as low-load");
for(int i=66;i<=100;i++)lowWarmResult=lowWarmTrack.Observe(ht.AddSeconds(i),ht.AddSeconds(i),"CPU",55,10,75,88,1000);
Assert(lowWarmResult.Level==0&&lowWarmResult.RecoverySeconds>=30&&ThermalAdviser.Status(lowWarmResult,false).Contains("Recovered"),"Thirty seconds measured cooling confirms recovery");
Assert(ThermalAdviser.Status(lowWarmResult,true,false).Contains("Chưa có")&&ThermalAdviser.WindowMetrics(lowWarmResult,1440,true,false).Contains("/ 1440 phút"),
       "Stale status never implies current recovery; partial session displayed against requested 24h");
var boundedThermalHistory=new ThermalTrendTracker();ThermalObservation bd=new();
for(int i=0;i<=1500;i++){var at=ht.AddMinutes(i);bd=boundedThermalHistory.Observe(at,at,"CPU",55,15,75,88,15000);}
Assert(bd.Windows[2].Samples<=1440&&bd.Windows[1].Samples<=60&&bd.Windows[0].Samples<=15&&bd.Windows[2].CoveredSeconds<=86400,
       "Per-minute history bounded to 24h, 1h and 15min regardless of session length");
var diskHistory=new ThermalTrendTracker();var diskPeak=diskHistory.Observe(ht,ht,"disk",62,80,52,60,1000);
var diskSnapshot=new HardwareSnapshot{DriveThermal=diskPeak,Drives=new(){new(){Name="Disk fixture",TempC=62}}};
var diskAlertBrain=new JarvisAssistantService();
var diskPulse=diskAlertBrain.EvaluateProactiveAlerts(diskSnapshot,jSettingsVi,ht);
Assert(diskPeak.Level==1&&!diskPulse.Any(a=>a.Key=="disk-crit"),
       "A brief storage heat peak does not generate a critical trend alert");
// Maintenance evidence, pressure continuity and missing/ambiguous diagnostic states.
Assert(!MaintenanceAdvisor.ValidMemory(new MemoryInfo{TotalGb=8,UsedGb=5,LoadPercent=101}) &&
       MaintenanceAdvisor.ValidMemory(new MemoryInfo{TotalGb=8,UsedGb=0,LoadPercent=0}),
       "RAM uses bounded actual values, preserves real zero");
Assert(MaintenanceAdvisor.StorageLevel(new StorageDriveInfo{HealthStatus="Pred Fail"})==MaintenanceLevel.Critical &&
       MaintenanceAdvisor.StorageLevel(new StorageDriveInfo{HealthStatus="Error"})==MaintenanceLevel.Critical &&
       MaintenanceAdvisor.StorageLevel(new StorageDriveInfo{HealthStatus="Unknown"})==MaintenanceLevel.Unverified &&
       MaintenanceAdvisor.StorageLevel(new StorageDriveInfo{HealthStatus="Vendor unknown",RemainingLifePercent=-5})==MaintenanceLevel.Unverified,
       "SMART flags known failure and refuses unsupported or invalid evidence");
Assert(new BatteryInfo{DesignCapacityMwh=50000,FullChargeCapacityMwh=0}.WearLevelPercent==null &&
       new BatteryInfo{ExplicitWearLevelPercent=double.PositiveInfinity}.WearLevelPercent==null,
       "Missing or invalid battery capacity never becomes fabricated 100% wear");
var ramPressureFixture=new MemoryPressureTracker();
var pressureStart=DateTime.UtcNow;
var memPressureInput=new MemoryInfo{TotalGb=8,UsedGb=7.5,LoadPercent=94};
MemoryPressureObservation pressureResult=new();
for(int i=0;i<=121;i++)pressureResult=ramPressureFixture.Observe(pressureStart.AddSeconds(i),pressureStart.AddSeconds(i),memPressureInput,1000);
Assert(pressureResult.Valid && pressureResult.ContinuousHighSeconds>=120 && pressureResult.HighSeconds>=120,
       "RAM high pressure is measured over time rather than assuming physical failure");
var pressureMissing=ramPressureFixture.Observe(pressureStart.AddSeconds(122),pressureStart.AddSeconds(122),null,1000);
Assert(!pressureMissing.Valid&&pressureMissing.ContinuousHighSeconds==0&&pressureMissing.ObservedSeconds>0,
       "Missing RAM sample breaks continuous pressure but preserves observed history");
var maintenanceFixture=new HardwareSnapshot{Memory=memPressureInput,MemoryPressure=pressureResult,Drives=new(){new(){Name="Fixture SSD",HealthStatus="Pred Fail"}}};
maintenanceFixture.Timestamp=DateTime.Now;
var maintenanceRows=MaintenanceAdvisor.Assess(maintenanceFixture,true,false,DateTime.UtcNow);
Assert(maintenanceRows.Any(x=>x.Key=="ram"&&x.Level==MaintenanceLevel.Warning&&x.NextStep.Contains("Không kết luận thanh RAM hỏng")) &&
       maintenanceRows.Any(x=>x.Key=="board"&&x.Level==MaintenanceLevel.Unverified) &&
       maintenanceRows.Any(x=>x.Key.StartsWith("storage:")&&x.Level==MaintenanceLevel.Critical&&x.NextStep.Contains("Sao lưu")),
       "Maintenance findings show symptoms, unknown board readings and evidence-based backup advice");
var readOnlyMaintenance=new JarvisAssistantService().ProcessQuery("bảo trì máy, không tắt máy",maintenanceFixture,jSettingsVi,Array.Empty<ReminderItem>());
Assert(readOnlyMaintenance.DirectAction==JarvisActionType.None&&readOnlyMaintenance.Text.Contains("Sao lưu"),
       "Maintenance intent never directly starts power or other actions");
Assert(MaintenanceAdvisor.Assess(maintenanceFixture,false,false,DateTime.UtcNow.AddMinutes(2)).Single().Level==MaintenanceLevel.Unverified,
       "Stale snapshot never produces an overall healthy or fault assessment");
var historyPointTracker=new ThermalTrendTracker();
ThermalObservation graphFixture=new();
var graphStart=new DateTime(2027,1,1,1,0,0,DateTimeKind.Utc);
for(int i=0;i<=125;i++){var time=graphStart.AddSeconds(i);graphFixture=historyPointTracker.Observe(time,time,"CPU",55+i%5,20,75,88,1000);}
Assert(graphFixture.MinutePoints.Length>=2&&graphFixture.MinutePoints.All(x=>x.Samples>0&&x.MinC<=x.MeanC&&x.MeanC<=x.MaxC)&&graphFixture.WarningThresholdC==75,
       "Graph uses actual minute buckets with extrema and configured thresholds");
Assert(ThermalAdviser.CanConnect(graphFixture.MinutePoints[0],graphFixture.MinutePoints[1]) &&
       !ThermalAdviser.CanConnect(graphFixture.MinutePoints[0],new ThermalMinutePoint{AtUtc=graphFixture.MinutePoints[0].AtUtc.AddMinutes(2),Samples=60,CoveredSeconds=60}) &&
       !ThermalAdviser.CanConnect(graphFixture.MinutePoints[0],new ThermalMinutePoint{AtUtc=graphFixture.MinutePoints[0].AtUtc.AddMinutes(1),Samples=5,CoveredSeconds=4,Gaps=1}),
       "Graph joins only adjacent sufficiently covered minutes and breaks gaps");
var rawInventorySerial="TEST-SERIAL-PRIVATE-1369";
var oldRam=new HardwareIdentity("RAM","DIMM0","KIT-A","Fixture",8L*1024*1024*1024,HardwareIdentity.DigestSerial(rawInventorySerial));
var newRam=oldRam with { Model="KIT-B",SerialDigest=HardwareIdentity.DigestSerial("TEST-SERIAL-NEW") };
var secondRam=oldRam with {Slot="DIMM1"};
var sampleBaseline=new HardwareBaselineDocument{SavedUtc=DateTime.UtcNow,Items=new(){oldRam,secondRam},CompleteKinds=new(){"RAM"}};
HardwareInventoryScan InventoryScan(params HardwareIdentity[] items)=>new(){Items=items.ToList(),CompleteKinds=new(){"RAM"},ScannedUtc=DateTime.UtcNow};
Assert(HardwareBaselineComparer.Compare(sampleBaseline,InventoryScan(secondRam,oldRam)).Count==0,"Inventory reorder is not a hardware change");
var replaced=HardwareBaselineComparer.Compare(sampleBaseline,InventoryScan(newRam,secondRam));
Assert(replaced.Count==1&&replaced[0].Change=="Changed"&&replaced[0].Before?.Model=="KIT-A"&&replaced[0].After?.Model=="KIT-B",
       "Unique RAM slot replacement displays previous and current evidence");
Assert(HardwareBaselineComparer.Compare(sampleBaseline,new HardwareInventoryScan()).Count==0,"Incomplete categories never infer physical removal");
Assert(HardwareBaselineComparer.Compare(sampleBaseline,InventoryScan(secondRam)).Single().Change=="Removed","Complete scan identifies actually absent known slot");
Assert(HardwareBaselineComparer.Compare(sampleBaseline,InventoryScan(oldRam,secondRam,newRam with{Slot="DIMM2"})).Single().Change=="Added","Complete scan identifies added module");
Assert(HardwareBaselineComparer.Compare(sampleBaseline,InventoryScan(oldRam with{SerialDigest=""},secondRam)).Count==0&&
       !JsonSerializer.Serialize(sampleBaseline).Contains(rawInventorySerial)&&!oldRam.Display.Contains(rawInventorySerial),
       "Missing serial alone is not replacement, baseline stores hash and UI omits raw serial");
var fixturePath=Path.Combine(Path.GetTempPath(),"syspulse-baseline-"+Guid.NewGuid()+".json");
try
{
    HardwareInventoryScan response=InventoryScan(oldRam,secondRam);
    bool failProbe=false;var baselineMonitor=new HardwareBaselineMonitor(fixturePath,()=>failProbe?throw new InvalidDataException("fixture scan failure"):response);
    int notifications=0;baselineMonitor.ChangeDetected+=_=>notifications++;
    var scanClock=DateTime.UtcNow;
    void FinishBaseline(DateTime at)
    {
        for(int i=0;i<200;i++){baselineMonitor.Tick(at);if(!baselineMonitor.Busy)return;Thread.Sleep(5);}
        throw new Exception("Baseline fixture did not finish");
    }
    baselineMonitor.RequestScan();baselineMonitor.Tick(scanClock);FinishBaseline(scanClock);
    Assert(!File.Exists(fixturePath)&&baselineMonitor.SaveCurrentBaseline()&&File.Exists(fixturePath),"Initial baseline file requires explicit save");
    response=InventoryScan(newRam,secondRam);
    baselineMonitor.RequestScan();baselineMonitor.Tick(scanClock.AddSeconds(1));FinishBaseline(scanClock.AddSeconds(1));
    Assert(notifications==0&&baselineMonitor.ConfirmedChanges.Count==0,"One candidate scan does not alert");
    failProbe=true;baselineMonitor.Tick(scanClock.AddSeconds(13));FinishBaseline(scanClock.AddSeconds(13));
    Assert(baselineMonitor.Error=="scan"&&!baselineMonitor.CanSave&&notifications==0,"Failed confirmation scan cannot save previous sample or confirm a change");
    failProbe=false;baselineMonitor.RequestScan();baselineMonitor.Tick(scanClock.AddSeconds(14));FinishBaseline(scanClock.AddSeconds(14));
    Assert(notifications==0,"New successful probe after failure starts confirmation again");
    baselineMonitor.Tick(scanClock.AddSeconds(26));FinishBaseline(scanClock.AddSeconds(26));
    Assert(notifications==1&&baselineMonitor.ConfirmedChanges.Single().Change=="Changed","Two scans at least ten seconds apart produce one change alert");
    Assert(baselineMonitor.Acknowledge()&&baselineMonitor.Baseline!.Items.First().Model=="KIT-A","Acknowledgment preserves original baseline");
    Assert(baselineMonitor.SaveCurrentBaseline()&&baselineMonitor.Baseline!.Items.Any(x=>x.Model=="KIT-B")&&baselineMonitor.ConfirmedChanges.Count==0,
           "Accepting current inventory updates baseline explicitly and clears differences");
}
finally { foreach(var file in Directory.GetFiles(Path.GetDirectoryName(fixturePath)!,Path.GetFileName(fixturePath)+"*"))File.Delete(file); }
var hardwareIntentFixture=new HardwareSnapshot{HardwareBaselineAvailable=true,HardwareBaselineScanUtc=DateTime.UtcNow,HardwareChanges=new(){new("RAM","Changed","KIT-A","KIT-B")}};
var hardwareIntentResponse=new JarvisAssistantService().ProcessQuery("kiểm tra thay đổi phần cứng",hardwareIntentFixture,jSettingsVi,Array.Empty<ReminderItem>());
Assert(hardwareIntentResponse.DirectAction==JarvisActionType.None&&hardwareIntentResponse.Text.Contains("KIT-B"),"Pulse hardware comparison intent is read-only");
var upgradeFixture=new HardwareSnapshot{Memory=new MemoryInfo{TotalGb=16,FirmwareMemoryDeviceCount=2,FirmwareMaxCapacityGb=64,ModuleInventoryComplete=true,Modules=new(){
    new(){Slot="DIMM0",CapacityGb=8,MemoryType="DDR4",ReportedSpeedMhz=3200,ConfiguredSpeedMhz=2666},
    new(){Slot="DIMM1",CapacityGb=8,MemoryType="DDR4",ReportedSpeedMhz=2666,ConfiguredSpeedMhz=2666}}},
    Drives=new(){new(){Name="Fixture NVMe",SizeGb=1024,VerifiedBusType="NVMe"}}};
string upgradeVi=UpgradeAdvisor.Describe(upgradeFixture,true),upgradeEn=UpgradeAdvisor.Describe(upgradeFixture,false);
Assert(upgradeVi.Contains("64 GB")&&upgradeVi.Contains("chưa xác minh")&&upgradeEn.Contains("OEM maximum")&&upgradeEn.Contains("unverified"),"Firmware max must not be presented as verified OEM limit");
Assert(upgradeVi.Contains("3200 MHz / 2666 MHz")&&upgradeEn.Contains("lower shared speed")&&upgradeEn.Contains("Channel count cannot be inferred"),"Separate WMI module and configured speed; mixed speed caveat, no channel inference");
Assert(upgradeEn.Contains("1024 GB")&&upgradeEn.Contains("Verified bus: NVMe")&&upgradeEn.Contains("Installed capacity is not the supported maximum"),"Installed storage capacity is not OEM maximum; verified bus shown");
Assert(UpgradeAdvisor.Describe(new HardwareSnapshot(),false).Contains("Physical drive inventory unavailable.")&&
       !UpgradeAdvisor.Describe(new HardwareSnapshot(),false).Contains("0 GB"),"Missing upgrade data is unverified, not zero capacity");
var upgradeIntent=new JarvisAssistantService().ProcessQuery("Tôi muốn nâng cấp RAM",upgradeFixture,jSettingsVi,Array.Empty<ReminderItem>());
Assert(upgradeIntent.DirectAction==JarvisActionType.None&&upgradeIntent.Text==upgradeVi,"Pulse upgrade uses same read-only evidence");
var cloudErrorVi=new CloudAiException("HTTP 401: API key / authentication failed.");
Assert(cloudErrorVi.LocalizedMessage(true).Contains("Không xác thực")&&cloudErrorVi.LocalizedMessage(false).Contains("authentication"),"Cloud AI HTTP errors localize without raw provider body");
Assert(new CloudAiException("HTTP 503: provider request failed.").LocalizedMessage(true).Contains("HTTP 503")&&new CloudAiException("unexpected fixture secret").LocalizedMessage(true).Contains("Yêu cầu AI thất bại"),"Unknown cloud error is safe and localized");
Assert(FormattingHelper.VoiceStatusLabel("voice:standard-user",true).Contains("quyền người dùng thường")&&FormattingHelper.VoiceStatusLabel("voice:standard-user",false).Contains("standard user"),"Voice errors are language-specific without mixed UI text");
var enEvent=DiagnosticsService.EventLabel(new SystemErrorEntry{Source="Microsoft-Windows-WHEA-Logger",EventId="18"},false);
var viEvent=DiagnosticsService.EventLabel(new SystemErrorEntry{Source="Microsoft-Windows-WHEA-Logger",EventId="18"},true);
Assert(enEvent.Category=="WHEA hardware event"&&enEvent.Summary.Contains("not established")&&viEvent.Summary.Contains("chưa xác định"),"Bilingual event summary avoids invented hardware diagnosis");
var overlayFixture=new HardwareSnapshot{Drives=new(){new(){MediaType="SSD",TempC=38},new(){MediaType="HDD",TempC=55}}};
var overlaySettings=new AppSettings{Language="vi"};
var overlaySelect=new MetricSelection{RamUsage=true,DiskTemp=true,DiskAllDrives=false};
var tokens=FormattingHelper.BuildMetricTokens(overlayFixture,overlaySelect,overlaySettings,true);
Assert(tokens.Any(x=>x.Label=="RAM"&&x.Value=="--")&&tokens.Any(x=>x.Label=="HDD"&&x.Value.Contains("55"))&&!tokens.Any(x=>x.Label=="SSD"&&x.Value.Contains("55")),"Unknown RAM is not zero; hottest HDD is not mislabelled SSD");
Assert(FormattingHelper.DriveMetricLabel("Disk",true)=="Ổ đĩa"&&FormattingHelper.DriveMetricLabel("Disk",false)=="Drive","Unknown storage type is not guessed HDD");
bool ScanFails(int code,string output,string error="")
{
    try{SoftwareCatalogService.ParseVerifiedScan(SoftwareCatalogService.ReadKind.Upgrades,code,output,error);return false;}
    catch(SoftwareCatalogService.ScanException){return true;}
}
Assert(SoftwareCatalogService.ParseVerifiedScan(SoftwareCatalogService.ReadKind.Upgrades,0,"No applicable update found.","").Count==0,
    "Successful explicitly empty winget scan means no applicable upgrades, not all apps current");
Assert(ScanFails(-1,"No applicable update found.")&&ScanFails(0,"")&&ScanFails(0,"Unrecognized localized output")&&ScanFails(0,"No applicable update found.","Source unavailable"),
    "Nonzero, empty, unrecognized or source error never become verified empty scan");
bool cancelledScan=false;using(var cts=new CancellationTokenSource()){cts.Cancel();try{SoftwareCatalogService.ParseVerifiedScan(SoftwareCatalogService.ReadKind.Upgrades,0,"No applicable update found.","",cts.Token);}catch(OperationCanceledException){cancelledScan=true;}}
Assert(cancelledScan,"Cancelled winget read is not reclassified as success");
var queryState=new WingetReadState();
long oldGen=queryState.Begin(SoftwareCatalogService.ReadKind.Upgrades);
long newGen=queryState.Begin(SoftwareCatalogService.ReadKind.Installed);
Assert(!queryState.Complete(oldGen,new[]{new WingetSearchItem("Old","Fixture.Old","1","2")})&&queryState.Rows.Count==0&&queryState.Status==WingetReadState.Phase.Reading,
    "Late upgrade scan cannot overwrite newer installed-app request");
Assert(queryState.Complete(newGen,new[]{new WingetSearchItem("New","Fixture.New","1")})&&queryState.Kind==SoftwareCatalogService.ReadKind.Installed&&queryState.Rows.Count==1,
    "Latest verified scan owns selected action mode");
long failedGen=queryState.Begin(SoftwareCatalogService.ReadKind.Upgrades);
Assert(queryState.Fail(failedGen,false,"exit",-1)&&queryState.Status==WingetReadState.Phase.Unverified&&queryState.Rows.Count==0,
    "Failed read invalidates previous actionable rows");
long cancelGen=queryState.Begin(SoftwareCatalogService.ReadKind.Upgrades);
Assert(queryState.Fail(cancelGen,true)&&!queryState.Complete(cancelGen,new[]{new WingetSearchItem("Late","Fixture.Late","1","2")})&&queryState.Status==WingetReadState.Phase.Cancelled,
    "Cancelled read rejects late results");
Assert(FormattingHelper.HottestDriveLabel(overlayFixture,true)=="HDD"&&FormattingHelper.HottestDriveLabel(new HardwareSnapshot(),true)=="Ổ đĩa","Pulse/tray common hottest-drive label");
Assert(FormattingHelper.OperationErrorLabel(new UnauthorizedAccessException("fixture path"),true)=="Không có quyền truy cập."&&FormattingHelper.OperationErrorLabel(new UnauthorizedAccessException("fixture path"),false)=="Access denied.","Localized error summaries omit raw exception path");
var freshClock=DateTime.UtcNow;
Assert(HardwareBaselineComparer.IsFreshScan(freshClock.AddMinutes(-5),false,freshClock)&&!HardwareBaselineComparer.IsFreshScan(freshClock.AddMinutes(-31),false,freshClock)&&!HardwareBaselineComparer.IsFreshScan(freshClock,true,freshClock)&&!HardwareBaselineComparer.IsFreshScan(freshClock.AddMinutes(2),false,freshClock),"Baseline freshness rejects old, future and failed samples");
var staleHardware=new HardwareSnapshot{HardwareBaselineAvailable=true,HardwareBaselineScanUtc=freshClock.AddHours(-1),HardwareChanges=new(){new("Board","Changed","Fixture Old","Fixture New")}};
var stalePulse=new JarvisAssistantService().ProcessQuery("kiểm tra thay đổi phần cứng",staleHardware,jSettingsVi,Array.Empty<ReminderItem>());
Assert(stalePulse.Text.Contains("Chưa xác minh cấu hình hiện tại")&&stalePulse.Text.Contains("trước đây")&&stalePulse.Text.Contains("Bo mạch")&&stalePulse.Text.Contains("Lần quét trước")&&stalePulse.Text.Contains("Fixture New"),"Stale Pulse comparison labels historical change and localizes hardware type");
staleHardware.HardwareBaselineScanUtc=freshClock;staleHardware.HardwareBaselineScanFailed=true;
Assert(new JarvisAssistantService().ProcessQuery("kiểm tra thay đổi phần cứng",staleHardware,jSettingsVi,Array.Empty<ReminderItem>()).Text.Contains("Chưa xác minh cấu hình hiện tại"),"Failed current scan cannot be narrated as current");
Assert(FormattingHelper.SensorNameLabel("CPU Package",true)=="Toàn bộ CPU" && FormattingHelper.SensorNameLabel("CPU Core #1",true)=="Nhân CPU 1" && FormattingHelper.SensorNameLabel("Fan #2",true)=="Quạt 2","Vietnamese known sensor labels");
Assert(FormattingHelper.SensorNameLabel("CPU Package",false)=="CPU Package" && FormattingHelper.SensorNameLabel("Intel vendor sensor",true)=="Intel vendor sensor","English and vendor sensor names preserved");
Assert(DiagnosticsService.LocalizeProgress("Sequential Write (64 MB) on C:/...",true).Contains("Ghi tuần tự") && DiagnosticsService.LocalizeProgress("Sequential Write (64 MB) on C:/...",false)=="Sequential Write (64 MB) on C:/...","Diagnostic phase translated without changing raw English");

Assert(AssistanceLauncher.EvaluateReceiving(0,1)==AssistanceReceivePolicy.OrganizationBlocked &&
       AssistanceLauncher.EvaluateReceiving(null,0)==AssistanceReceivePolicy.Disabled &&
       AssistanceLauncher.EvaluateReceiving(null,null)==AssistanceReceivePolicy.Unknown,"Remote Assistance policy and missing distinction");
Assert(AssistanceLauncher.InterpretProcess(true,false,null).State==AssistanceLaunchState.Requested &&
       AssistanceLauncher.InterpretProcess(false,false,null).State==AssistanceLaunchState.Failed &&
       AssistanceLauncher.InterpretProcess(false,true,7).State==AssistanceLaunchState.Failed,"Shell activation is unverified, missing binary and nonzero exits fail");
Assert(AssistanceLauncher.FromException(new System.ComponentModel.Win32Exception(1155)).State==AssistanceLaunchState.Missing &&
       AssistanceLauncher.FromException(new System.ComponentModel.Win32Exception(1223)).State==AssistanceLaunchState.Cancelled &&
       AssistanceLauncher.FromException(new System.ComponentModel.Win32Exception(5)).State==AssistanceLaunchState.Blocked,"Launcher error codes and cancellation distinguished");
byte[] screenFixtureJpeg={255,216,255,192,0,11,8,0,1,0,1,1,1,17,0,255,217};
Assert(LanScreenShare.ValidJpeg(screenFixtureJpeg),"Screen frame envelope with bounded JPEG dimensions");
var oversizedScreen=(byte[])screenFixtureJpeg.Clone();oversizedScreen[9]=7;
Assert(!LanScreenShare.ValidJpeg(oversizedScreen)&&!LanScreenShare.ValidJpeg(new byte[LanScreenShare.MaxJpegBytes+1]),"Oversized screen image rejected before decode");
bool screenCrossRejected=false;try{LanScreenShare.Decode(LanFileTransfer.EncodeTicket(new LanTicket("127.0.0.1",12345,new string('A',64),new string('B',32))),true);}catch(InvalidDataException){screenCrossRejected=true;}
Assert(screenCrossRejected,"File transfer ticket cannot open screen session");

using(var stop=new CancellationTokenSource(TimeSpan.FromSeconds(15)))
using(var viewerStop=new CancellationTokenSource(TimeSpan.FromSeconds(15)))
using(var host=new LanScreenShare(System.Net.IPAddress.Loopback,true))
{
    int captures=0,approved=0,received=0;
    var server=host.ShareAsync((_,_)=>{approved++;return Task.FromResult(true);},_=>{captures++;return Task.FromResult(screenFixtureJpeg);},()=>{},stop.Token);
    try{await LanScreenShare.ViewAsync(host.Code,(bytes,_)=>{if(!bytes.SequenceEqual(screenFixtureJpeg))throw new IOException("Fixture mismatch");received++;if(received>=2)viewerStop.Cancel();return Task.CompletedTask;},()=>{},viewerStop.Token,true);}catch(OperationCanceledException){}catch(IOException){}
    try{await server;}catch(OperationCanceledException){}catch(IOException){}
    Assert(approved==1&&captures>=2&&received==2,"Pinned TLS loopback screen frames only after explicit approval, viewer stop cancels");
}
using(var stop=new CancellationTokenSource(TimeSpan.FromSeconds(12)))
using(var host=new LanScreenShare(System.Net.IPAddress.Loopback,true))
{
    int captures=0;
    var server=host.ShareAsync((_,_)=>Task.FromResult(false),_=>{captures++;return Task.FromResult(screenFixtureJpeg);},()=>{},stop.Token);
    bool denied=false;try{await LanScreenShare.ViewAsync(host.Code,(_,_)=>Task.CompletedTask,()=>{},stop.Token,true);}catch(IOException){denied=true;}
    await server;
    Assert(denied&&captures==0,"Sharer decline prevents all capture");
}
using(var stop=new CancellationTokenSource(TimeSpan.FromSeconds(12)))
using(var host=new LanScreenShare(System.Net.IPAddress.Loopback,true))
{
    int approvals=0,captures=0;
    var server=host.ShareAsync((_,_)=>{approvals++;return Task.FromResult(true);},_=>{captures++;return Task.FromResult(screenFixtureJpeg);},()=>{},stop.Token);
    bool rejected=false;
    try{await LanScreenShare.ViewAsync(LanScreenShare.Encode(host.Ticket with{Token=new string('A',32)}),(_,_)=>Task.CompletedTask,()=>{},stop.Token,true);}catch(IOException){rejected=true;}catch(System.Security.Authentication.AuthenticationException){rejected=true;}
    try{await server;}catch(IOException){}
    Assert(rejected&&approvals==0&&captures==0,"Invalid screen ticket never prompts or captures");
}
using(var stop=new CancellationTokenSource(TimeSpan.FromSeconds(12)))
using(var host=new LanScreenShare(System.Net.IPAddress.Loopback,true))
{
    int approvals=0,captures=0;
    var server=host.ShareAsync((_,_)=>{approvals++;return Task.FromResult(true);},_=>{captures++;return Task.FromResult(screenFixtureJpeg);},()=>{},stop.Token);
    bool rejected=false;try{await LanScreenShare.ViewAsync(LanScreenShare.Encode(host.Ticket with{CertificateSha256=new string('A',64)}),(_,_)=>Task.CompletedTask,()=>{},stop.Token,true);}catch(System.Security.Authentication.AuthenticationException){rejected=true;}catch(IOException){rejected=true;}
    try{await server;}catch(IOException){}catch(System.Security.Authentication.AuthenticationException){}
    Assert(rejected&&approvals==0&&captures==0,"Wrong TLS certificate pin never prompts or captures");
}
using(var stop=new CancellationTokenSource())
using(var host=new LanScreenShare(System.Net.IPAddress.Loopback,true))
{
    stop.CancelAfter(100);
    bool stopped=false;try{await host.ShareAsync((_,_)=>Task.FromResult(true),_=>Task.FromResult(screenFixtureJpeg),()=>{},stop.Token);}catch(OperationCanceledException){stopped=true;}
    Assert(stopped,"Waiting screen share listener closes on cancellation");
}
using(var stop=new CancellationTokenSource(TimeSpan.FromSeconds(15)))
using(var viewerStop=new CancellationTokenSource(TimeSpan.FromSeconds(15)))
using(var host=new LanScreenShare(System.Net.IPAddress.Loopback,true))
{
    int received=0;bool viewerEnded=false;
    var server=host.ShareAsync((_,_)=>Task.FromResult(true),_=>Task.FromResult(screenFixtureJpeg),()=>{},stop.Token);
    try{await LanScreenShare.ViewAsync(host.Code,(_,_)=>{received++;stop.Cancel();return Task.CompletedTask;},()=>{},viewerStop.Token,true);}catch(IOException){viewerEnded=true;}catch(OperationCanceledException){viewerEnded=true;}
    try{await server;}catch(OperationCanceledException){}catch(IOException){}
    Assert(received==1&&viewerEnded,"Sharer stops active stream and receiver detects disconnect");
}
// Usage estimates: opt-in, monotonic samples, actual gaps, no inferred sleep or screen time.
var usage=new UsageHabitTracker();
var usageDay=new DateTime(2027,1,2,9,0,0);
Assert(!AppSettings.CreateDefault().EnableUsageHabits,"Usage monitoring defaults off");
Assert(!usage.Observe(false,usageDay,0,0,true,60).Enabled,"Disabled usage yields no observations");
UsageHabitView observed=usage.Observe(true,usageDay,0,0,null,60);
for(int i=1;i<=720;i++)observed=usage.Observe(true,usageDay.AddSeconds(i*5),i*5000,0,i>600?true:false,60);
Assert(observed.BreakDue&&observed.ContinuousSeconds==3600,"60 min of sampled interaction triggers reminder");
Assert(observed.Days.Single().InputSeconds==3600&&observed.Days.Single().HotSeconds==600,"Counts sampled input and measured heat only");
usage.MarkReminder(3600000);
observed=usage.Observe(true,usageDay.AddSeconds(3605),3605000,0,null,60);
Assert(!observed.BreakDue,"Break reminder has 30 min cooldown");
for(int i=1;i<=61;i++)observed=usage.Observe(true,usageDay.AddSeconds(3605+i*5),3605000+i*5000,i*5,null,60);
Assert(observed.ContinuousSeconds==0&&!observed.BreakDue&&observed.Days.Single().LongIdleIntervals==1,"Long no-input gap resets interval; no repeat alert");
var beforePause=observed.Days.Single().InputSeconds;
observed=usage.Observe(true,usageDay.AddHours(3),10800000,0,null,60);
Assert(observed.ContinuousSeconds==0&&observed.Days.Single().InputSeconds==beforePause,"Sleep or sampling gap not counted as input");
observed=usage.Observe(true,usageDay.AddHours(3).AddSeconds(5),10805000,null,null,60);
Assert(!observed.Available&&!observed.BreakDue,"Unknown/locked session is not counted");
observed=usage.Observe(true,usageDay.AddDays(1),86400000,0,null,60);
Assert(observed.ContinuousSeconds==0,"New calendar day has no extrapolation");
var restoredUsage=new UsageHabitTracker();
restoredUsage.Import(new[]{new UsageDay(usageDay.Date,1800,600,0,0,1800,1),new UsageDay(usageDay.Date.AddDays(-7),1000,0,0,0,1000,0),new UsageDay(usageDay.Date.AddDays(-1),double.NaN,0,0,0,0,0)},usageDay);
Assert(restoredUsage.Days(usageDay).Length==1,"Usage history bounded to seven days and rejects invalid data");
var usageSnapshot=new HardwareSnapshot{UsageHabit=observed};
Assert(!JsonSerializer.Serialize(usageSnapshot).Contains("UsageHabit"),"Usage history excluded from hardware snapshot JSON");
Assert(UsageHabitTracker.Describe(UsageHabitView.Off,true).Contains("đang tắt")&&UsageHabitTracker.Describe(UsageHabitView.Off,false).Contains("off"),"Habit feature bilingual and off-state clear");
var usageReply=new JarvisAssistantService().ProcessQuery("Thói quen sử dụng",usageSnapshot,new AppSettings{EnableUsageHabits=true},Array.Empty<ReminderItem>());
Assert(usageReply.Actions.Any(x=>x.Action==JarvisActionType.OpenWorkloadTools&&x.TabIndex==1),"Pulse routes usage habits to the dedicated panel");
Console.WriteLine($"\nResult: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;

sealed class AiFixtureHandler(Func<System.Net.Http.HttpRequestMessage,string> response,
    System.Net.HttpStatusCode status=System.Net.HttpStatusCode.OK) : System.Net.Http.HttpMessageHandler
{
    public int Count;
    public string LastUri="",LastKey="",LastBody="";
    protected override async Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage req,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();Count++;LastUri=req.RequestUri!.AbsoluteUri;
        LastKey=req.Headers.Authorization?.ToString()??(req.Headers.TryGetValues("x-goog-api-key",out var g)?g.Single():req.Headers.TryGetValues("x-api-key",out var c)?c.Single():"");
        LastBody=req.Content==null?"":await req.Content.ReadAsStringAsync(ct);
        return new System.Net.Http.HttpResponseMessage(status){Content=new System.Net.Http.StringContent(response(req))};
    }
}
