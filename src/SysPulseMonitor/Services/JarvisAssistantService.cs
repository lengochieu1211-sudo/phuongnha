using System.Globalization;
using System.Text;
using SysPulseMonitor.Models;

namespace SysPulseMonitor.Services;

public enum JarvisSeverity
{
    Nominal = 0,
    Info = 1,
    Warning = 2,
    Critical = 3
}

public enum JarvisActionType
{
    None = 0,
    OpenTab = 1,
    ToggleFloating = 2,
    ToggleTaskbar = 3,
    ToggleCsvLogging = 4,
    ToggleTheme = 5,
    ToggleLanguage = 6,
    ToggleVoice = 7,
    ExportReport = 8,
    RunDeadPixelTest = 9,
    RunKeyboardTest = 10,
    RunMouseTest = 11,
    ElevateAdmin = 12,
    SendFollowUp = 13,
    SetLiquidGlass = 14,
    SetLiquidGlassDark = 15,
    SetJarvisVietnamese = 16,
    SetJarvisEnglish = 17,
    OpenWindowsSpeechSettings = 18,
    SetVoiceOn = 19,
    SetVoiceOff = 20,
    SetFloatingOn = 21,
    SetFloatingOff = 22,
    SetTaskbarOn = 23,
    SetTaskbarOff = 24,
    SetThemeDark = 25,
    SetThemeLight = 26,
    StartCsvLogging = 27,
    StopCsvLogging = 28,
    OpenPowerTools = 29,
    OpenProcessTools = 30,
    OpenWorkloadTools = 31
}

public sealed record JarvisQuickAction(
    string Label,
    JarvisActionType Action,
    int TabIndex = -1,
    string? FollowUpPrompt = null);

public sealed record JarvisResponse(
    string Text,
    string SpokenTextVi,
    string SpokenTextEn,
    JarvisSeverity Severity,
    List<JarvisQuickAction> Actions,
    JarvisActionType DirectAction = JarvisActionType.None,
    int DirectTabIndex = -1);

public sealed record JarvisSentinelAlert(
    string Key,
    string Title,
    string Message,
    string SpokenTextVi,
    string SpokenTextEn,
    JarvisSeverity Severity,
    List<JarvisQuickAction> Actions);

/// <summary>
/// Pure offline Pulse-style interactive virtual assistant brain & proactive hardware sentinel.
/// Understands Vietnamese (with or without diacritics) and English commands, diagnoses live telemetry,
/// provides actionable step-by-step guidance, and executes direct app controls.
/// </summary>
public sealed class JarvisAssistantService
{
    private readonly object _lock = new();
    private readonly Dictionary<string, DateTime> _alertCooldowns = new(StringComparer.OrdinalIgnoreCase);
    private bool _batteryWearAdvised, _uptimeAdvised;
    private DateTime? _ramHighSince, _lastRamSample;

    public JarvisResponse BuildStartupGreeting(HardwareSnapshot snap, AppSettings settings)
    {
        bool vi = settings.UseJarvisVietnamese;
        bool f = settings.UseFahrenheit;
        var health = DiagnosticsService.EvaluateSystemHealth(snap, Array.Empty<SystemErrorEntry>(), vi, f, errorsVerified:false);
        var lunar = VietnameseLunarCalendar.FromSolar(DateTime.Now);
        string cpuTemp = FormattingHelper.FormatTemp(snap.Cpu.PackageTempC, f);
        string batPart = snap.Battery.Present
            ? (vi ? $" • Pin {FormattingHelper.FormatPercent(snap.Battery.ChargePercent)} (Chai {FormattingHelper.FormatPercent(snap.Battery.WearLevelPercent)})"
                  : $" • Battery {FormattingHelper.FormatPercent(snap.Battery.ChargePercent)} (Wear {FormattingHelper.FormatPercent(snap.Battery.WearLevelPercent)})")
            : "";

        string greetingTimeVi = DateTime.Now.Hour switch
        {
            < 12 => "Chào buổi sáng",
            < 18 => "Chào buổi chiều",
            _ => "Chào buổi tối"
        };
        string greetingTimeEn = DateTime.Now.Hour switch
        {
            < 12 => "Good morning",
            < 18 => "Good afternoon",
            _ => "Good evening"
        };

        string statusLineVi = health.HasCritical ? "Có mục nghiêm trọng cần kiểm tra sớm." : !health.IsComplete ? "Chưa đủ dữ liệu để kết luận sức khỏe máy; hãy mở Kiểm tra máy." : health.Score >= 85
            ? "Mọi hệ thống phần cứng đều đang vận hành ổn định."
            : health.Score >= 70
                ? "Hệ thống có vài chỉ số cần lưu ý — bạn có thể bấm Kiểm tra máy."
                : "Phát hiện cảnh báo phần cứng quan trọng — hãy kiểm tra ngay.";

        string statusLineEn = health.HasCritical ? "Critical finding requires attention." : !health.IsComplete ? "Overall health is unverified; open PC Diagnostics." : health.Score >= 85
            ? "All hardware systems are operating within nominal parameters."
            : health.Score >= 70
                ? "A few metrics warrant attention — consider running PC Diagnostics."
                : "Critical hardware alerts detected — immediate inspection recommended.";

        string text = vi
            ? $"{greetingTimeVi}, tôi là Pulse.\n" +
              $"{statusLineVi}\n" +
              $"• Sức khỏe máy: {health.DisplayScore} • CPU {cpuTemp} • RAM {(snap.Memory.TotalGb > 0 ? FormattingHelper.FormatPercent(snap.Memory.LoadPercent) : "--")}{batPart}\n" +
              $"• Hôm nay: {DateTime.Now:dd/MM/yyyy} • {lunar.FullLabel(true)}" +
              (!string.IsNullOrEmpty(lunar.HolidayVi) ? $"\n★ {lunar.HolidayVi}" : "") +
              "\n\nBạn có thể gõ hoặc bấm nút Micrô để hỏi về nhiệt độ, độ chai pin, máy chậm, lịch Âm hoặc ra lệnh trực tiếp."
            : $"{greetingTimeEn}, I am Pulse.\n" +
              $"{statusLineEn}\n" +
              $"• System Health: {health.DisplayScore} • CPU {cpuTemp} • RAM {(snap.Memory.TotalGb > 0 ? FormattingHelper.FormatPercent(snap.Memory.LoadPercent) : "--")}{batPart}\n" +
              $"• Today: {DateTime.Now:yyyy-MM-dd} • {lunar.FullLabel(false)}" +
              (!string.IsNullOrEmpty(lunar.HolidayEn) ? $"\n★ {lunar.HolidayEn}" : "") +
              "\n\nType or press the Mic button to ask about temperatures, battery wear, lag, lunar calendar, or issue commands.";

        string spokenVi = $"{greetingTimeVi}. Tôi là Pulse. {statusLineVi}";
        string spokenEn = $"{greetingTimeEn}. Pulse is ready. {statusLineEn}";

        return new JarvisResponse(
            text,
            spokenVi,
            spokenEn,
            ComputeOrbSeverity(snap, settings),
            new List<JarvisQuickAction>
            {
                new(vi ? "📊 Tổng quan máy" : "📊 System Brief", JarvisActionType.SendFollowUp, -1, vi ? "Tình trạng máy" : "System status"),
                new(vi ? "🌡 Nhiệt độ" : "🌡 Temps", JarvisActionType.SendFollowUp, -1, vi ? "Nhiệt độ máy" : "Temperatures"),
                new(vi ? "🔋 Pin & Chai" : "🔋 Battery", JarvisActionType.SendFollowUp, -1, vi ? "Kiểm tra pin" : "Battery wear"),
                new(vi ? "🩺 Kiểm tra máy" : "🩺 Diagnostics", JarvisActionType.OpenTab, 6)
            });
    }

    public JarvisSeverity ComputeOrbSeverity(HardwareSnapshot snap, AppSettings settings)
    {
        if (snap.CpuThermal != null ? snap.CpuThermal.Valid && snap.CpuThermal.Level >= 3 : snap.Cpu.PackageTempC is float ct && ct >= settings.TempCriticalC) return JarvisSeverity.Critical;
        if (snap.GpuThermal != null ? snap.GpuThermal.Valid && snap.GpuThermal.Level >= 3 : snap.PrimaryGpu?.CoreTempC is float gt && gt >= settings.TempCriticalC) return JarvisSeverity.Critical;
        if (snap.DriveThermal != null ? snap.DriveThermal.Valid && snap.DriveThermal.Level>=3 : snap.HottestDriveTempC is float dt && dt >= settings.DiskTempAlertC) return JarvisSeverity.Critical;
        if (snap.Battery.Present && snap.Battery.ConfirmedOnBattery && snap.Battery.ChargePercent is <= 15f) return JarvisSeverity.Critical;

        if (snap.CpuThermal != null ? snap.CpuThermal.Valid && snap.CpuThermal.Level >= 2 : snap.Cpu.PackageTempC is float ctW && ctW >= settings.TempWarningC) return JarvisSeverity.Warning;
        if (snap.GpuThermal != null ? snap.GpuThermal.Valid && snap.GpuThermal.Level >= 2 : snap.PrimaryGpu?.CoreTempC is float gtW && gtW >= settings.TempWarningC) return JarvisSeverity.Warning;
        if (snap.DriveThermal != null ? snap.DriveThermal.Valid && snap.DriveThermal.Level>=2 : snap.HottestDriveTempC is float dtW && dtW >= Math.Max(42f, settings.DiskTempAlertC - 8f)) return JarvisSeverity.Warning;
        if (snap.Memory.LoadPercent >= 90f) return JarvisSeverity.Warning;
        if (snap.Battery.Present && snap.Battery.ConfirmedOnBattery && snap.Battery.ChargePercent is <= 25f) return JarvisSeverity.Warning;

        return JarvisSeverity.Nominal;
    }

    /// <summary>
    /// Evaluates live telemetry for proactive Pulse Sentinel alerts with thread-safe cooldowns
    /// and specific root-cause remediation advice (e.g., naming the #1 CPU or RAM-hungry process).
    /// </summary>
    public List<JarvisSentinelAlert> EvaluateProactiveAlerts(HardwareSnapshot snap, AppSettings settings, DateTime nowUtc)
    {
        var alerts = new List<JarvisSentinelAlert>();
        if (!settings.JarvisProactiveAlerts) return alerts;

        bool vi = settings.UseJarvisVietnamese;
        bool f = settings.UseFahrenheit;

        lock (_lock)
        {
            bool CanFire(string key, double cooldownMinutes)
            {
                if (_alertCooldowns.TryGetValue(key, out var last) && (nowUtc - last).TotalMinutes < cooldownMinutes)
                    return false;
                _alertCooldowns[key] = nowUtc;
                return true;
            }

            // 1. CPU Critical Thermal Sentinel
            if (snap.Cpu.PackageTempC is float cpuT && (snap.CpuThermal != null ? snap.CpuThermal.Valid && snap.CpuThermal.NewCritical : cpuT >= settings.TempCriticalC && CanFire("cpu-crit", 5.0)))
            {
                var topCpu = snap.TopProcesses.OrderByDescending(p => p.CpuPercent).FirstOrDefault();
                string culpritVi = topCpu is { CpuPercent: >= 8f } ? $" Ứng dụng đang ngốn CPU nhất: {topCpu.Name} ({topCpu.CpuPercent:0.#}%)." : "";
                string culpritEn = topCpu is { CpuPercent: >= 8f } ? $" Top CPU consumer: {topCpu.Name} ({topCpu.CpuPercent:0.#}%)." : "";
                string tStr = FormattingHelper.FormatTemp(cpuT, f);
                alerts.Add(new JarvisSentinelAlert(
                    "cpu-crit",
                    vi ? $"Cảnh báo quá nhiệt CPU ({tStr})" : $"CPU Thermal Alert ({tStr})",
                    vi ? $"CPU đang đạt {tStr} (vượt ngưỡng {FormattingHelper.FormatTemp(settings.TempCriticalC, f)}).{culpritVi}\nHướng dẫn: Giảm tác vụ nặng, kiểm tra khe tản nhiệt / đế tản nhiệt và tốc độ quạt."
                       : $"CPU reached {tStr} (above {FormattingHelper.FormatTemp(settings.TempCriticalC, f)}).{culpritEn}\nGuidance: Close heavy workloads, verify cooling vents and fan speed.",
                    vi ? $"Cảnh báo! Nhiệt độ CPU đang rất cao, đạt {Math.Round(cpuT)} độ C.{culpritVi} Bạn nên giảm tải hoặc kiểm tra quạt tản nhiệt."
                       : $"Warning. CPU temperature has reached {Math.Round(FormattingHelper.ToDisplayTemp(cpuT, f))} degrees. Check cooling immediately.",
                    $"Warning. CPU temperature is critical at {Math.Round(FormattingHelper.ToDisplayTemp(cpuT, f))} degrees. Please check cooling.",
                    JarvisSeverity.Critical,
                    new List<JarvisQuickAction>
                    {
                        new(vi ? "❄️ Hướng dẫn hạ nhiệt" : "❄️ Cooling Guide", JarvisActionType.SendFollowUp, -1, vi ? "Hướng dẫn hạ nhiệt" : "Cooling advice"),
                        new(vi ? "🌡 Xem cảm biến" : "🌡 Open Sensors", JarvisActionType.OpenTab, 5)
                    }));
            }

            if (snap.CpuThermal is {Valid:true,NewWarning:true} ctTrend)
            {
                string detail=ThermalAdviser.AlertDetail(ctTrend,vi,"CPU",f);
                alerts.Add(new JarvisSentinelAlert("cpu-trend",vi?"CPU nóng kéo dài hoặc lặp lại":"Sustained or recurring CPU heat",detail,
                    vi?detail:"",vi?"":detail,JarvisSeverity.Warning,new List<JarvisQuickAction>{new(vi?"Nhiệt độ":"Temperatures",JarvisActionType.SendFollowUp,-1,vi?"Nhiệt độ máy":"Temperatures")}));
            }

            // 2. GPU Critical Thermal Sentinel
            if (snap.PrimaryGpu?.CoreTempC is float gpuT && (snap.GpuThermal != null ? snap.GpuThermal.Valid && snap.GpuThermal.NewCritical : gpuT >= settings.TempCriticalC && CanFire("gpu-crit", 5.0)))
            {
                string tStr = FormattingHelper.FormatTemp(gpuT, f);
                alerts.Add(new JarvisSentinelAlert(
                    "gpu-crit",
                    vi ? $"Cảnh báo quá nhiệt GPU ({tStr})" : $"GPU Thermal Alert ({tStr})",
                    vi ? $"{snap.PrimaryGpu.Name} đang đạt {tStr}. Hướng dẫn: Kiểm tra quạt GPU, vệ sinh bụi khe gió hoặc giới hạn FPS để tránh giảm xung."
                       : $"{snap.PrimaryGpu.Name} reached {tStr}. Guidance: Check GPU fan curve, clear dust, or cap frame rate to avoid thermal throttling.",
                    vi ? $"Cảnh báo! Card đồ họa đang quá nóng ở mức {Math.Round(gpuT)} độ C."
                       : $"Warning. GPU temperature is critical at {Math.Round(FormattingHelper.ToDisplayTemp(gpuT, f))} degrees.",
                    $"Warning. GPU temperature is critical at {Math.Round(FormattingHelper.ToDisplayTemp(gpuT, f))} degrees.",
                    JarvisSeverity.Critical,
                    new List<JarvisQuickAction>
                    {
                        new(vi ? "🎮 Xem GPU" : "🎮 Open GPU", JarvisActionType.OpenTab, 3),
                        new(vi ? "❄️ Mẹo hạ nhiệt" : "❄️ Cooling Guide", JarvisActionType.SendFollowUp, -1, vi ? "Hướng dẫn hạ nhiệt" : "Cooling advice")
                    }));
            }

            if (snap.GpuThermal is {Valid:true,NewWarning:true} gtTrend)
            {
                string detail=ThermalAdviser.AlertDetail(gtTrend,vi,"GPU",f);
                alerts.Add(new JarvisSentinelAlert("gpu-trend",vi?"Nhiệt độ GPU cần theo dõi":"GPU temperature advisory",detail,
                    vi?detail:"",vi?"":detail,JarvisSeverity.Warning,new List<JarvisQuickAction>{new(vi?"Nhiệt độ":"Temperatures",JarvisActionType.SendFollowUp,-1,vi?"Nhiệt độ máy":"Temperatures")}));
            }

            // 3. Storage SSD/NVMe Overheat Sentinel
            var hotDrive = snap.Drives.Where(d=>d.TempC is float dt&&float.IsFinite(dt)).OrderByDescending(d=>d.TempC).FirstOrDefault();
            if (hotDrive != null && (snap.DriveThermal != null ? snap.DriveThermal.Valid&&snap.DriveThermal.NewCritical : hotDrive.TempC>=settings.DiskTempAlertC&&CanFire("disk-crit", 10.0)))
            {
                string tStr = FormattingHelper.FormatTemp(hotDrive.TempC, f);
                alerts.Add(new JarvisSentinelAlert(
                    "disk-crit",
                    vi ? $"Ổ cứng quá nóng ({tStr})" : $"Storage Drive Overheat ({tStr})",
                    vi ? $"Ổ {hotDrive.Name} đạt {tStr}. Sao lưu dữ liệu quan trọng, giảm tác vụ đọc/ghi nặng và kiểm tra thông gió, SMART; không thể suy ra tuổi thọ từ nhiệt độ."
                       : $"Drive {hotDrive.Name} reached {tStr}. Back up important data, reduce heavy I/O and inspect ventilation and SMART; temperature alone does not establish lifespan.",
                    vi ? $"Cảnh báo ổ cứng {hotDrive.MediaType} đang nóng tới {Math.Round(hotDrive.TempC!.Value)} độ C. Bạn nên kiểm tra tản nhiệt ổ cứng."
                       : $"Storage alert. Drive temperature reached {Math.Round(FormattingHelper.ToDisplayTemp(hotDrive.TempC!.Value, f))} degrees.",
                    $"Storage alert. Drive temperature is high at {Math.Round(FormattingHelper.ToDisplayTemp(hotDrive.TempC!.Value, f))} degrees.",
                    JarvisSeverity.Critical,
                    new List<JarvisQuickAction>
                    {
                        new(vi ? "💾 Xem Ổ cứng" : "💾 Open Storage", JarvisActionType.OpenTab, 3),
                        new(vi ? "🩺 Quét S.M.A.R.T." : "🩺 S.M.A.R.T. Scan", JarvisActionType.OpenTab, 6)
                    }));
            }

            if (snap.DriveThermal is {Valid:true,NewWarning:true} diskTrend)
            {
                string detail=ThermalAdviser.AlertDetail(diskTrend,vi,"drive",f);
                alerts.Add(new JarvisSentinelAlert("disk-trend",vi?"Ổ cứng nóng kéo dài hoặc lặp lại":"Sustained or recurring storage heat",detail,
                    vi?detail:"",vi?"":detail,JarvisSeverity.Warning,new List<JarvisQuickAction>{new(vi?"Kiểm tra máy":"Diagnostics",JarvisActionType.OpenTab,6)}));
            }

            // SMART advisory uses the same evidence/recommendation as the maintenance card; no automated repair.
            foreach(var finding in MaintenanceAdvisor.Assess(snap,vi,f,nowUtc).Where(x=>x.Key.StartsWith("storage:",StringComparison.Ordinal)&&x.Level>=MaintenanceLevel.Warning))
            {
                if(!CanFire("smart:"+finding.Key,720))continue;
                string detail=finding.Evidence+"\n"+finding.NextStep;
                alerts.Add(new JarvisSentinelAlert("smart-advisory",vi?"Ổ cứng cần kiểm tra":"Storage maintenance advisory",detail,
                    vi?detail:"",vi?"":detail,finding.Level==MaintenanceLevel.Critical?JarvisSeverity.Critical:JarvisSeverity.Warning,
                    new List<JarvisQuickAction>{new(vi?"Kiểm tra máy":"Diagnostics",JarvisActionType.OpenTab,6)}));
            }

            // 4. High RAM Pressure Sentinel (>= 92%)
            if (MaintenanceAdvisor.ValidMemory(snap.Memory) && (snap.MemoryPressure!=null ? snap.MemoryPressure.Valid&&snap.MemoryPressure.NewWarning : snap.Memory.LoadPercent>=92f&&CanFire("ram-high",8.0)))
            {
                var topRam = snap.TopMemoryProcesses.FirstOrDefault();
                string topAppVi = topRam != null ? $" Đang dùng nhiều RAM nhất: {topRam.Name} ({topRam.MemoryMb:0} MB)." : "";
                string topAppEn = topRam != null ? $" Highest RAM consumer: {topRam.Name} ({topRam.MemoryMb:0} MB)." : "";
                alerts.Add(new JarvisSentinelAlert(
                    "ram-high",
                    vi ? $"RAM gần đầy ({snap.Memory.LoadPercent:0}%)" : $"High RAM Pressure ({snap.Memory.LoadPercent:0}%)",
                    vi ? $"Bộ nhớ RAM đã sử dụng {snap.Memory.UsedGb:0.1}/{snap.Memory.TotalGb:0.#} GB ({snap.Memory.LoadPercent:0}%).{topAppVi}\nHướng dẫn: Đóng bớt thẻ trình duyệt hoặc ứng dụng không cần thiết để tránh giật, chậm."
                       : $"RAM usage is at {snap.Memory.UsedGb:0.1}/{snap.Memory.TotalGb:0.#} GB ({snap.Memory.LoadPercent:0}%).{topAppEn}\nGuidance: Close unused browser tabs or heavy apps to prevent stuttering.",
                    vi ? $"Lưu ý! Bộ nhớ RAM đang đầy {Math.Round(snap.Memory.LoadPercent)} phần trăm.{topAppVi}"
                       : $"Memory alert. RAM usage is at {Math.Round(snap.Memory.LoadPercent)} percent.",
                    $"Attention. Memory utilization is at {Math.Round(snap.Memory.LoadPercent)} percent.",
                    JarvisSeverity.Warning,
                    new List<JarvisQuickAction>
                    {
                        new(vi ? "⚡ Xem ứng dụng dùng nhiều tài nguyên" : "⚡ Top Processes", JarvisActionType.SendFollowUp, -1, vi ? "Máy chạy chậm" : "Why is PC slow"),
                        new(vi ? "📊 Tab Tổng quan" : "📊 Overview", JarvisActionType.OpenTab, 0)
                    }));
            }

            // 5. Critical Low Free Space on C: (< 8 GB and < 8%)
            var sysPart = snap.Partitions.FirstOrDefault(p => p.DriveLetter.StartsWith("C", StringComparison.OrdinalIgnoreCase));
            if (sysPart != null && sysPart.TotalGb > 20 && sysPart.FreeGb < 8.0 && sysPart.UsedPercent >= 92.0 && CanFire("disk-space", 60.0))
            {
                alerts.Add(new JarvisSentinelAlert(
                    "disk-space",
                    vi ? $"Ổ hệ thống C: sắp đầy (còn {sysPart.FreeGb:0.1} GB)" : $"Low Disk Space on C: ({sysPart.FreeGb:0.1} GB free)",
                    vi ? $"Ổ C: đã dùng {sysPart.UsedPercent:0.#}%, chỉ còn {sysPart.FreeGb:0.1} GB trống. Dung lượng thấp có thể ảnh hưởng hoạt động Windows và ổ lưu trữ. Hãy dọn tệp không cần thiết hoặc chuyển dữ liệu sang ổ khác."
                       : $"System drive C: is {sysPart.UsedPercent:0.#}% full with only {sysPart.FreeGb:0.1} GB free. Free up space to maintain Windows & SSD performance.",
                    vi ? $"Lưu ý! Ổ đĩa C chỉ còn {sysPart.FreeGb:0.1} gigabyte trống. Bạn nên dọn dẹp ổ đĩa sớm."
                       : $"System drive C is running critically low on free space.",
                    $"Advisory. System drive C has only {sysPart.FreeGb:0.1} gigabytes remaining.",
                    JarvisSeverity.Warning,
                    new List<JarvisQuickAction>
                    {
                        new(vi ? "💾 Xem phân vùng" : "💾 View Partitions", JarvisActionType.OpenTab, 3)
                    }));
            }

            // 6. Battery Critical Low (<= 15% unplugged)
            if (snap.Battery.Present && snap.Battery.ConfirmedOnBattery && snap.Battery.ChargePercent is float bp && bp <= 15f && CanFire("bat-low", 10.0))
            {
                alerts.Add(new JarvisSentinelAlert(
                    "bat-low",
                    vi ? $"Pin yếu nghiêm trọng ({bp:0}%)" : $"Critical Battery Level ({bp:0}%)",
                    vi ? $"Pin chỉ còn {bp:0}%. Hãy cắm sạc ngay để tránh sập nguồn đột ngột và bảo vệ tuổi thọ cell pin Lithium."
                       : $"Battery is at {bp:0}%. Please connect power immediately to avoid sudden shutdown and Lithium cell stress.",
                    vi ? $"Cảnh báo pin yếu! Pin chỉ còn {Math.Round(bp)} phần trăm, bạn hãy cắm sạc ngay."
                       : $"Warning. Battery power is critically low at {Math.Round(bp)} percent.",
                    $"Warning. Battery power is critically low at {Math.Round(bp)} percent. Recommend connecting power.",
                    JarvisSeverity.Critical,
                    new List<JarvisQuickAction>
                    {
                        new(vi ? "🔋 Tab Pin" : "🔋 Open Battery", JarvisActionType.OpenTab, 4)
                    }));
            }

            // 7. Anti-Wear Charge Limit Guidance (actively charging >= limit)
            if (settings.EnableBatteryChargeLimitAlert && snap.Battery.Present &&
                snap.Battery.ConfirmedCharging &&
                snap.Battery.ChargePercent is float curPct && curPct >= settings.BatteryChargeLimitPercent &&
                CanFire("bat-limit", 25.0))
            {
                alerts.Add(new JarvisSentinelAlert(
                    "bat-limit",
                    vi ? $"Pin đang sạc ở {curPct:0}%" : $"Battery charging at {curPct:0}%",
                    vi ? $"Đã đạt ngưỡng nhắc {settings.BatteryChargeLimitPercent}%. Nếu thường dùng nguồn AC, bật giới hạn sạc của hãng nếu máy hỗ trợ. SysPulse chưa xác minh giới hạn phần cứng."
                       : $"Battery reached your {settings.BatteryChargeLimitPercent}% advisory threshold. Use the manufacturer's charge limit if supported; hardware limit is unverified.",
                    vi ? $"Pin đang sạc ở {Math.Round(curPct)} phần trăm. Có thể dùng giới hạn sạc của hãng nếu máy hỗ trợ."
                       : $"Battery charging at {Math.Round(curPct)} percent. Consider the manufacturer's charge limit if supported.",
                    $"Battery charging at {Math.Round(curPct)} percent. Consider the manufacturer's charge limit if supported.",
                    JarvisSeverity.Info,
                    new List<JarvisQuickAction>
                    {
                        new(vi ? "🔋 Xem Pin & Độ chai" : "🔋 Battery Health", JarvisActionType.OpenTab, 4)
                    }));
            }

            // Long uptime alone is not a fault. Require a measured symptom and sufficient duration.
            var sampleUtc=snap.Timestamp.ToUniversalTime();
            if(sampleUtc>nowUtc.AddSeconds(2)||nowUtc-sampleUtc>TimeSpan.FromSeconds(30)||
                (_lastRamSample.HasValue&&(sampleUtc<_lastRamSample.Value||sampleUtc-_lastRamSample.Value>TimeSpan.FromSeconds(30))))
                _ramHighSince=null;
            if(snap.Memory.TotalGb>0&&snap.Memory.LoadPercent>=90&&sampleUtc<=nowUtc.AddSeconds(2)&&nowUtc-sampleUtc<=TimeSpan.FromSeconds(30))
                _ramHighSince??=sampleUtc;
            else _ramHighSince=null;
            _lastRamSample=sampleUtc;
            if(!_uptimeAdvised && snap.Motherboard.Uptime>=TimeSpan.FromDays(3) &&
                (snap.CpuThermal is {Valid:true,Level:>=2} || (_ramHighSince.HasValue && sampleUtc-_ramHighSince.Value>=TimeSpan.FromMinutes(10))))
            {
                _uptimeAdvised=true;
                string detail=vi?"Máy đã chạy nhiều ngày và có triệu chứng nhiệt/RAM kéo dài. Hãy lưu công việc, xem tác vụ rồi cân nhắc khởi động lại nếu vẫn chậm. Không tự tắt máy."
                    :"Long uptime with sustained thermal/memory symptoms. Save work, review apps and consider restart if symptoms persist. No automatic shutdown.";
                alerts.Add(new JarvisSentinelAlert("uptime-advice",vi?"Theo dõi máy chạy lâu":"Long uptime advisory",detail,vi?detail:"",vi?"":detail,
                    JarvisSeverity.Info,new(){new(vi?"Kiểm tra ứng dụng":"Review apps",JarvisActionType.OpenProcessTools)}));
            }

            // 8. High Battery Wear One-Time Advisory (>= 35%)
            if (!_batteryWearAdvised && snap.Battery.Present && snap.Battery.WearLevelPercent is double wear && wear >= 35.0)
            {
                _batteryWearAdvised = true;
                alerts.Add(new JarvisSentinelAlert(
                    "bat-wear",
                    vi ? $"Độ chai pin cao ({wear:0.#}%)" : $"Elevated Battery Wear ({wear:0.#}%)",
                    vi ? $"Pin máy tính xách tay đã chai {wear:0.#}% (sức khỏe còn {FormattingHelper.FormatPercent(snap.Battery.HealthPercent)}). Bạn có thể xuất Báo cáo Pin Windows chuyên sâu ở mục Kiểm tra máy để theo dõi."
                       : $"Laptop battery wear is at {wear:0.#}% (health {FormattingHelper.FormatPercent(snap.Battery.HealthPercent)}). Consider generating a Windows Battery Report in PC Diagnostics.",
                    vi ? $"Lưu ý sức khỏe pin: Pin máy tính xách tay của bạn đã chai {Math.Round(wear)} phần trăm."
                       : $"Battery health notice. Battery wear is currently at {Math.Round(wear)} percent.",
                    $"Battery health notice. Wear level is at {Math.Round(wear)} percent.",
                    JarvisSeverity.Warning,
                    new List<JarvisQuickAction>
                    {
                        new(vi ? "🔋 Chi tiết Pin" : "🔋 Battery Details", JarvisActionType.OpenTab, 4),
                        new(vi ? "🩺 Kiểm tra máy" : "🩺 Diagnostics", JarvisActionType.OpenTab, 6)
                    }));
            }
        }

        return alerts;
    }

    /// <summary>
    /// Processes natural-language Vietnamese (with/without accents) or English user commands and returns
    /// live telemetry analysis, actionable guidance, voice briefing text, and optional direct app actions.
    /// </summary>
    public JarvisResponse ProcessQuery(
        string rawInput,
        HardwareSnapshot snap,
        AppSettings settings,
        IReadOnlyList<ReminderItem> reminders)
    {
        bool vi = settings.UseJarvisVietnamese;
        bool f = settings.UseFahrenheit;
        string q = NormalizeText(rawInput);
        // Exact commands are intentionally different from informational questions.
        // Punctuation/question, negation, conjunction and other text cannot start an action.
        bool Exact(params string[] commands) => IsExactCommand(q, commands);
        JarvisResponse Reply(string vn, string en, JarvisActionType action = JarvisActionType.None,
            int tab = -1, List<JarvisQuickAction>? actions = null, bool speak = true) =>
            new(vi ? vn : en, speak ? vn : "", speak ? en : "", JarvisSeverity.Info,
                actions ?? new List<JarvisQuickAction>(), action, tab);
        List<JarvisQuickAction> SettingsAction() =>
            new() { new(vi ? "Mở tùy chọn" : "Open settings", JarvisActionType.OpenTab, 9) };

        if (string.IsNullOrWhiteSpace(q))
            return BuildHelpResponse(settings);

        if(ContainsAny(q,"thay doi phan cung","thay linh kien","mat linh kien","hardware change","hardware replacement"))
        {
            bool fresh=HardwareBaselineComparer.IsFreshScan(snap.HardwareBaselineScanUtc,snap.HardwareBaselineScanFailed,DateTime.UtcNow);
            string details=string.Join("\n",snap.HardwareChanges.Select(x=>$"{HardwareBaselineComparer.KindLabel(x.Kind,vi)} · {(vi?"Mốc cũ":"Previous")}: {x.Before} · {(fresh?(vi?"Hiện tại":"Current"):(vi?"Lần quét trước":"Last scan"))}: {x.After}"));
            string detail;
            if(!snap.HardwareBaselineAvailable)detail=vi?"Chưa lưu mốc phần cứng. Mở Kiểm tra máy, quét và lưu mốc.":"No hardware baseline saved. Open Diagnostics, scan and save a baseline.";
            else if(!fresh)
            {
                string when=snap.HardwareBaselineScanUtc?.ToLocalTime().ToString(vi?"dd/MM/yyyy HH:mm":"yyyy-MM-dd HH:mm")??(vi?"Chưa có":"Unavailable");
                detail=vi?$"Chưa xác minh cấu hình hiện tại. Lần quét gần nhất: {when}. Hãy quét lại trước khi kết luận.":$"Current inventory unverified. Last scan: {when}. Scan again before drawing conclusions.";
                if(details.Length>0)detail+=(vi?"\nThay đổi đã ghi nhận trước đây:\n":"\nPreviously recorded differences:\n")+details;
            }
            else if(snap.HardwareChanges.Count==0)
                detail=vi?$"Chưa phát hiện thay đổi được xác minh trong lần quét ({snap.HardwareVerifiedKinds.Length}/5 nhóm). Không kết luận các nhóm thiếu dữ liệu.":$"No confirmed differences in the last scan ({snap.HardwareVerifiedKinds.Length}/5 categories). Unverified categories remain unknown.";
            else detail=details+(vi?"\nĐối chiếu lại thiết bị; chưa kết luận nguyên nhân thay đổi.":"\nReview the devices; the reason for change is not established.");
            return new JarvisResponse(detail,"","",JarvisSeverity.Info,new(){new(vi?"Kiểm tra máy":"Diagnostics",JarvisActionType.OpenTab,6)});
        }

        if(ContainsAny(q,"nang cap ram","ram toi da","toi da ram","nang cap o cung","nang cap ssd","upgrade ram","max ram","upgrade storage","upgrade ssd","storage compatibility","ram compatibility"))
            return new JarvisResponse(UpgradeAdvisor.Describe(snap,vi),"","",JarvisSeverity.Info,
                new(){new(vi?"Kiểm tra máy":"Diagnostics",JarvisActionType.OpenTab,6)});

        // Maintenance questions are read-only and always reuse the same evidence as the diagnostics UI.
        if(ContainsAny(q,"bao tri","bao duong","maintenance","health assessment","kiem tra smart","smart health"))
            return new JarvisResponse(MaintenanceAdvisor.Describe(snap,vi,f,DateTime.UtcNow),"","",JarvisSeverity.Info,
                new(){new(vi?"Kiểm tra máy":"Diagnostics",JarvisActionType.OpenTab,6)});

        // These assistant routes can only open a preview dialog. They never directly invoke a power or process action.
        if (ContainsAny(q,"hen gio tat may","hen gio khoi dong lai","tat may tinh","tat may","khoi dong lai may","shutdown","restart pc","power timer"))
        {
            int minutes=0;
            var match=System.Text.RegularExpressions.Regex.Match(q,@"^(hen gio tat may|hen gio tat may tinh|shutdown in)\s+(\d+)\s*(phut|minutes)$");
            if(match.Success && int.TryParse(match.Groups[2].Value,out int amount)&&amount is >=1 and <=1440)minutes=amount;
            return Reply("Có thể mở Nguồn điện để chọn và xác nhận. Chưa gửi lệnh tắt máy.","Open Power to choose and confirm. No shutdown request sent.",
                actions:new(){new(vi?"Mở hẹn giờ":"Open timer",JarvisActionType.OpenPowerTools,minutes)});
        }
        if(ContainsAny(q,"tac vu chay nen","ung dung bi treo","dong ung dung","buoc dung","background apps","unresponsive app"))
            return Reply("Xem danh sách CPU và RAM độc lập. Chọn ứng dụng để gửi yêu cầu đóng; chưa có tác vụ nào bị dừng.",
                "Review independent CPU and RAM rankings. Select an app to request closure; nothing was stopped.",
                actions:new(){new(vi?"Xem ứng dụng":"Review apps",JarvisActionType.OpenProcessTools)});
        if(ContainsAny(q,"tu van cau hinh","nang cap","tuong thich","tinh nang phan cung","cau hinh cad","cau hinh excel","ai offline","compatibility","upgrade advice"))
        {
            string profile=ContainsAny(q,"cad","autocad")?"cad":ContainsAny(q,"excel")?"excel":ContainsAny(q,"ai offline","local ai")?"ai":"general";
            return new JarvisResponse(WorkloadAdviceService.Describe(snap,vi,profile),"","",JarvisSeverity.Info,
                new(){new(vi?"Mở tư vấn cấu hình":"Open workload advice",JarvisActionType.OpenWorkloadTools)});
        }
        if(ContainsAny(q,"thoi quen","thoi gian su dung","nghi ngoi","su dung lien tuc","usage habits","screen time","break reminder"))
            return new JarvisResponse(UsageHabitTracker.Describe(snap.UsageHabit,vi),"","",JarvisSeverity.Info,
                new(){new(vi?"Mở thói quen sử dụng":"Open usage habits",JarvisActionType.OpenWorkloadTools,1)});
        if(ContainsAny(q,"hoat dong qua lau","may bat lau","may chay lau","uptime","chay bao lau"))
            return new JarvisResponse(WorkloadAdviceService.DescribeUptime(snap,vi),"","",JarvisSeverity.Info,new(){new(vi?"Nguồn điện & hẹn giờ":"Power & timer",JarvisActionType.OpenPowerTools)});
        // Explicit on/off commands are idempotent, never toggles.
        if (Exact("tat tieng", "im lang", "mute", "tat giong", "tat loa", "silent"))
            return Reply("Tắt giọng nói Pulse; văn bản vẫn hoạt động.", "Mute Pulse voice; text remains active.",
                JarvisActionType.SetVoiceOff, actions: new() { new(vi ? "Bật giọng nói" : "Unmute voice", JarvisActionType.SetVoiceOn) }, speak: false);
        if (Exact("bat tieng", "bat giong", "bat loa", "unmute", "speak"))
            return Reply("Bật giọng nói Pulse.", "Enable Pulse voice.", JarvisActionType.SetVoiceOn);

        if (Exact("bat cua so noi", "hien cua so noi", "show floating", "enable floating", "show overlay"))
            return Reply("Bật cửa sổ nổi.", "Enable floating overlay.", JarvisActionType.SetFloatingOn);
        if (Exact("tat cua so noi", "an cua so noi", "hide floating", "disable floating", "hide overlay"))
            return Reply("Tắt cửa sổ nổi.", "Disable floating overlay.", JarvisActionType.SetFloatingOff);
        if (Exact("doi trang thai cua so noi", "toggle floating", "toggle overlay"))
            return Reply("Đổi trạng thái cửa sổ nổi.", "Toggle floating overlay.", JarvisActionType.ToggleFloating);

        if (Exact("bat taskbar", "bat thanh tac vu", "show taskbar", "enable taskbar"))
            return Reply("Bật thông số trên thanh tác vụ.", "Enable taskbar telemetry.", JarvisActionType.SetTaskbarOn);
        if (Exact("tat taskbar", "tat thanh tac vu", "hide taskbar", "disable taskbar"))
            return Reply("Tắt thông số trên thanh tác vụ.", "Disable taskbar telemetry.", JarvisActionType.SetTaskbarOff);
        if (Exact("doi trang thai thanh tac vu", "doi trang thai taskbar", "toggle taskbar"))
            return Reply("Đổi trạng thái thông số thanh tác vụ.", "Toggle taskbar telemetry.", JarvisActionType.ToggleTaskbar);

        if (Exact("kinh toi", "kinh long toi", "liquid glass toi", "glass toi", "dark glass", "liquid glass dark", "chuyen sang liquid glass toi", "bat liquid glass toi"))
            return Reply("Chọn giao diện kính tối.", "Select Liquid Glass Dark.", JarvisActionType.SetLiquidGlassDark);
        if (Exact("kinh sang", "kinh long sang", "liquid glass", "liqui glass", "glass mode", "bat liquid glass", "chuyen sang liquid glass", "bat giao dien liquid glass nhu iphone", "giao dien iphone"))
            return Reply("Chọn giao diện kính sáng.", "Select Liquid Glass.", JarvisActionType.SetLiquidGlass);
        if (Exact("che do toi", "giao dien toi", "dark mode", "bat giao dien toi"))
            return Reply("Chọn giao diện Tối.", "Select Dark theme.", JarvisActionType.SetThemeDark);
        if (Exact("che do sang", "giao dien sang", "light mode", "bat giao dien sang"))
            return Reply("Chọn giao diện Sáng.", "Select Light theme.", JarvisActionType.SetThemeLight);
        if (Exact("doi theme", "doi giao dien", "switch theme"))
            return Reply("Đổi giao diện.", "Cycle theme.", JarvisActionType.ToggleTheme);

        if (Exact("tieng viet", "vietnamese", "noi tieng viet", "giong tieng viet", "pulse vi", "jarvis vi", "doi sang tieng viet", "chuyen sang tieng viet", "switch to vietnamese"))
            return new JarvisResponse("Chuyển Pulse sang Tiếng Việt. Bộ đọc giọng Việt chọn trong Tùy chọn.",
                "Tôi sẽ dùng tiếng Việt.", "Switching to Vietnamese.", JarvisSeverity.Info,
                SettingsAction(), JarvisActionType.SetJarvisVietnamese);
        if (Exact("tieng anh", "english", "noi tieng anh", "giong tieng anh", "pulse en", "jarvis en", "jarvis english", "pulse english", "doi sang tieng anh", "chuyen sang tieng anh", "switch to english"))
            return new JarvisResponse("Switch Pulse to English.", "Chuyển sang tiếng Anh.",
                "Switching to English.", JarvisSeverity.Info, SettingsAction(), JarvisActionType.SetJarvisEnglish);
        if (Exact("doi ngon ngu", "switch language"))
            return Reply("Đổi ngôn ngữ giao diện.", "Switch interface language.", JarvisActionType.ToggleLanguage);

        if (Exact("ghi csv", "bat ghi csv", "log csv", "record csv", "start csv"))
            return Reply("Mở ghi CSV nếu chưa bật; chọn tệp lưu khi được hỏi.", "Start CSV logging if not already running; choose a file when prompted.", JarvisActionType.StartCsvLogging);
        if (Exact("dung csv", "tat ghi csv", "stop csv"))
            return Reply("Dừng ghi CSV nếu đang chạy.", "Stop CSV logging if running.", JarvisActionType.StopCsvLogging);

        if (Exact("chay admin", "chay quyen admin", "chay voi quyen admin", "run as administrator", "run as admin", "elevate", "mo quyen cam bien"))
            return snap.SensorAccessElevated
                ? Reply("Tiến trình đọc cảm biến đã có quyền. Giao diện vẫn có thể ở quyền thường.",
                    "Sensor reader access is already active; the UI may remain standard.", actions: new() { new(vi ? "Xem cảm biến" : "All sensors", JarvisActionType.OpenTab, 5) })
                : Reply("Xin quyền riêng cho tiến trình đọc cảm biến; Windows sẽ yêu cầu xác nhận.",
                    "Request elevation for the sensor reader only; Windows will ask for confirmation.", JarvisActionType.ElevateAdmin);

        if (Exact("test man hinh", "kiem tra man hinh", "kiem tra diem chet", "dead pixel test", "screen test"))
            return Reply("Mở kiểm tra điểm chết màn hình; ESC để thoát.", "Open dead pixel test; Esc to exit.", JarvisActionType.RunDeadPixelTest);
        if (Exact("test phim", "test ban phim", "kiem tra ban phim", "keyboard test"))
            return Reply("Mở kiểm tra bàn phím.", "Open keyboard test.", JarvisActionType.RunKeyboardTest);
        if (Exact("test chuot", "kiem tra chuot", "mouse test"))
            return Reply("Mở kiểm tra chuột.", "Open mouse test.", JarvisActionType.RunMouseTest);
        if (Exact("cai phan mem", "cai app", "mo cai phan mem", "install apps", "install app", "app manager", "mo quan ly phan mem"))
            return Reply("Mở danh sách Cài phần mềm. Chưa cài ứng dụng nào.", "Open App Manager. No software is installed by this command.", JarvisActionType.OpenTab, 7);
        if (Exact("kiem tra may", "mo kiem tra may", "pc diagnostics", "diagnostics", "check pc", "diagnostic", "health check", "kiem tra phan cung"))
            return Reply("Mở trang Kiểm tra máy; chọn phép kiểm tra tại đó.", "Open PC Diagnostics; choose a test there.", JarvisActionType.OpenTab, 6);
        if (Exact("xuat bao cao", "export report", "luu bao cao"))
            return Reply("Mở hộp thoại xuất báo cáo TXT.", "Open report export dialog (TXT).", JarvisActionType.ExportReport);
        if (Exact("cai dat", "tuy chon", "mo cai dat", "settings", "open settings", "config", "cai giong tieng viet"))
            return Reply("Mở Tùy chọn; chọn bộ đọc giọng Việt trong mục Pulse.", "Open Settings; choose the Vietnamese speech engine under Pulse.", JarvisActionType.OpenTab, 9);
        if (Exact("mo cai dat giong windows", "open windows speech settings"))
            return Reply("Mở cài đặt Giọng nói Windows.", "Open Windows Speech Settings.", JarvisActionType.OpenWindowsSpeechSettings);

        // Reject stale telemetry instead of reporting it as live (commands and calendar remain usable).
        if (DateTime.Now - snap.Timestamp > TimeSpan.FromSeconds(Math.Max(30, settings.RefreshIntervalMs / 1000.0 * 3)) &&
            ContainsAny(q, "cpu", "gpu", "nhiet do", "temp", "temperature", "temperatures", "quat", "fan", "pin", "battery", "ram", "memory", "dung luong", "o cung", "storage", "ssd", "disk", "driver", "trinh dieu khien", "pawnio", "tinh trang", "status", "trang thai", "overview", "lag", "cham", "slow"))
            return Reply($"Dữ liệu phần cứng gần nhất lúc {snap.Timestamp:HH:mm:ss}; chưa có mẫu mới. Mở Kiểm tra máy để kiểm tra kết nối cảm biến.",
                $"The latest hardware sample was at {snap.Timestamp:HH:mm:ss}; no fresh sample is available. Open PC Diagnostics to check sensor access.",
                actions: new() { new(vi ? "Mở Kiểm tra máy" : "Open Diagnostics", JarvisActionType.OpenTab, 6) });
        // Read-only routing. Specific topics before broad words, and full word boundaries.
        if (ContainsAny(q, "pawnio", "driver", "trinh dieu khien", "quyen quan tri", "quyen admin", "quyen cam bien", "administrator") &&
            !ContainsAny(q, "nhiet do", "thermal", "temp", "quat", "fan"))
        {
            string viStatus = snap.Cpu.PawnIoInstalled switch { true => "Đã phát hiện PawnIO.", false => "Chưa phát hiện PawnIO.", _ => "Chưa xác minh được PawnIO." };
            string enStatus = snap.Cpu.PawnIoInstalled switch { true => "PawnIO detected.", false => "PawnIO not detected.", _ => "PawnIO state is unverified." };
            return Reply($"{viStatus} Quyền cảm biến: {(snap.SensorAccessElevated ? "đã cấp" : "chưa cấp")}. Vào CPU để cài trình điều khiển PawnIO ngoại tuyến khi cần. Không tự cài.",
                $"{enStatus} Sensor access: {(snap.SensorAccessElevated ? "active" : "not granted")}. Open CPU > PawnIO driver to install offline if needed. No automatic installation.",
                actions: new() { new(vi ? "Mở CPU" : "Open CPU", JarvisActionType.OpenTab, 1) });
        }

        if (ContainsAny(q, "nhiet do", "nong", "ha nhiet", "quat", "temp", "temperature", "temperatures", "thermal", "cooling", "fan", "overheat"))
            return BuildThermalResponse(snap, settings);
        // Rằm is distinct from RAM memory. Vietnamese unaccented fallback requires lunar context.
        if (ContainsAny(q, "am lich", "ngay may", "lich", "hoang dao", "mung 1", "ngay ram", "tet", "lunar", "calendar", "nhac nho", "reminder", "reminders") ||
            rawInput.Normalize(NormalizationForm.FormC).Contains("rằm", StringComparison.OrdinalIgnoreCase))
            return BuildLunarResponse(settings, reminders);
        if (ContainsAny(q, "pin", "chai", "sac", "battery", "wear", "charge", "cycle", "nguon ac", "smart charging", "ac power"))
            return BuildBatteryResponse(snap, settings);
        if (ContainsAny(q, "o cung", "ssd", "hdd", "nvme", "dung luong o", "disk", "storage", "smart", "o c", "day o"))
            return BuildStorageResponse(snap, settings);
        if (ContainsAny(q, "ram", "lag", "cham", "giat", "treo may", "nang", "slow", "memory", "process", "processes", "ung dung", "phan mem nao", "cpu load", "tai cpu", "tai gpu", "gpu load"))
            return BuildPerformanceResponse(snap, settings);
        if (ContainsAny(q, "cau hinh", "thong so", "specs", "cpu", "gpu", "card man hinh", "mainboard", "bios", "chip"))
            return BuildSpecsResponse(snap, settings);
        if (ContainsAny(q, "mang", "wifi", "internet", "network", "uptime", "toc do mang"))
            return BuildNetworkResponse(snap, settings);

        if (ContainsAny(q, "taskbar", "thanh tac vu", "cua so noi", "overlay", "floating"))
            return Reply($"Thông số thanh tác vụ: {(settings.ShowTaskbarOverlay ? "bật" : "tắt")}; cửa sổ nổi: {(settings.ShowFloatingOverlay ? "bật" : "tắt")}. Chọn Tùy chọn để chỉnh. Câu hỏi không thay đổi trạng thái.",
                $"Taskbar telemetry: {(settings.ShowTaskbarOverlay ? "on" : "off")}; floating overlay: {(settings.ShowFloatingOverlay ? "on" : "off")}. Open Settings to adjust. No state changed.", actions: SettingsAction());
        if (ContainsAny(q, "liquid glass", "liqui glass", "kinh long", "giao dien", "theme"))
            return Reply("Giao diện hiện tại: " + settings.ThemeMode + ". Có thể chọn giao diện trong Tùy chọn. Chưa đổi giao diện.",
                "Current theme: " + settings.ThemeMode + ". Choose a theme in Settings. No theme changed.", actions: SettingsAction());
        if (ContainsAny(q, "cai giong", "goi giong", "install voice", "vietnamese voice", "speech settings", "tat tieng", "bat tieng", "mute", "unmute", "giong noi"))
            return Reply($"Giọng Pulse hiện {(settings.JarvisVoiceEnabled ? "bật" : "tắt")}. Trong Tùy chọn > Pulse, chọn giọng Windows, giọng Việt AI R2 đã cài hoặc gói cũ. Chưa thay đổi cài đặt.",
                $"Pulse voice is currently {(settings.JarvisVoiceEnabled ? "on" : "off")}. In Settings > Pulse select Windows voice, installed Vietnamese R2, or an installed legacy pack. No setting changed.", actions: SettingsAction());
        if (ContainsAny(q, "ban phim", "keyboard", "mouse", "chuot", "diem chet", "stress test", "benchmark", "chan doan", "kiem tra may"))
            return Reply("Các phép kiểm tra nằm trong trang Kiểm tra máy. Chỉ chạy khi bạn chọn công cụ.",
                "Tests are in PC Diagnostics. They run only after you choose the tool.", actions: new() { new(vi ? "Mở Kiểm tra máy" : "Open Diagnostics", JarvisActionType.OpenTab, 6) });
        if (ContainsAny(q, "phan mem", "winget", "software", "cai app"))
            return Reply("Cài phần mềm nằm trong danh sách ứng dụng; cần chọn và xác nhận khi cài. Chưa thực hiện cài đặt.",
                "App Manager lists applications; installation requires a selection and confirmation. Nothing installed.", actions: new() { new(vi ? "Mở Cài phần mềm" : "Open App Manager", JarvisActionType.OpenTab, 7) });
        if (Exact("xin chao", "chao", "hello", "hi", "hey", "pulse", "jarvis", "ban la ai", "who are you") ||
            ContainsAny(q, "ban la ai", "who are you"))
            return BuildStartupGreeting(snap, settings);
        if (ContainsAny(q, "huong dan", "tro giup", "help", "lam duoc gi", "phim tat", "lenh", "command"))
            return BuildHelpResponse(settings);
        if (ContainsAny(q, "tong quan", "trang thai", "tinh trang", "bao cao", "status", "overview", "on khong", "khoe khong", "summary"))
            return BuildStatusBriefing(snap, settings);

        return Reply("Pulse là trợ lý cục bộ theo quy tắc, chưa hiểu câu hỏi này. Hãy hỏi nhiệt độ, pin, RAM, cấu hình, trình điều khiển, ổ cứng hoặc âm lịch. Không có thao tác nào được thực hiện.",
            "Pulse is a local rule-based assistant and did not understand this request. Ask about temperatures, battery, RAM, specs, drivers, storage or the calendar. No action was taken.",
            actions: new() { new(vi ? "Xem hướng dẫn" : "Show help", JarvisActionType.SendFollowUp, -1, vi ? "Hướng dẫn" : "Help") });
    }

    // The UI executes this same policy; repeated on/off never changes the requested target value.
    public static bool ApplyStateAction(JarvisActionType action, AppSettings settings)
    {
        switch (action)
        {
            case JarvisActionType.SetVoiceOn: settings.JarvisVoiceEnabled = true; return true;
            case JarvisActionType.SetVoiceOff: settings.JarvisVoiceEnabled = false; return true;
            case JarvisActionType.SetFloatingOn: settings.ShowFloatingOverlay = true; return true;
            case JarvisActionType.SetFloatingOff: settings.ShowFloatingOverlay = false; return true;
            case JarvisActionType.SetTaskbarOn: settings.ShowTaskbarOverlay = true; return true;
            case JarvisActionType.SetTaskbarOff: settings.ShowTaskbarOverlay = false; return true;
            default: return false;
        }
    }

    private JarvisResponse BuildStatusBriefing(HardwareSnapshot snap, AppSettings settings)
    {
        bool vi = settings.UseJarvisVietnamese;
        bool f = settings.UseFahrenheit;
        var health = DiagnosticsService.EvaluateSystemHealth(snap, Array.Empty<SystemErrorEntry>(), vi, f, errorsVerified:false);
        var gpu = snap.PrimaryGpu;

        var sb = new StringBuilder();
        sb.AppendLine(vi
            ? $"📡 BÁO CÁO NHANH HỆ THỐNG — Điểm sức khỏe: {health.DisplayScore}"
            : $"📡 LIVE SYSTEM BRIEFING — Health Score: {health.DisplayScore}");
        sb.AppendLine($"• CPU: {FormattingHelper.FormatTemp(snap.Cpu.PackageTempC, f)} | {(vi ? "Tải" : "Load")} {FormattingHelper.FormatPercent(snap.Cpu.TotalLoadPercent)} | {FormattingHelper.FormatClock(snap.Cpu.CurrentClockMhz)}");
        if (gpu != null)
            sb.AppendLine($"• GPU: {FormattingHelper.FormatTemp(gpu.CoreTempC, f)} | {(vi ? "Tải" : "Load")} {FormattingHelper.FormatPercent(gpu.CoreLoadPercent)} ({gpu.Name})");
        sb.AppendLine(snap.Memory.TotalGb > 0 ? $"• RAM: {snap.Memory.UsedGb:0.1} / {snap.Memory.TotalGb:0.#} GB ({snap.Memory.LoadPercent:0.#}%)" : (vi ? "• RAM: chưa đọc được" : "• RAM: unavailable"));
        sb.AppendLine($"• {(vi ? "Ổ cứng nóng nhất" : "Hottest Drive")}: {FormattingHelper.FormatTemp(snap.HottestDriveTempC, f)} ({snap.Drives.Count} {(vi ? "ổ" : "drives")})");
        if (snap.Battery.Present)
            sb.AppendLine($"• {(vi ? "Pin" : "Battery")}: {FormattingHelper.FormatPercent(snap.Battery.ChargePercent)} | {(vi ? "Chai" : "Wear")} {FormattingHelper.FormatPercent(snap.Battery.WearLevelPercent)} ({FormattingHelper.GetWearAssessment(snap.Battery.WearLevelPercent, vi)})");

        var warnings = health.Items.Where(i => i.Status != "OK").ToList();
        if (warnings.Count > 0)
        {
            sb.AppendLine(vi ? "\n⚠ Cần chú ý:" : "\n⚠ Attention Needed:");
            foreach (var w in warnings)
                sb.AppendLine($"  - {w.Component}: {w.Detail}");
        }
        else
        {
            sb.AppendLine(vi ? "\n✅ Tất cả chỉ số nhiệt độ, RAM, ổ cứng và pin đều trong ngưỡng an toàn." : "\n✅ All thermal, memory, storage, and power metrics are nominal.");
        }

        string spokenVi = $"Báo cáo hệ thống: {health.Summary} " +
                          (snap.Cpu.PackageTempC.HasValue ? $"CPU {Math.Round(snap.Cpu.PackageTempC.Value)} độ C, " : "") +
                          (snap.Memory.TotalGb > 0 ? $"RAM dùng {Math.Round(snap.Memory.LoadPercent)} phần trăm. " : "Chưa đọc được RAM. ") +
                          (warnings.Count > 0 ? $"Có {warnings.Count} mục cần lưu ý." : health.IsComplete ? "Các chỉ số đã đo trong ngưỡng." : "Chưa đủ dữ liệu để kết luận.");
        string spokenEn = $"System briefing. {health.Summary} " +
                          (snap.Cpu.PackageTempC.HasValue ? $"CPU at {Math.Round(FormattingHelper.ToDisplayTemp(snap.Cpu.PackageTempC.Value, f))} degrees, " : "") +
                          (snap.Memory.TotalGb > 0 ? $"RAM at {Math.Round(snap.Memory.LoadPercent)} percent. " : "RAM unavailable. ") +
                          (warnings.Count > 0 ? $"{warnings.Count} advisories require attention." : health.IsComplete ? "Measured readings are within configured thresholds." : "Insufficient data to assess all systems.");

        return new JarvisResponse(
            sb.ToString().TrimEnd(),
            spokenVi,
            spokenEn,
            ComputeOrbSeverity(snap, settings),
            new List<JarvisQuickAction>
            {
                new(vi ? "🩺 Kiểm tra chuyên sâu" : "🩺 Full Diagnostics", JarvisActionType.OpenTab, 6),
                new(vi ? "🌡 Chi tiết nhiệt độ" : "🌡 Thermal Check", JarvisActionType.SendFollowUp, -1, vi ? "Nhiệt độ" : "Temperatures"),
                new(vi ? "📄 Xuất báo cáo TXT" : "📄 Export Report", JarvisActionType.ExportReport)
            });
    }

    private JarvisResponse BuildThermalResponse(HardwareSnapshot snap, AppSettings settings)
    {
        bool vi = settings.UseJarvisVietnamese;
        bool f = settings.UseFahrenheit;
        var sev = ComputeOrbSeverity(snap, settings);

        var sb = new StringBuilder();
        sb.AppendLine(vi ? "🌡 PHÂN TÍCH NHIỆT ĐỘ & TẢN NHIỆT" : "🌡 THERMAL & COOLING ANALYSIS");
        sb.AppendLine( $"• {(vi?"Toàn bộ CPU":"CPU Package")}: {FormattingHelper.FormatTemp(snap.Cpu.PackageTempC, f)} ({(vi ? "ngưỡng cảnh báo" : "warn")} {FormattingHelper.FormatTemp(settings.TempWarningC, f)} / {(vi ? "nguy hiểm" : "crit")} {FormattingHelper.FormatTemp(settings.TempCriticalC, f)})");
        if (snap.CpuThermal is {Valid:true} trend)
        {
            sb.AppendLine("• "+ThermalAdviser.AlertDetail(trend,vi,"CPU",f));
            sb.AppendLine(ThermalAdviser.WindowMetrics(trend,15,vi,f));
        }
        if (snap.PrimaryGpu != null)
            sb.AppendLine($"• GPU ({snap.PrimaryGpu.Name}): {FormattingHelper.FormatTemp(snap.PrimaryGpu.CoreTempC, f)}");
        else sb.AppendLine(vi ? "• GPU: chưa có số liệu" : "• GPU: no readings");
        if (!snap.Cpu.PackageTempC.HasValue)
        {
            string driverVi = snap.Cpu.PawnIoInstalled switch { false => "Chưa thấy PawnIO; vào CPU để cài ngoại tuyến.", true => "Đã có PawnIO; phần cứng hoặc quyền cảm biến có thể chưa hỗ trợ.", _ => "Chưa xác minh trạng thái PawnIO." };
            string driverEn = snap.Cpu.PawnIoInstalled switch { false => "PawnIO not detected; use offline installer in CPU tab.", true => "PawnIO detected; sensor access or hardware may still be unavailable.", _ => "PawnIO state unverified." };
            sb.AppendLine("• " + (vi ? driverVi : driverEn));
        }
        foreach (var d in snap.Drives.Take(3))
            sb.AppendLine($"• {d.MediaType} ({d.Name}): {FormattingHelper.FormatTemp(d.TempC, f)}");
        if (snap.PrimaryFanRpm.HasValue)
            sb.AppendLine($"• {(vi ? "Quạt tản nhiệt" : "Fan Speed")}: {snap.DescribeFanTelemetry(vi)}");
        else
            sb.AppendLine((vi ? "• Quạt: chưa đọc được RPM. " : "• Fan: RPM unavailable. ") + snap.DescribeFanTelemetry(vi));
        if (!snap.PrimarySystemFanRpm.HasValue)
        {
            string vendor=OperationalFanReading.Vendor(snap.Motherboard.SystemManufacturer,snap.Motherboard.Manufacturer,snap.Motherboard.SystemModel);
            string support=vendor switch {"HP"=>"HP PC Hardware Diagnostics","Dell"=>"Dell SupportAssist / diagnostics","ThinkPad" or "Lenovo"=>"Lenovo Diagnostics","ASUS"=>"MyASUS / Fan Xpert","Acer"=>"Acer Care Center / NitroSense",_=>""};
            if(support.Length>0) sb.AppendLine(vi?$"• Có thể đối chiếu quạt với {support} nếu mẫu máy hỗ trợ; không bảo đảm có RPM.":$"• Compare with {support} if supported by the model; RPM output is not guaranteed.");
        }
        if (!snap.Cpu.PackageTempC.HasValue && snap.Cpu.AcpiThermalZoneTempC.HasValue)
            sb.AppendLine(vi ? $"• Vùng ACPI (không phải CPU): {FormattingHelper.FormatTemp(snap.Cpu.AcpiThermalZoneTempC, f)}" :
                $"• ACPI zone (not CPU): {FormattingHelper.FormatTemp(snap.Cpu.AcpiThermalZoneTempC, f)}");
        bool incomplete = !snap.Cpu.PackageTempC.HasValue || snap.PrimaryGpu?.CoreTempC == null
            || snap.Drives.Count == 0 || snap.Drives.Any(d => !d.TempC.HasValue) || !snap.PrimarySystemFanRpm.HasValue;
        bool hasThermal = snap.Cpu.PackageTempC.HasValue || snap.PrimaryGpu?.CoreTempC != null || snap.Drives.Any(d => d.TempC.HasValue);

        var topCpu = snap.TopProcesses.OrderByDescending(p => p.CpuPercent).FirstOrDefault();
        if (topCpu is { CpuPercent: >= 5f })
            sb.AppendLine(vi ? $"• Tác vụ tải CPU cao nhất: {topCpu.Name} ({topCpu.CpuPercent:0.#}%)" : $"• Top CPU Process: {topCpu.Name} ({topCpu.CpuPercent:0.#}%)");

        if (sev >= JarvisSeverity.Warning)
        {
            sb.AppendLine(vi
                ? "\n🛠 Khuyến nghị hạ nhiệt từ Pulse:\n1. Đóng ứng dụng chạy nền đang ngốn CPU cao.\n2. Đặt laptop trên mặt phẳng thoáng / dùng đế tản nhiệt, không che khe gió.\n3. Nếu nhiệt vẫn cao, kiểm tra hệ tản nhiệt theo hướng dẫn của hãng hoặc kỹ thuật viên; chưa đủ dữ liệu để kết luận phải thay keo."
                : "\n🛠 Pulse Cooling Guidance:\n1. Close background processes driving sustained CPU load.\n2. Ensure unobstructed intake vents or use a cooling pad.\n3. If heat persists, inspect the cooling system using OEM guidance or a technician; measurements do not establish that thermal paste needs replacement.");
        }
        else
        {
            sb.AppendLine(incomplete
                ? (vi ? "\nChưa đủ dữ liệu để đánh giá toàn bộ hệ thống." : "\nInsufficient readings to assess the whole system.")
                : (vi ? "\nCác nhiệt độ đo được nằm trong ngưỡng đã cài đặt." : "\nReported temperatures are within the configured thresholds."));
            if (hasThermal && incomplete)
                sb.AppendLine(vi ? "Chỉ các chỉ số đã đọc được mới có thể đánh giá." : "Only available readings can be assessed.");
        }

        string spokenVi = snap.Cpu.PackageTempC.HasValue
            ? $"Nhiệt độ CPU là {Math.Round(FormattingHelper.ToDisplayTemp(snap.Cpu.PackageTempC.Value, f))} độ {(f ? "F" : "C")}" +
              (snap.PrimaryGpu?.CoreTempC is float g ? $", GPU {Math.Round(FormattingHelper.ToDisplayTemp(g, f))} độ {(f ? "F" : "C")}." : ".") +
              (sev >= JarvisSeverity.Warning ? " Nhiệt độ đang hơi cao, bạn nên kiểm tra tản nhiệt."  : incomplete ? " Chưa đủ dữ liệu đánh giá toàn bộ máy." : " Các nhiệt độ đo được trong ngưỡng.")
            : "Hiện chưa đọc được cảm biến nhiệt độ CPU. Hãy kiểm tra quyền cảm biến, trình điều khiển và khả năng phần cứng.";

        string spokenEn = snap.Cpu.PackageTempC.HasValue
            ? $"CPU temperature is {Math.Round(FormattingHelper.ToDisplayTemp(snap.Cpu.PackageTempC.Value, f))} degrees" +
              (snap.PrimaryGpu?.CoreTempC is float gEn ? $", GPU at {Math.Round(FormattingHelper.ToDisplayTemp(gEn, f))} degrees." : ".") +
              (sev >= JarvisSeverity.Warning ? " Thermal levels are elevated."  : incomplete ? " Other readings are incomplete." : " Reported temperatures are within thresholds.")
            : "CPU thermal sensor is unavailable. Check Administrator access, driver and hardware support.";

        var actions = new List<JarvisQuickAction>
        {
            new(vi ? "🌡 Mở Tất cả cảm biến" : "🌡 All Sensors", JarvisActionType.OpenTab, 5),
            new(vi ? "🔥 Kiểm tra tản nhiệt" : "🔥 Thermal Stress Test", JarvisActionType.OpenTab, 6)
        };
        if (!snap.SensorAccessElevated)
            actions.Add(new(vi ? "🛡 Mở quyền cảm biến" : "🛡 Enable sensor access", JarvisActionType.ElevateAdmin));
        if (snap.Cpu.PawnIoInstalled == false)
            actions.Add(new(vi ? "Trình điều khiển PawnIO (CPU)" : "PawnIO driver (CPU)", JarvisActionType.OpenTab, 1));

        return new JarvisResponse(sb.ToString().TrimEnd(), spokenVi, spokenEn, sev, actions);
    }

    private JarvisResponse BuildBatteryResponse(HardwareSnapshot snap, AppSettings settings)
    {
        bool vi = settings.UseJarvisVietnamese;
        var b = snap.Battery;
        if (!b.Present)
        {
            return new JarvisResponse(
                vi ? "🔌 Chưa phát hiện pin. Máy có thể dùng nguồn trực tiếp hoặc chưa đọc được dữ liệu."
                   : "🔌 Battery not detected; this may be a desktop or battery data may be unavailable.",
                "Chưa phát hiện dữ liệu pin.",
                "Battery data has not been detected.",
                JarvisSeverity.Nominal,
                new List<JarvisQuickAction> { new(vi ? "🔋 Mở Tab Pin" : "🔋 Open Battery", JarvisActionType.OpenTab, 4) });
        }

        double? wear = b.WearLevelPercent;
        var sev = wear is >= 40 || (b.ConfirmedOnBattery && b.ChargePercent is <= 20f) ? JarvisSeverity.Warning : JarvisSeverity.Nominal;

        var sb = new StringBuilder();
        sb.AppendLine(vi ? "🔋 CHẨN ĐOÁN PIN & ĐỘ CHAI PIN" : "🔋 BATTERY HEALTH & WEAR DIAGNOSTICS");
        sb.AppendLine($"• {(vi ? "Mức pin" : "Charge")}: {FormattingHelper.FormatPercent(b.ChargePercent)} ({b.DescribePowerState(vi)})");
        sb.AppendLine($"• {(vi ? "Độ chai pin" : "Wear Level")}: {FormattingHelper.FormatPercent(b.WearLevelPercent)} | {(vi ? "Sức khỏe" : "Health")}: {FormattingHelper.FormatPercent(b.HealthPercent)}");
        sb.AppendLine($"• {(vi ? "Đánh giá" : "Assessment")}: {FormattingHelper.GetWearAssessment(b.WearLevelPercent, vi)}");
        if (b.DesignCapacityMwh.HasValue && b.FullChargeCapacityMwh.HasValue)
            sb.AppendLine($"• {(vi ? "Dung lượng" : "Capacity")}: {b.FullChargeCapacityMwh:N0} / {b.DesignCapacityMwh:N0} mWh" + (b.CycleCount.HasValue ? $" • {b.CycleCount} {(vi ? "chu kỳ" : "cycles")}" : ""));
        if (b.ChargeDischargeRateW.HasValue)
            sb.AppendLine($"• {(vi ? "Công suất" : "Rate")}: {b.ChargeDischargeRateW:+0.00;-0.00} W");

        sb.AppendLine(vi
            ? "\n💡 Nếu dùng nguồn AC thường xuyên, bật Smart Charging/giới hạn sạc của hãng nếu có. Trạng thái không sạc không chứng minh giới hạn BIOS đã bật."
            : "\n💡 If often on AC, use supported Smart Charging/manufacturer charge limits. Not charging does not prove a configured BIOS limit.");

        string spokenVi = b.DescribePowerState(true) + ". " + (b.ChargePercent is float charge ? $"Pin hiện còn {Math.Round(charge)} phần trăm. " : "Chưa đọc được mức pin. ") +
            (wear is double knownWear ? $"Độ chai pin {Math.Round(knownWear)} phần trăm, đánh giá {FormattingHelper.GetWearAssessment(wear, true)}." : "Chưa đọc được độ chai pin.");
        string spokenEn = b.DescribePowerState(false) + ". " + (b.ChargePercent is float chargeEn ? $"Battery is at {Math.Round(chargeEn)} percent. " : "Battery charge is unavailable. ") +
            (wear is double knownWearEn ? $"Wear level {Math.Round(knownWearEn)} percent, rated {FormattingHelper.GetWearAssessment(wear, false)}." : "Wear level is unavailable.");

        return new JarvisResponse(
            sb.ToString().TrimEnd(),
            spokenVi,
            spokenEn,
            sev,
            new List<JarvisQuickAction>
            {
                new(vi ? "🔋 Mở Tab Pin" : "🔋 Open Battery Tab", JarvisActionType.OpenTab, 4),
                new(vi ? "📄 Báo cáo Pin Windows" : "📄 Windows Battery Report", JarvisActionType.OpenTab, 6)
            });
    }

    private JarvisResponse BuildPerformanceResponse(HardwareSnapshot snap, AppSettings settings)
    {
        bool vi = settings.UseJarvisVietnamese;
        var sev = snap.Memory.LoadPercent >= 88f || snap.Cpu.TotalLoadPercent is >= 85f ? JarvisSeverity.Warning : JarvisSeverity.Nominal;

        var sb = new StringBuilder();
        sb.AppendLine(vi ? "⚡ PHÂN TÍCH HIỆU NĂNG & ỨNG DỤNG NẶNG" : "⚡ PERFORMANCE & HEAVY PROCESS ANALYSIS");
        sb.AppendLine($"• CPU {(vi ? "Tải" : "Load")}: {FormattingHelper.FormatPercent(snap.Cpu.TotalLoadPercent)} • {FormattingHelper.FormatClock(snap.Cpu.CurrentClockMhz)}");
        sb.AppendLine(snap.Memory.TotalGb > 0 ? $"• RAM: {snap.Memory.UsedGb:0.2} / {snap.Memory.TotalGb:0.2} GB ({snap.Memory.LoadPercent:0.#}%) — {(vi ? "Còn trống" : "Free")}: {snap.Memory.AvailableGb:0.2} GB" : (vi ? "• RAM: chưa đọc được" : "• RAM: unavailable"));
        if (snap.PrimaryGpu is GpuInfo gpu)
            sb.AppendLine($"• GPU {(vi ? "Tải" : "Load")}: {FormattingHelper.FormatPercent(gpu.CoreLoadPercent)} ({gpu.Name})");
        else sb.AppendLine(vi ? "• GPU: chưa có số liệu" : "• GPU: no readings");

        if (snap.TopProcesses.Count > 0)
        {
            sb.AppendLine(vi ? "\n📋 Top tiến trình tiêu tốn tài nguyên nhất:" : "\n📋 Top Resource-Intensive Processes:");
            foreach (var p in snap.TopProcesses.Take(5))
            {
                string mem = p.MemoryMb >= 1024 ? $"{p.MemoryMb / 1024.0:0.00} GB" : $"{p.MemoryMb:0} MB";
                sb.AppendLine($"  • {p.Name} — CPU {p.CpuPercent:0.0}% | RAM {mem}");
            }
        }

        if(snap.TopMemoryProcesses.Count>0)
            sb.AppendLine(vi?$"• RAM cao nhất trong mẫu: {snap.TopMemoryProcesses[0].Name} ({snap.TopMemoryProcesses[0].MemoryMb:0} MB).":$"• Highest RAM in sample: {snap.TopMemoryProcesses[0].Name} ({snap.TopMemoryProcesses[0].MemoryMb:0} MB).");
        if(snap.MonitorCpuPercent.HasValue||snap.MonitorMemoryMb.HasValue)
            sb.AppendLine(vi?$"• Tiến trình đọc cảm biến SysPulse: CPU {FormattingHelper.FormatPercent(snap.MonitorCpuPercent)}, RAM {(snap.MonitorMemoryMb.HasValue?$"{snap.MonitorMemoryMb:0} MB":"—")}.":$"• SysPulse sensor process: CPU {FormattingHelper.FormatPercent(snap.MonitorCpuPercent)}, RAM {(snap.MonitorMemoryMb.HasValue?$"{snap.MonitorMemoryMb:0} MB":"—")}.");
        sb.AppendLine(WorkloadAdviceService.DescribeUptime(snap,vi));
        if (sev >= JarvisSeverity.Warning)
            sb.AppendLine(vi ? "\n🛠 Khuyến nghị: Đóng các ứng dụng/thẻ trình duyệt chiếm RAM/CPU cao ở danh sách trên, hoặc kiểm tra RAM tại mục Kiểm tra máy." : "\n🛠 Guidance: Close top memory/CPU consumers above or run a RAM integrity check in PC Diagnostics.");

        var top = snap.TopProcesses.FirstOrDefault();
        string spokenVi = (snap.Memory.TotalGb > 0 ? $"RAM dùng {Math.Round(snap.Memory.LoadPercent)} phần trăm. " : "Chưa đọc được RAM. ") +
                          (snap.Cpu.TotalLoadPercent is float cpuLoad ? $"CPU tải {Math.Round(cpuLoad)} phần trăm." : "Chưa đọc được tải CPU.") +
                          (top != null ? $" Ứng dụng nặng nhất hiện tại là {top.Name}." : "");
        string spokenEn = (snap.Memory.TotalGb > 0 ? $"RAM utilization is {Math.Round(snap.Memory.LoadPercent)} percent. " : "RAM is unavailable. ") +
                          (snap.Cpu.TotalLoadPercent is float cpuLoadEn ? $"CPU load is {Math.Round(cpuLoadEn)} percent." : "CPU load is unavailable.") +
                          (top != null ? $" Top active process is {top.Name}." : "");

        return new JarvisResponse(
            sb.ToString().TrimEnd(),
            spokenVi,
            spokenEn,
            sev,
            new List<JarvisQuickAction>
            {
                new(vi ? "📊 Tab Tổng quan" : "📊 Overview", JarvisActionType.OpenTab, 0),
                new(vi ? "Xem & xử lý ứng dụng" : "Review apps", JarvisActionType.OpenProcessTools),
                new(vi ? "🧪 Kiểm tra RAM" : "🧪 RAM Test", JarvisActionType.OpenTab, 6)
            });
    }

    private JarvisResponse BuildStorageResponse(HardwareSnapshot snap, AppSettings settings)
    {
        bool vi = settings.UseJarvisVietnamese;
        bool f = settings.UseFahrenheit;
        var sev = snap.HottestDriveTempC is float dt && dt >= settings.DiskTempAlertC ? JarvisSeverity.Critical
            : snap.Drives.Any(d => d.RemainingLifePercent is < 25f) ? JarvisSeverity.Warning
            : JarvisSeverity.Nominal;

        var sb = new StringBuilder();
        sb.AppendLine(vi ? "💾 TÌNH TRẠNG Ổ CỨNG (HDD / SSD / NVMe)" : "💾 STORAGE DRIVES & PARTITIONS");
        if (snap.Drives.Count == 0) sb.AppendLine(vi ? "• Chưa đọc được danh sách ổ cứng." : "• Drive inventory unavailable.");
        foreach (var d in snap.Drives)
        {
            sb.AppendLine($"• {d.Name} [{d.MediaType}] — {FormattingHelper.FormatTemp(d.TempC, f)} | {(vi ? "Sức khỏe" : "Life")}: {FormattingHelper.FormatPercent(d.RemainingLifePercent)} | {d.HealthStatus}");
        }
        if (snap.Partitions.Count > 0)
        {
            sb.AppendLine(vi ? "\n📂 Dung lượng phân vùng:" : "\n📂 Partition Free Space:");
            foreach (var p in snap.Partitions.Take(5))
                sb.AppendLine($"  • {p.DriveLetter} ({p.FileSystem}): {(vi ? "Còn trống" : "Free")} {p.FreeGb:0.1} / {p.TotalGb:0.1} GB ({p.UsedPercent:0.#}% {(vi ? "đã dùng" : "used")})");
        }

        string spokenVi = $"Hệ thống có {snap.Drives.Count} ổ cứng. " +
                          (snap.HottestDriveTempC.HasValue ? $"Nhiệt độ ổ nóng nhất là {Math.Round(snap.HottestDriveTempC.Value)} độ C." : "Chưa đọc được nhiệt độ ổ cứng.");
        string spokenEn = $"Detected {snap.Drives.Count} storage drives. " +
                          (snap.HottestDriveTempC.HasValue ? $"Hottest drive is at {Math.Round(FormattingHelper.ToDisplayTemp(snap.HottestDriveTempC.Value, f))} degrees." : "Drive temperature is unavailable.");

        return new JarvisResponse(
            sb.ToString().TrimEnd(),
            spokenVi,
            spokenEn,
            sev,
            new List<JarvisQuickAction>
            {
                new(vi ? "💾 Tab GPU & Ổ cứng" : "💾 Storage Tab", JarvisActionType.OpenTab, 3),
                new(vi ? "🚀 Đo tốc độ & SMART" : "🚀 Disk Benchmark", JarvisActionType.OpenTab, 6)
            });
    }

    private JarvisResponse BuildLunarResponse(AppSettings settings, IReadOnlyList<ReminderItem> reminders)
    {
        bool vi = settings.UseJarvisVietnamese;
        var today = DateTime.Today;
        var lunar = VietnameseLunarCalendar.FromSolar(today);
        var upcoming = VietnameseLunarCalendar.GetUpcomingEvents(today, 45, vi).Take(3).ToList();

        var sb = new StringBuilder();
        sb.AppendLine(vi ? "🌙 LỊCH ÂM VIỆT NAM & NHẮC NHỞ" : "🌙 VIETNAMESE LUNAR CALENDAR & REMINDERS");
        sb.AppendLine($"• {(vi ? "Dương lịch" : "Solar")}: {today:dd/MM/yyyy}");
        sb.AppendLine($"• {(vi ? "Âm lịch" : "Lunar")}: {lunar.FullLabel(vi)}");
        sb.AppendLine($"• Can Chi: {(vi ? "Ngày" : "Day")} {lunar.DayCanChi} • {(vi ? "Tháng" : "Month")} {lunar.MonthCanChi} • {(vi ? "Tiết khí" : "Solar Term")}: {(vi ? lunar.SolarTermVi : lunar.SolarTermEn)}");
        sb.AppendLine($"• {(vi ? "Giờ Hoàng Đạo" : "Auspicious Hours")}: {(vi ? lunar.AuspiciousHoursVi : lunar.AuspiciousHoursEn)}");

        if (upcoming.Count > 0)
        {
            sb.AppendLine(vi ? "\n⏳ Sự kiện sắp tới:" : "\n⏳ Upcoming Events:");
            foreach (var u in upcoming)
                sb.AppendLine($"  • {(u.DaysRemaining == 0 ? (vi ? "Hôm nay" : "Today") : (vi ? $"Còn {u.DaysRemaining} ngày" : $"In {u.DaysRemaining}d"))}: {u.Name} ({u.SolarDate:dd/MM})");
        }
        int activeCount = reminders.Count(r => r.Enabled);
        sb.AppendLine(vi ? $"\n🔔 Đang bật {activeCount} lịch nhắc nhở cá nhân." : $"\n🔔 {activeCount} personal reminders currently active.");

        string spokenVi = $"Hôm nay là ngày {lunar.Day} tháng {lunar.Month} âm lịch, năm {lunar.YearCanChi}, ngày {lunar.DayCanChi}." +
                          (!string.IsNullOrEmpty(lunar.HolidayVi) ? $" Hôm nay là {lunar.HolidayVi}." : "");
        string spokenEn = $"Today is lunar day {lunar.Day}, month {lunar.Month}, year of {lunar.YearCanChi}." +
                          (!string.IsNullOrEmpty(lunar.HolidayEn) ? $" Today is {lunar.HolidayEn}." : "");

        return new JarvisResponse(
            sb.ToString().TrimEnd(),
            spokenVi,
            spokenEn,
            JarvisSeverity.Nominal,
            new List<JarvisQuickAction>
            {
                new(vi ? "🌙 Mở Lịch Âm & Nhắc nhở" : "🌙 Open Lunar Calendar", JarvisActionType.OpenTab, 8)
            });
    }

    private JarvisResponse BuildSpecsResponse(HardwareSnapshot snap, AppSettings settings)
    {
        bool vi = settings.UseJarvisVietnamese;
        var sb = new StringBuilder();
        sb.AppendLine(vi ? "🖥 THÔNG SỐ PHẦN CỨNG CHÍNH (CPU-Z)" : "🖥 HARDWARE SPECIFICATIONS (CPU-Z)");
        sb.AppendLine($"• CPU: {snap.Cpu.Name}" + (snap.Cpu.PhysicalCores>0 && snap.Cpu.LogicalProcessors>0 ? $" ({snap.Cpu.PhysicalCores}C / {snap.Cpu.LogicalProcessors}T)" : " (--)"));
        sb.AppendLine((snap.Memory.TotalGb > 0 ? $"• RAM: {snap.Memory.TotalGb:0.#} GB" : (vi ? "• RAM: chưa đọc được" : "• RAM: unavailable")) + (snap.Memory.Modules.Count > 0 ? $" ({snap.Memory.Modules.Count}× {snap.Memory.Modules[0].MemoryType} @ {snap.Memory.Modules[0].SpeedMhz} MHz)" : ""));
        foreach (var g in snap.Gpus)
            sb.AppendLine($"• GPU: {g.Name}" + (g.VramTotalMb.HasValue ? $" ({g.VramTotalMb / 1024f:0.#} GB VRAM)" : ""));
        sb.AppendLine($"• Mainboard: {snap.Motherboard.Manufacturer} {snap.Motherboard.Product} (BIOS {snap.Motherboard.BiosVersion})");
        sb.AppendLine($"• OS: {snap.Motherboard.OsName}");
        sb.AppendLine(vi?"Ngày BIOS không phải ngày sản xuất. Chưa xác minh tương thích Windows hoặc giới hạn nâng cấp.":"BIOS date is not manufacture date. Windows compatibility and upgrade limits are unverified.");

        string spokenVi = $"Vi xử lý {snap.Cpu.Name}. " + (snap.Memory.TotalGb>0 ? $"RAM {Math.Round(snap.Memory.TotalGb)} gigabyte" : "Chưa đọc được dung lượng RAM") +
                          (snap.PrimaryGpu != null ? $" và đồ họa {snap.PrimaryGpu.Name}." : ".");
        string spokenEn = $"Processor {snap.Cpu.Name}. " + (snap.Memory.TotalGb>0 ? $"RAM {Math.Round(snap.Memory.TotalGb)} gigabytes" : "RAM capacity unavailable") +
                          (snap.PrimaryGpu != null ? $" and {snap.PrimaryGpu.Name} graphics." : ".");

        return new JarvisResponse(
            sb.ToString().TrimEnd(),
            spokenVi,
            spokenEn,
            JarvisSeverity.Nominal,
            new List<JarvisQuickAction>
            {
                new("CPU-Z", JarvisActionType.OpenTab, 1),
                new("Main & RAM", JarvisActionType.OpenTab, 2),
                new(vi?"Tư vấn cấu hình":"Workload advice", JarvisActionType.OpenWorkloadTools),
                new(vi ? "📄 Xuất báo cáo" : "📄 Export Report", JarvisActionType.ExportReport)
            });
    }

    private JarvisResponse BuildNetworkResponse(HardwareSnapshot snap, AppSettings settings)
    {
        bool vi = settings.UseJarvisVietnamese;
        var text = vi
            ? $"🌐 MẠNG & THỜI GIAN HOẠT ĐỘNG\n" +
              $"• Bộ điều hợp mạng: {(string.IsNullOrWhiteSpace(snap.Network.ActiveAdapter) ? "--" : snap.Network.ActiveAdapter)}\n" +
              $"• Tốc độ hiện tại: ↓ {FormattingHelper.FormatNetSpeed(snap.Network.DownloadBytesPerSec)}  |  ↑ {FormattingHelper.FormatNetSpeed(snap.Network.UploadBytesPerSec)}\n" +
              $"• Thời gian bật máy (Uptime): {snap.Motherboard.Uptime:d\\d\\ hh\\h\\ mm\\m\\ ss\\s}"
            : $"🌐 NETWORK & SYSTEM UPTIME\n" +
              $"• Active Adapter: {(string.IsNullOrWhiteSpace(snap.Network.ActiveAdapter) ? "--" : snap.Network.ActiveAdapter)}\n" +
              $"• Live Throughput: ↓ {FormattingHelper.FormatNetSpeed(snap.Network.DownloadBytesPerSec)}  |  ↑ {FormattingHelper.FormatNetSpeed(snap.Network.UploadBytesPerSec)}\n" +
              $"• System Uptime: {snap.Motherboard.Uptime:d\\d\\ hh\\h\\ mm\\m\\ ss\\s}";

        return new JarvisResponse(
            text,
            $"Tốc độ tải xuống hiện tại là {FormattingHelper.FormatNetSpeed(snap.Network.DownloadBytesPerSec)}.",
            $"Current download speed is {FormattingHelper.FormatNetSpeed(snap.Network.DownloadBytesPerSec)}.",
            JarvisSeverity.Nominal,
            new List<JarvisQuickAction>
            {
                new(vi ? "🌐 Đo độ trễ mạng" : "🌐 Ping & Jitter Test", JarvisActionType.OpenTab, 6)
            });
    }

    private JarvisResponse BuildHelpResponse(AppSettings settings)
    {
        bool vi = settings.UseJarvisVietnamese;
        string text = vi
            ? "🤖 HƯỚNG DẪN TƯƠNG TÁC VỚI Pulse\n" +
              "• Hỏi thông số: \"Tình trạng máy\", \"Nhiệt độ\", \"Độ chai pin\", \"Sao máy chậm?\", \"Ổ cứng\", \"Cấu hình\", \"Âm lịch hôm nay\".\n" +
              "• Điều khiển trực tiếp: \"Kiểm tra máy\", \"Cài phần mềm\", \"Kiểm tra màn hình\", \"Kiểm tra bàn phím\", \"Kiểm tra chuột\", \"Bật/tắt cửa sổ nổi\", \"Bật/tắt thanh tác vụ\", \"Đổi giao diện\", \"Ghi CSV\", \"Tắt tiếng\".\n" +
              "• Nhập giọng nói: Bấm Micrô nếu Windows có bộ nhận dạng ngoại tuyến đúng ngôn ngữ; kiểm tra văn bản rồi gửi. Giọng đọc AI không đồng nghĩa có nhận dạng tiếng Việt ngoại tuyến.\n" +
              "• Phím tắt toàn cục: Ctrl+Alt+J (Mở Pulse), Ctrl+Alt+F (Nổi), Ctrl+Alt+X (Xuyên chuột), Ctrl+Alt+T (Thanh tác vụ)."
            : "🤖 Pulse INTERACTION GUIDE\n" +
              "• Ask Telemetry: \"System status\", \"Temperatures\", \"Battery wear\", \"Why is PC slow?\", \"Storage\", \"Hardware specs\", \"Lunar calendar\".\n" +
              "• Direct Commands: \"PC Diagnostics\", \"Install apps\", \"Dead pixel test\", \"Keyboard test\", \"Mouse test\", \"Toggle floating\", \"Toggle taskbar\", \"Dark mode\", \"Log CSV\", \"Mute\".\n" +
              "• Voice Input: Use Mic if Windows has a matching offline recognizer; review recognized text before sending.\n" +
              "• Global Hotkeys: Ctrl+Alt+J (Summon Pulse), Ctrl+Alt+F (Floating), Ctrl+Alt+X (Click-through), Ctrl+Alt+T (Thanh tác vụ).";

        return new JarvisResponse(
            text,
            "Bạn có thể hỏi nhiệt độ, pin, ứng dụng nặng, lịch âm, hoặc ra lệnh mở kiểm tra máy và cài phần mềm.",
            "You can ask about thermals, battery wear, lag, lunar calendar, or issue direct system commands.",
            JarvisSeverity.Info,
            new List<JarvisQuickAction>
            {
                new(vi ? "📊 Báo cáo nhanh" : "📊 System Brief", JarvisActionType.SendFollowUp, -1, vi ? "Tình trạng máy" : "System status"),
                new(vi ? "🩺 Kiểm tra máy" : "🩺 Diagnostics", JarvisActionType.OpenTab, 6),
                new(vi ? "📦 Cài phần mềm" : "📦 App Manager", JarvisActionType.OpenTab, 7),
                new(vi ? "⚙ Cài đặt Pulse" : "⚙ Pulse Settings", JarvisActionType.OpenTab, 9)
            });
    }

    public static string NormalizeText(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "";
        string formD = input.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(formD.Length);
        foreach (char ch in formD)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat != UnicodeCategory.NonSpacingMark)
                sb.Append(ch == 'đ' ? 'd' : ch);
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    private static bool IsExactCommand(string query, params string[] commands)
    {
        if (query.Contains('?') || query.Contains('？')) return false;
        string normalized = System.Text.RegularExpressions.Regex.Replace(query.Trim().TrimEnd('.', '!').Trim(), @"\s+", " ");
        return commands.Any(command => string.Equals(normalized, command, StringComparison.OrdinalIgnoreCase));
    }

    private static bool ContainsAny(string haystack, params string[] needles)
    {
        string words = " " + System.Text.RegularExpressions.Regex.Replace(haystack, @"[^\p{L}\p{N}]+", " ").Trim() + " ";
        return needles.Any(n => words.Contains(" " + n.Trim() + " ", StringComparison.OrdinalIgnoreCase));
    }
}
