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
    OpenWindowsSpeechSettings = 18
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
    private bool _batteryWearAdvised;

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

        string statusLineVi = !health.IsComplete ? "Chưa đủ dữ liệu để kết luận sức khỏe máy; hãy mở Kiểm tra máy." : health.Score >= 85
            ? "Mọi hệ thống phần cứng đều đang vận hành ổn định."
            : health.Score >= 70
                ? "Hệ thống có vài chỉ số cần lưu ý — bạn có thể bấm Kiểm tra máy."
                : "Phát hiện cảnh báo phần cứng quan trọng — hãy kiểm tra ngay.";

        string statusLineEn = !health.IsComplete ? "Overall health is unverified; open PC Diagnostics." : health.Score >= 85
            ? "All hardware systems are operating within nominal parameters."
            : health.Score >= 70
                ? "A few metrics warrant attention — consider running PC Diagnostics."
                : "Critical hardware alerts detected — immediate inspection recommended.";

        string text = vi
            ? $"{greetingTimeVi}, tôi là Pulse.\n" +
              $"{statusLineVi}\n" +
              $"• Sức khỏe máy: {health.DisplayScore} • CPU {cpuTemp} • RAM {snap.Memory.LoadPercent:0}%{batPart}\n" +
              $"• Hôm nay: {DateTime.Now:dd/MM/yyyy} • {lunar.FullLabel(true)}" +
              (!string.IsNullOrEmpty(lunar.HolidayVi) ? $"\n★ {lunar.HolidayVi}" : "") +
              "\n\nBạn có thể gõ hoặc bấm nút Micro để hỏi về nhiệt độ, độ chai pin, máy lag, lịch Âm hoặc ra lệnh trực tiếp."
            : $"{greetingTimeEn}, I am Pulse.\n" +
              $"{statusLineEn}\n" +
              $"• System Health: {health.DisplayScore} • CPU {cpuTemp} • RAM {snap.Memory.LoadPercent:0}%{batPart}\n" +
              $"• Today: {DateTime.Now:yyyy-MM-dd} • {lunar.FullLabel(false)}" +
              (!string.IsNullOrEmpty(lunar.HolidayEn) ? $"\n★ {lunar.HolidayEn}" : "") +
              "\n\nType or press the Mic button to ask about temperatures, battery wear, lag, lunar calendar, or issue commands.";

        string spokenVi = $"{greetingTimeVi}. Tôi là Pulse. {statusLineVi}";
        string spokenEn = $"{greetingTimeEn}, sir. Pulse is ready. {statusLineEn}";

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
        if (snap.Cpu.PackageTempC is float ct && ct >= settings.TempCriticalC) return JarvisSeverity.Critical;
        if (snap.PrimaryGpu?.CoreTempC is float gt && gt >= settings.TempCriticalC) return JarvisSeverity.Critical;
        if (snap.HottestDriveTempC is float dt && dt >= settings.DiskTempAlertC) return JarvisSeverity.Critical;
        if (snap.Battery.Present && !snap.Battery.IsPluggedIn && snap.Battery.ChargePercent is <= 15f) return JarvisSeverity.Critical;

        if (snap.Cpu.PackageTempC is float ctW && ctW >= settings.TempWarningC) return JarvisSeverity.Warning;
        if (snap.PrimaryGpu?.CoreTempC is float gtW && gtW >= settings.TempWarningC) return JarvisSeverity.Warning;
        if (snap.HottestDriveTempC is float dtW && dtW >= Math.Max(42f, settings.DiskTempAlertC - 8f)) return JarvisSeverity.Warning;
        if (snap.Memory.LoadPercent >= 90f) return JarvisSeverity.Warning;
        if (snap.Battery.Present && !snap.Battery.IsPluggedIn && snap.Battery.ChargePercent is <= 25f) return JarvisSeverity.Warning;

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
            if (snap.Cpu.PackageTempC is float cpuT && cpuT >= settings.TempCriticalC && CanFire("cpu-crit", 5.0))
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
                       : $"Warning, sir. CPU temperature has reached {Math.Round(FormattingHelper.ToDisplayTemp(cpuT, f))} degrees. Check cooling immediately.",
                    $"Warning, sir. CPU temperature is critical at {Math.Round(FormattingHelper.ToDisplayTemp(cpuT, f))} degrees. Please check cooling.",
                    JarvisSeverity.Critical,
                    new List<JarvisQuickAction>
                    {
                        new(vi ? "❄️ Hướng dẫn hạ nhiệt" : "❄️ Cooling Guide", JarvisActionType.SendFollowUp, -1, vi ? "Hướng dẫn hạ nhiệt" : "Cooling advice"),
                        new(vi ? "🌡 Xem cảm biến" : "🌡 Open Sensors", JarvisActionType.OpenTab, 5)
                    }));
            }

            // 2. GPU Critical Thermal Sentinel
            if (snap.PrimaryGpu?.CoreTempC is float gpuT && gpuT >= settings.TempCriticalC && CanFire("gpu-crit", 5.0))
            {
                string tStr = FormattingHelper.FormatTemp(gpuT, f);
                alerts.Add(new JarvisSentinelAlert(
                    "gpu-crit",
                    vi ? $"Cảnh báo quá nhiệt GPU ({tStr})" : $"GPU Thermal Alert ({tStr})",
                    vi ? $"{snap.PrimaryGpu.Name} đang đạt {tStr}. Hướng dẫn: Kiểm tra quạt GPU, vệ sinh bụi khe gió hoặc giới hạn FPS để tránh giảm xung."
                       : $"{snap.PrimaryGpu.Name} reached {tStr}. Guidance: Check GPU fan curve, clear dust, or cap frame rate to avoid thermal throttling.",
                    vi ? $"Cảnh báo! Card đồ họa đang quá nóng ở mức {Math.Round(gpuT)} độ C."
                       : $"Warning, sir. GPU temperature is critical at {Math.Round(FormattingHelper.ToDisplayTemp(gpuT, f))} degrees.",
                    $"Warning, sir. GPU temperature is critical at {Math.Round(FormattingHelper.ToDisplayTemp(gpuT, f))} degrees.",
                    JarvisSeverity.Critical,
                    new List<JarvisQuickAction>
                    {
                        new(vi ? "🎮 Xem GPU" : "🎮 Open GPU", JarvisActionType.OpenTab, 3),
                        new(vi ? "❄️ Mẹo hạ nhiệt" : "❄️ Cooling Guide", JarvisActionType.SendFollowUp, -1, vi ? "Hướng dẫn hạ nhiệt" : "Cooling advice")
                    }));
            }

            // 3. Storage SSD/NVMe Overheat Sentinel
            var hotDrive = snap.Drives.FirstOrDefault(d => d.TempC.HasValue && d.TempC.Value >= settings.DiskTempAlertC);
            if (hotDrive != null && CanFire("disk-crit", 10.0))
            {
                string tStr = FormattingHelper.FormatTemp(hotDrive.TempC, f);
                alerts.Add(new JarvisSentinelAlert(
                    "disk-crit",
                    vi ? $"Ổ cứng quá nóng ({tStr})" : $"Storage Drive Overheat ({tStr})",
                    vi ? $"Ổ {hotDrive.Name} đạt {tStr}. Nhiệt độ cao kéo dài làm giảm tuổi thọ chip nhớ NAND SSD. Hãy tạm dừng sao chép dữ liệu lớn và kiểm tra luồng gió."
                       : $"Drive {hotDrive.Name} reached {tStr}. Sustained heat shortens SSD NAND lifespan. Pause large transfers and verify airflow.",
                    vi ? $"Cảnh báo ổ cứng {hotDrive.MediaType} đang nóng tới {Math.Round(hotDrive.TempC!.Value)} độ C. Bạn nên kiểm tra tản nhiệt ổ cứng."
                       : $"Storage alert. Drive temperature reached {Math.Round(FormattingHelper.ToDisplayTemp(hotDrive.TempC!.Value, f))} degrees.",
                    $"Storage alert, sir. Drive temperature is high at {Math.Round(FormattingHelper.ToDisplayTemp(hotDrive.TempC!.Value, f))} degrees.",
                    JarvisSeverity.Critical,
                    new List<JarvisQuickAction>
                    {
                        new(vi ? "💾 Xem Ổ cứng" : "💾 Open Storage", JarvisActionType.OpenTab, 3),
                        new(vi ? "🩺 Quét S.M.A.R.T." : "🩺 S.M.A.R.T. Scan", JarvisActionType.OpenTab, 6)
                    }));
            }

            // 4. High RAM Pressure Sentinel (>= 92%)
            if (snap.Memory.TotalGb > 0 && snap.Memory.LoadPercent >= 92f && CanFire("ram-high", 8.0))
            {
                var topRam = snap.TopProcesses.OrderByDescending(p => p.MemoryMb).FirstOrDefault();
                string topAppVi = topRam != null ? $" Đang dùng nhiều RAM nhất: {topRam.Name} ({topRam.MemoryMb:0} MB)." : "";
                string topAppEn = topRam != null ? $" Highest RAM consumer: {topRam.Name} ({topRam.MemoryMb:0} MB)." : "";
                alerts.Add(new JarvisSentinelAlert(
                    "ram-high",
                    vi ? $"RAM gần đầy ({snap.Memory.LoadPercent:0}%)" : $"High RAM Pressure ({snap.Memory.LoadPercent:0}%)",
                    vi ? $"Bộ nhớ RAM đã sử dụng {snap.Memory.UsedGb:0.1}/{snap.Memory.TotalGb:0.#} GB ({snap.Memory.LoadPercent:0}%).{topAppVi}\nHướng dẫn: Đóng bớt tab trình duyệt hoặc ứng dụng không cần thiết để tránh giật lag."
                       : $"RAM usage is at {snap.Memory.UsedGb:0.1}/{snap.Memory.TotalGb:0.#} GB ({snap.Memory.LoadPercent:0}%).{topAppEn}\nGuidance: Close unused browser tabs or heavy apps to prevent stuttering.",
                    vi ? $"Lưu ý! Bộ nhớ RAM đang đầy {Math.Round(snap.Memory.LoadPercent)} phần trăm.{topAppVi}"
                       : $"Memory alert. RAM usage is at {Math.Round(snap.Memory.LoadPercent)} percent.",
                    $"Attention, sir. Memory utilization is at {Math.Round(snap.Memory.LoadPercent)} percent.",
                    JarvisSeverity.Warning,
                    new List<JarvisQuickAction>
                    {
                        new(vi ? "⚡ Xem Top Ứng dụng" : "⚡ Top Processes", JarvisActionType.SendFollowUp, -1, vi ? "Máy bị lag" : "Why is PC slow"),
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
                    vi ? $"Ổ C: đã dùng {sysPart.UsedPercent:0.#}%, chỉ còn {sysPart.FreeGb:0.1} GB trống. Điều này khiến Windows chạy chậm và giảm tốc độ SSD. Hãy dọn file rác hoặc chuyển dữ liệu sang ổ khác."
                       : $"System drive C: is {sysPart.UsedPercent:0.#}% full with only {sysPart.FreeGb:0.1} GB free. Free up space to maintain Windows & SSD performance.",
                    vi ? $"Lưu ý! Ổ đĩa C chỉ còn {sysPart.FreeGb:0.1} gigabyte trống. Bạn nên dọn dẹp ổ đĩa sớm."
                       : $"System drive C is running critically low on free space.",
                    $"Advisory, sir. System drive C has only {sysPart.FreeGb:0.1} gigabytes remaining.",
                    JarvisSeverity.Warning,
                    new List<JarvisQuickAction>
                    {
                        new(vi ? "💾 Xem phân vùng" : "💾 View Partitions", JarvisActionType.OpenTab, 3)
                    }));
            }

            // 6. Battery Critical Low (<= 15% unplugged)
            if (snap.Battery.Present && !snap.Battery.IsPluggedIn && snap.Battery.ChargePercent is float bp && bp <= 15f && CanFire("bat-low", 10.0))
            {
                alerts.Add(new JarvisSentinelAlert(
                    "bat-low",
                    vi ? $"Pin yếu nghiêm trọng ({bp:0}%)" : $"Critical Battery Level ({bp:0}%)",
                    vi ? $"Pin chỉ còn {bp:0}%. Hãy cắm sạc ngay để tránh sập nguồn đột ngột và bảo vệ tuổi thọ cell pin Lithium."
                       : $"Battery is at {bp:0}%. Please connect power immediately to avoid sudden shutdown and Lithium cell stress.",
                    vi ? $"Cảnh báo pin yếu! Pin chỉ còn {Math.Round(bp)} phần trăm, bạn hãy cắm sạc ngay."
                       : $"Warning, sir. Battery power is critically low at {Math.Round(bp)} percent.",
                    $"Warning, sir. Battery power is critically low at {Math.Round(bp)} percent. Recommend connecting power.",
                    JarvisSeverity.Critical,
                    new List<JarvisQuickAction>
                    {
                        new(vi ? "🔋 Tab Pin" : "🔋 Open Battery", JarvisActionType.OpenTab, 4)
                    }));
            }

            // 7. Anti-Wear Charge Limit Guidance (actively charging >= limit)
            if (settings.EnableBatteryChargeLimitAlert && snap.Battery.Present &&
                (snap.Battery.IsCharging || snap.Battery.ChargeDischargeRateW > 0.5f) &&
                snap.Battery.ChargePercent is float curPct && curPct >= settings.BatteryChargeLimitPercent &&
                CanFire("bat-limit", 25.0))
            {
                alerts.Add(new JarvisSentinelAlert(
                    "bat-limit",
                    vi ? $"Pin đạt {curPct:0}% — Nên rút sạc chống chai" : $"Battery at {curPct:0}% — Anti-Wear Limit",
                    vi ? $"Pin đã sạc tới ngưỡng bảo vệ {settings.BatteryChargeLimitPercent}% (độ chai hiện tại: {FormattingHelper.FormatPercent(snap.Battery.WearLevelPercent)}). Rút sạc hoặc bật giới hạn sạc BIOS giúp tăng gấp đôi tuổi thọ pin."
                       : $"Battery reached your {settings.BatteryChargeLimitPercent}% anti-wear target (current wear: {FormattingHelper.FormatPercent(snap.Battery.WearLevelPercent)}). Unplugging preserves long-term cell health.",
                    vi ? $"Nhắc nhở bảo vệ pin: Pin đã đạt {Math.Round(curPct)} phần trăm, bạn nên rút sạc để chống chai pin."
                       : $"Battery advisory. Charge has reached {Math.Round(curPct)} percent. Unplugging is advised to reduce wear.",
                    $"Battery advisory, sir. Charge has reached {Math.Round(curPct)} percent. Recommend unplugging to reduce wear.",
                    JarvisSeverity.Info,
                    new List<JarvisQuickAction>
                    {
                        new(vi ? "🔋 Xem Pin & Độ chai" : "🔋 Battery Health", JarvisActionType.OpenTab, 4)
                    }));
            }

            // 8. High Battery Wear One-Time Advisory (>= 35%)
            if (!_batteryWearAdvised && snap.Battery.Present && snap.Battery.WearLevelPercent is double wear && wear >= 35.0)
            {
                _batteryWearAdvised = true;
                alerts.Add(new JarvisSentinelAlert(
                    "bat-wear",
                    vi ? $"Độ chai pin cao ({wear:0.#}%)" : $"Elevated Battery Wear ({wear:0.#}%)",
                    vi ? $"Pin laptop đã chai {wear:0.#}% (sức khỏe còn {FormattingHelper.FormatPercent(snap.Battery.HealthPercent)}). Bạn có thể xuất Báo cáo Pin Windows chuyên sâu ở mục Kiểm tra máy để theo dõi."
                       : $"Laptop battery wear is at {wear:0.#}% (health {FormattingHelper.FormatPercent(snap.Battery.HealthPercent)}). Consider generating a Windows Battery Report in PC Diagnostics.",
                    vi ? $"Lưu ý sức khỏe pin: Pin laptop của bạn đã chai {Math.Round(wear)} phần trăm."
                       : $"Battery health notice. Battery wear is currently at {Math.Round(wear)} percent.",
                    $"Battery health notice, sir. Wear level is at {Math.Round(wear)} percent.",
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

        if (string.IsNullOrWhiteSpace(q))
            return BuildStatusBriefing(snap, settings);

        // 1. Direct App Controls (Voice / Text commands that act immediately!)
        if (ContainsAny(q, "tat tieng", "im lang", "mute", "tat giong", "tat loa", "silent"))
        {
            return new JarvisResponse(
                vi ? "Đã tắt giọng nói Pulse Tôi vẫn hiển thị phản hồi văn bản và cảnh báo nổi trên màn hình."
                   : "Pulse voice muted. Text telemetry and visual HUD alerts remain active.",
                "", "", JarvisSeverity.Info,
                new List<JarvisQuickAction> { new(vi ? "🔊 Bật lại giọng nói" : "🔊 Unmute Voice", JarvisActionType.ToggleVoice) },
                DirectAction: JarvisActionType.ToggleVoice);
        }

        if (ContainsAny(q, "bat tieng", "bat giong", "bat loa", "unmute", "speak"))
        {
            return new JarvisResponse(
                vi ? "Đã bật giọng nói tương tác Pulse Sẵn sàng phục vụ!"
                   : "Pulse voice synthesis enabled. At your service, sir.",
                "Đã bật giọng nói tương tác. Tôi luôn sẵn sàng hỗ trợ bạn.",
                "Voice systems online, sir. At your service.",
                JarvisSeverity.Nominal,
                new List<JarvisQuickAction>(),
                DirectAction: JarvisActionType.ToggleVoice);
        }

        if (ContainsAny(q, "cua so noi", "floating", "overlay"))
        {
            return new JarvisResponse(
                vi ? "Đang chuyển đổi trạng thái Cửa sổ nổi thông số (Floating Overlay)."
                   : "Toggling the Floating Hardware Overlay.",
                "Đã chuyển đổi cửa sổ nổi thông số.",
                "Toggling floating telemetry overlay, sir.",
                JarvisSeverity.Nominal,
                new List<JarvisQuickAction> { new(vi ? "⚙ Tùy chọn hiển thị" : "⚙ Display Settings", JarvisActionType.OpenTab, 9) },
                DirectAction: JarvisActionType.ToggleFloating);
        }

        if (ContainsAny(q, "taskbar", "thanh tac vu"))
        {
            return new JarvisResponse(
                vi ? "Đang chuyển đổi hiển thị thanh thông số trên Taskbar."
                   : "Toggling the Taskbar Monitor Bar.",
                "Đã chuyển đổi hiển thị trên thanh Taskbar.",
                "Toggling taskbar telemetry bar, sir.",
                JarvisSeverity.Nominal,
                new List<JarvisQuickAction> { new(vi ? "⚙ Tùy chọn Taskbar" : "⚙ Taskbar Settings", JarvisActionType.OpenTab, 9) },
                DirectAction: JarvisActionType.ToggleTaskbar);
        }

        if (ContainsAny(q, "liquid glass", "liqui glass", "kinh long", "giao dien iphone", "glass mode", "glass toi", "dark glass"))
        {
            bool wantDark = ContainsAny(q, "toi", "dem", "dark", "midnight");
            return new JarvisResponse(
                wantDark
                    ? (vi ? "Đang kích hoạt giao diện Liquid Glass Tối (Kính lỏng iPhone — bản Đêm) với hiệu ứng khúc xạ ánh sáng và nền Acrylic Windows 11."
                          : "Activating Liquid Glass Dark (iPhone Midnight Crystal) with specular glass refraction and Windows 11 Acrylic backdrop.")
                    : (vi ? "Đang kích hoạt giao diện Liquid Glass (Kính lỏng phong cách iPhone iOS 26) với thẻ kính mờ, phản xạ ánh sáng và bo cong mượt mà."
                          : "Activating iPhone-style Liquid Glass (Frosted Crystal Light) with specular glass highlights and Windows 11 backdrop."),
                wantDark ? "Đã kích hoạt giao diện Liquid Glass tối." : "Đã kích hoạt giao diện Liquid Glass phong cách iPhone.",
                wantDark ? "Activating Midnight Liquid Glass interface, sir." : "Activating iPhone style Liquid Glass interface, sir.",
                JarvisSeverity.Nominal,
                new List<JarvisQuickAction>
                {
                    new(vi ? "💧 Liquid Glass Sáng" : "💧 Liquid Glass Light", JarvisActionType.SetLiquidGlass),
                    new(vi ? "🌌 Liquid Glass Tối" : "🌌 Liquid Glass Dark", JarvisActionType.SetLiquidGlassDark)
                },
                DirectAction: wantDark ? JarvisActionType.SetLiquidGlassDark : JarvisActionType.SetLiquidGlass);
        }

        if (ContainsAny(q, "che do toi", "che do sang", "giao dien sang", "giao dien toi", "dark mode", "light mode", "doi theme", "switch theme"))
        {
            return new JarvisResponse(
                vi ? "Đang chuyển đổi chủ đề giao diện (Tối / Sáng / Liquid Glass / Glass Tối)."
                   : "Cycling interface theme (Dark / Light / Liquid Glass / Glass Dark).",
                "Đã chuyển đổi chủ đề giao diện.",
                "Switching visual interface theme, sir.",
                JarvisSeverity.Nominal,
                new List<JarvisQuickAction>
                {
                    new(vi ? "💧 Liquid Glass" : "💧 Liquid Glass", JarvisActionType.SetLiquidGlass),
                    new(vi ? "🌌 Glass Tối" : "🌌 Glass Dark", JarvisActionType.SetLiquidGlassDark)
                },
                DirectAction: JarvisActionType.ToggleTheme);
        }

        if (ContainsAny(q, "cai giong", "goi giong", "install voice", "vietnamese voice", "speech settings"))
        {
            if (settings.JarvisVietnameseVoiceMode == "local")
                return new JarvisResponse(
                    vi ? "Mở Tùy chọn hiển thị → Pulse → Tải giọng AI cục bộ." : "Open Settings → Pulse → Download local AI voice.",
                    "Mở cài đặt giọng Việt cục bộ.", "Open localized voice settings.", JarvisSeverity.Info,
                    new List<JarvisQuickAction> { new(vi ? "Mở cài đặt" : "Open settings", JarvisActionType.OpenTab, 9) });

            return new JarvisResponse(
                vi ? "Đang mở Cài đặt Giọng nói Windows (Settings → Time & language → Speech). Bạn hãy bấm 'Add voices' → chọn 'Vietnamese (Microsoft An)' để Pulse đọc giọng Tiếng Việt bản địa!"
                   : "Opening Windows Speech Settings. Click 'Add voices' → select 'Vietnamese (Microsoft An)' to enable native offline Vietnamese TTS for Pulse!",
                "Đang mở cài đặt giọng nói Windows để tải gói giọng Tiếng Việt.",
                "Opening Windows Speech settings to install the Vietnamese voice pack, sir.",
                JarvisSeverity.Info,
                new List<JarvisQuickAction>
                {
                    new(vi ? "🇻🇳 Chuyển Pulse sang Tiếng Việt" : "🇻🇳 Switch Pulse to Vietnamese", JarvisActionType.SetJarvisVietnamese)
                },
                DirectAction: JarvisActionType.OpenWindowsSpeechSettings);
        }

        if (IsExactCommand(q, "tieng viet", "vietnamese", "noi tieng viet", "giong tieng viet", "pulse vi", "jarvis vi", "doi sang tieng viet", "chuyen sang tieng viet", "switch to vietnamese"))
        {
            return new JarvisResponse(
                "Đã chuyển ngôn ngữ trợ lý ảo Pulse sang Tiếng Việt! Bạn có thể bấm nút [VI] trên thanh tiêu đề để chuyển nhanh VI / EN hoặc cài gói giọng Microsoft An của Windows.",
                "Xin chào, tôi là trợ lý ảo Pulse Tôi đã chuyển sang chế độ Tiếng Việt và sẵn sàng hỗ trợ bạn.",
                "Pulse has been switched to Vietnamese mode, sir.",
                JarvisSeverity.Nominal,
                new List<JarvisQuickAction>
                {
                    new("⬇ Cài giọng Tiếng Việt (Windows)", JarvisActionType.OpenWindowsSpeechSettings),
                    new("⚙ Cài đặt Pulse", JarvisActionType.OpenTab, 9)
                },
                DirectAction: JarvisActionType.SetJarvisVietnamese);
        }

        if (IsExactCommand(q, "tieng anh", "english", "noi tieng anh", "giong tieng anh", "pulse en", "jarvis en", "jarvis english", "pulse english", "doi sang tieng anh", "chuyen sang tieng anh", "switch to english"))
        {
            return new JarvisResponse(
                "Switched Pulse virtual assistant language to English. Click the [EN] pill in the HUD header anytime to switch back to Tiếng Việt.",
                "Đã chuyển trợ lý ảo sang tiếng Anh.",
                "Pulse language switched to English, sir. At your service.",
                JarvisSeverity.Nominal,
                new List<JarvisQuickAction>
                {
                    new("🇻🇳 Chuyển lại Tiếng Việt", JarvisActionType.SetJarvisVietnamese)
                },
                DirectAction: JarvisActionType.SetJarvisEnglish);
        }

        if (IsExactCommand(q, "doi ngon ngu", "switch language"))
        {
            return new JarvisResponse(
                vi ? "Đang chuyển đổi ngôn ngữ giao diện ứng dụng VI / EN."
                   : "Switching application interface language between English and Vietnamese.",
                "Đã chuyển đổi ngôn ngữ giao diện.",
                "Switching interface language, sir.",
                JarvisSeverity.Nominal,
                new List<JarvisQuickAction>(),
                DirectAction: JarvisActionType.ToggleLanguage);
        }

        if (ContainsAny(q, "ghi csv", "log csv", "dung csv", "record csv"))
        {
            return new JarvisResponse(
                vi ? "Đang bật/tắt tính năng ghi Log thông số phần cứng ra file CSV."
                   : "Toggling continuous CSV telemetry logging.",
                "Đã chuyển đổi chế độ ghi log CSV.",
                "Toggling CSV telemetry logging, sir.",
                JarvisSeverity.Nominal,
                new List<JarvisQuickAction>(),
                DirectAction: JarvisActionType.ToggleCsvLogging);
        }

        if (IsExactCommand(q, "chay admin", "chay quyen admin", "chay voi quyen admin", "run as administrator", "elevate"))
        {
            return snap.SensorAccessElevated
                ? new JarvisResponse(
                    vi ? "Quyền đọc cảm biến đã được cấp. Giao diện không cần quyền Admin; cảm biến còn phụ thuộc driver và phần cứng."
                       : "Elevated sensor access is active. Sensor availability still depends on hardware and drivers.",
                    "Ứng dụng đã có quyền Quản trị viên đầy đủ.",
                    "Already running with full administrator privileges, sir.",
                    JarvisSeverity.Nominal,
                    new List<JarvisQuickAction> { new(vi ? "🌡 Xem cảm biến" : "🌡 All Sensors", JarvisActionType.OpenTab, 5) })
                : new JarvisResponse(
                    vi ? "Đang xin quyền riêng cho tiến trình đọc cảm biến. Cửa sổ Pulse vẫn chạy quyền thường."
                       : "Requesting elevation for the sensor reader only. The UI stays standard.",
                    "Đang xin quyền quản trị viên để mở khóa đầy đủ cảm biến.",
                    "Requesting administrator elevation for full sensor telemetry, sir.",
                    JarvisSeverity.Info,
                    new List<JarvisQuickAction>(),
                    DirectAction: JarvisActionType.ElevateAdmin);
        }

        if (ContainsAny(q, "test man hinh", "diem chet", "dead pixel", "screen test"))
        {
            return new JarvisResponse(
                vi ? "Đang mở công cụ Kiểm tra Điểm chết & Hở sáng Màn hình toàn màn hình. Bấm chuột trái/Space đổi màu, nhấn ESC để thoát."
                   : "Launching full-screen Dead Pixel & Backlight Bleed Tester. Click or press Space to cycle colors, ESC to exit.",
                "Đang mở trình kiểm tra điểm chết màn hình.",
                "Launching full-screen display diagnostic, sir.",
                JarvisSeverity.Info,
                new List<JarvisQuickAction>(),
                DirectAction: JarvisActionType.RunDeadPixelTest);
        }

        if (ContainsAny(q, "test phim", "ban phim", "keyboard"))
        {
            return new JarvisResponse(
                vi ? "Đang mở trình Kiểm tra Bàn phím & phát hiện lỗi lặp phím (Chatter <25ms)."
                   : "Launching Visual Keyboard Matrix & Chatter Tester.",
                "Đang mở trình kiểm tra bàn phím.",
                "Launching keyboard matrix diagnostic, sir.",
                JarvisSeverity.Info,
                new List<JarvisQuickAction>(),
                DirectAction: JarvisActionType.RunKeyboardTest);
        }

        if (ContainsAny(q, "test chuot", "kiem tra chuot", "polling rate", "mouse test"))
        {
            return new JarvisResponse(
                vi ? "Đang mở trình Kiểm tra Chuột (5 nút, cuộn, lỗi double-click & đo Polling Rate Hz)."
                   : "Launching Mouse Button, Double-Click & Polling Rate Tester.",
                "Đang mở trình kiểm tra chuột và tần số phản hồi.",
                "Launching mouse polling rate diagnostic, sir.",
                JarvisSeverity.Info,
                new List<JarvisQuickAction>(),
                DirectAction: JarvisActionType.RunMouseTest);
        }

        if (ContainsAny(q, "cai phan mem", "cai app", "phan mem", "winget", "install app", "software", "cap nhat ung dung"))
        {
            return new JarvisResponse(
                vi ? "Đang mở Tab Cài phần mềm (85 ứng dụng chuẩn Microsoft winget + 4 gói cài nhanh 1-click cho Văn phòng, Mới cài Win, Kỹ thuật viên và Lập trình viên)."
                   : "Opening the App Manager (85 verified Microsoft winget apps + 4 one-click presets for Office, Fresh Windows, PC Tech, and Developers).",
                "Đang mở kho cài đặt phần mềm tự động với 85 ứng dụng chuẩn.",
                "Opening the software installer and package manager, sir.",
                JarvisSeverity.Info,
                new List<JarvisQuickAction> { new(vi ? "📦 Mở Cài phần mềm" : "📦 Open App Manager", JarvisActionType.OpenTab, 7) },
                DirectAction: JarvisActionType.OpenTab,
                DirectTabIndex: 7);
        }

        if (ContainsAny(q, "kiem tra may", "chan doan", "stress test", "benchmark", "diagnostic", "health check", "kiem tra phan cung"))
        {
            var health = DiagnosticsService.EvaluateSystemHealth(snap, Array.Empty<SystemErrorEntry>(), vi, f, errorsVerified:false);
            var issues = health.Items.Where(i => i.Status != "OK").Select(i => $"• {i.Component}: {i.Detail}").ToList();
            string issueText = issues.Count > 0
                ? "\n" + string.Join("\n", issues)
                : (vi ? "\n• Tất cả hạng mục đều đạt chuẩn tốt." : "\n• All monitored components are healthy.");

            return new JarvisResponse(
                vi ? $"Điểm sức khỏe hệ thống hiện tại: {health.DisplayScore}.{issueText}\n\nĐang mở Tab Kiểm tra máy chuyên sâu (CPU Stress, Disk/RAM Benchmark, Màn hình, Phím, Chuột, Loa, S.M.A.R.T., Lỗi BSOD)."
                   : $"Current System Health Score: {health.DisplayScore}.{issueText}\n\nOpening PC Diagnostics (CPU Stress, Disk/RAM Benchmarks, Display/Keyboard/Mouse/Audio Testers, Deep S.M.A.R.T., BSOD Scanner).",
                vi ? $"Đang mở trung tâm kiểm tra chuyên sâu để xác minh sức khỏe máy."
                   : $"Opening deep diagnostics to verify system health.",
                $"Opening deep diagnostics to verify system health.",
                !health.IsComplete ? JarvisSeverity.Warning : health.Score >= 85 ? JarvisSeverity.Nominal : health.Score >= 65 ? JarvisSeverity.Warning : JarvisSeverity.Critical,
                new List<JarvisQuickAction>
                {
                    new(vi ? "🖥 Test màn hình" : "🖥 Dead Pixel Test", JarvisActionType.RunDeadPixelTest),
                    new(vi ? "⌨ Test bàn phím" : "⌨ Keyboard Test", JarvisActionType.RunKeyboardTest),
                    new(vi ? "🖱 Test chuột" : "🖱 Mouse Test", JarvisActionType.RunMouseTest)
                },
                DirectAction: JarvisActionType.OpenTab,
                DirectTabIndex: 6);
        }

        if (ContainsAny(q, "xuat bao cao", "export report", "luu bao cao"))
        {
            return new JarvisResponse(
                vi ? "Đang mở hộp thoại Xuất báo cáo phần cứng (TXT)."
                   : "Opening Hardware Report Export dialog (TXT).",
                "Đang mở hộp thoại xuất báo cáo phần cứng.",
                "Opening hardware report export, sir.",
                JarvisSeverity.Info,
                new List<JarvisQuickAction>(),
                DirectAction: JarvisActionType.ExportReport);
        }

        if (ContainsAny(q, "cai dat", "tuy chon", "settings", "config"))
        {
            return new JarvisResponse(
                vi ? "Đang mở Tab Tùy chọn hiển thị & Cài đặt (nơi tùy chỉnh Overlay nổi, Taskbar, Âm lịch, Cảnh báo và Giọng nói Pulse)."
                   : "Opening Settings (configure Floating Overlay, Taskbar, Alerts, Backup, and Pulse Voice).",
                "Đang mở trang cài đặt.",
                "Opening system settings, sir.",
                JarvisSeverity.Info,
                new List<JarvisQuickAction>(),
                DirectAction: JarvisActionType.OpenTab,
                DirectTabIndex: 9);
        }

        // 2. Thermal & Cooling Analysis
        if (ContainsAny(q, "nhiet do", "nong", "ha nhiet", "quat", "temp", "thermal", "cool", "fan", "overheat"))
            return BuildThermalResponse(snap, settings);

        // 3. Battery & Wear Analysis
        if (ContainsAny(q, "pin", "chai", "sac", "battery", "wear", "charge", "cycle"))
            return BuildBatteryResponse(snap, settings);

        // 4. RAM, Lag & Heavy Processes
        if (ContainsAny(q, "ram", "lag", "cham", "giat", "do", "nang", "slow", "memory", "process", "ung dung"))
            return BuildPerformanceResponse(snap, settings);

        // 5. Storage HDD/SSD/NVMe & Free Space
        if (ContainsAny(q, "o cung", "ssd", "hdd", "nvme", "dung luong", "disk", "storage", "smart", "o c", "day o"))
            return BuildStorageResponse(snap, settings);

        // 6. Lunar Calendar & Reminders
        if (ContainsAny(q, "am lich", "ngay may", "lich", "hoang dao", "mung 1", "ram", "tet", "lunar", "calendar", "nhac nho", "reminder"))
            return BuildLunarResponse(settings, reminders);

        // 7. Hardware Specs (CPU-Z)
        if (ContainsAny(q, "cau hinh", "thong so", "specs", "cpu", "gpu", "card man hinh", "mainboard", "bios", "chip"))
            return BuildSpecsResponse(snap, settings);

        // 8. Network & Uptime
        if (ContainsAny(q, "mang", "wifi", "internet", "network", "uptime", "toc do mang"))
            return BuildNetworkResponse(snap, settings);

        // 9. Greetings / Identity
        if (ContainsAny(q, "xin chao", "chao", "hello", "hi ", "hey", "pulse", "jarvis", "ban la ai", "who are you"))
            return BuildStartupGreeting(snap, settings);

        // 10. Help & Hotkeys
        if (ContainsAny(q, "huong dan", "tro giup", "help", "lam duoc gi", "phim tat", "lenh", "command"))
            return BuildHelpResponse(settings);

        // 11. System Status Briefing (also default intelligent response)
        if (ContainsAny(q, "tong quan", "trang thai", "tinh trang", "bao cao", "status", "overview", "on khong", "khoe khong", "summary"))
            return BuildStatusBriefing(snap, settings);

        // Intelligent fallback: give concise live briefing + suggest matching commands
        var brief = BuildStatusBriefing(snap, settings);
        string hint = vi
            ? $"Tôi chưa rõ ý lệnh \"{rawInput.Trim()}\", nên đã tổng hợp nhanh tình trạng máy cho bạn:\n\n{brief.Text}\n\n💡 Thử hỏi: \"Nhiệt độ máy\", \"Độ chai pin\", \"Sao máy lag?\", \"Âm lịch hôm nay\", \"Kiểm tra máy\", hoặc \"Cài phần mềm\"."
            : $"I didn't recognize \"{rawInput.Trim()}\" as a specific command, so here is your live telemetry briefing:\n\n{brief.Text}\n\n💡 Try asking: \"Temperatures\", \"Battery wear\", \"Why is PC slow?\", \"Lunar calendar\", \"PC Diagnostics\", or \"Install apps\".";

        return brief with { Text = hint };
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
        sb.AppendLine($"• RAM: {snap.Memory.UsedGb:0.1} / {snap.Memory.TotalGb:0.#} GB ({snap.Memory.LoadPercent:0.#}%)");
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
                          $"RAM dùng {Math.Round(snap.Memory.LoadPercent)} phần trăm. " +
                          (warnings.Count > 0 ? $"Có {warnings.Count} mục cần lưu ý." : "Tất cả đều ổn định.");
        string spokenEn = $"System briefing. {health.Summary} " +
                          (snap.Cpu.PackageTempC.HasValue ? $"CPU at {Math.Round(FormattingHelper.ToDisplayTemp(snap.Cpu.PackageTempC.Value, f))} degrees, " : "") +
                          $"RAM at {Math.Round(snap.Memory.LoadPercent)} percent. " +
                          (warnings.Count > 0 ? $"{warnings.Count} advisories require attention." : "All systems nominal.");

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
        sb.AppendLine($"• CPU Package: {FormattingHelper.FormatTemp(snap.Cpu.PackageTempC, f)} ({(vi ? "ngưỡng cảnh báo" : "warn")} {FormattingHelper.FormatTemp(settings.TempWarningC, f)} / {(vi ? "nguy hiểm" : "crit")} {FormattingHelper.FormatTemp(settings.TempCriticalC, f)})");
        if (snap.PrimaryGpu != null)
            sb.AppendLine($"• GPU ({snap.PrimaryGpu.Name}): {FormattingHelper.FormatTemp(snap.PrimaryGpu.CoreTempC, f)}");
        foreach (var d in snap.Drives.Take(3))
            sb.AppendLine($"• {d.MediaType} ({d.Name}): {FormattingHelper.FormatTemp(d.TempC, f)}");
        if (snap.PrimaryFanRpm.HasValue)
            sb.AppendLine($"• {(vi ? "Quạt tản nhiệt" : "Fan Speed")}: {snap.PrimaryFanRpm:0} RPM");
        else
            sb.AppendLine(vi ? "• Quạt: chưa đọc được RPM" : "• Fan: RPM unavailable");
        if (!snap.Cpu.PackageTempC.HasValue && snap.Cpu.AcpiThermalZoneTempC.HasValue)
            sb.AppendLine(vi ? $"• Vùng ACPI (không phải CPU): {FormattingHelper.FormatTemp(snap.Cpu.AcpiThermalZoneTempC, f)}" :
                $"• ACPI zone (not CPU): {FormattingHelper.FormatTemp(snap.Cpu.AcpiThermalZoneTempC, f)}");
        bool incomplete = !snap.Cpu.PackageTempC.HasValue || snap.PrimaryGpu?.CoreTempC == null
            || snap.Drives.Count == 0 || snap.Drives.Any(d => !d.TempC.HasValue) || !snap.PrimaryFanRpm.HasValue;
        bool hasThermal = snap.Cpu.PackageTempC.HasValue || snap.PrimaryGpu?.CoreTempC != null || snap.Drives.Any(d => d.TempC.HasValue);

        var topCpu = snap.TopProcesses.OrderByDescending(p => p.CpuPercent).FirstOrDefault();
        if (topCpu is { CpuPercent: >= 5f })
            sb.AppendLine(vi ? $"• Tác vụ tải CPU cao nhất: {topCpu.Name} ({topCpu.CpuPercent:0.#}%)" : $"• Top CPU Process: {topCpu.Name} ({topCpu.CpuPercent:0.#}%)");

        if (sev >= JarvisSeverity.Warning)
        {
            sb.AppendLine(vi
                ? "\n🛠 Khuyến nghị hạ nhiệt từ Pulse:\n1. Đóng ứng dụng chạy nền đang ngốn CPU cao.\n2. Đặt laptop trên mặt phẳng thoáng / dùng đế tản nhiệt, không che khe gió.\n3. Vệ sinh bụi quạt và thay keo tản nhiệt nếu máy đã dùng trên 12–18 tháng."
                : "\n🛠 Pulse Cooling Guidance:\n1. Close background processes driving sustained CPU load.\n2. Ensure unobstructed intake vents or use a cooling pad.\n3. Clean fan dust and refresh thermal paste if older than 12–18 months.");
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
            ? $"Nhiệt độ CPU hiện là {Math.Round(snap.Cpu.PackageTempC.Value)} độ C" +
              (snap.PrimaryGpu?.CoreTempC is float g ? $", GPU {Math.Round(g)} độ C." : ".") +
              (sev >= JarvisSeverity.Warning ? " Nhiệt độ đang hơi cao, bạn nên kiểm tra tản nhiệt."  : incomplete ? " Chưa đủ dữ liệu đánh giá toàn bộ máy." : " Các nhiệt độ đo được trong ngưỡng.")
            : "Hiện chưa đọc được cảm biến nhiệt độ CPU. Hãy kiểm tra quyền Admin, driver và khả năng phần cứng.";

        string spokenEn = snap.Cpu.PackageTempC.HasValue
            ? $"CPU temperature is {Math.Round(FormattingHelper.ToDisplayTemp(snap.Cpu.PackageTempC.Value, f))} degrees" +
              (snap.PrimaryGpu?.CoreTempC is float gEn ? $", GPU at {Math.Round(FormattingHelper.ToDisplayTemp(gEn, f))} degrees." : ".") +
              (sev >= JarvisSeverity.Warning ? " Thermal levels are elevated, sir."  : incomplete ? " Other readings are incomplete." : " Reported temperatures are within thresholds.")
            : "CPU thermal sensor is unavailable. Check Administrator access, driver and hardware support.";

        var actions = new List<JarvisQuickAction>
        {
            new(vi ? "🌡 Mở Tất cả cảm biến" : "🌡 All Sensors", JarvisActionType.OpenTab, 5),
            new(vi ? "🔥 Stress Test tản nhiệt" : "🔥 Thermal Stress Test", JarvisActionType.OpenTab, 6)
        };
        if (!snap.SensorAccessElevated)
            actions.Add(new(vi ? "🛡 Chạy quyền Admin" : "🛡 Run as Admin", JarvisActionType.ElevateAdmin));

        return new JarvisResponse(sb.ToString().TrimEnd(), spokenVi, spokenEn, sev, actions);
    }

    private JarvisResponse BuildBatteryResponse(HardwareSnapshot snap, AppSettings settings)
    {
        bool vi = settings.UseJarvisVietnamese;
        var b = snap.Battery;
        if (!b.Present)
        {
            return new JarvisResponse(
                vi ? "🔌 Hệ thống này không có pin (máy tính để bàn / nguồn AC trực tiếp)."
                   : "🔌 No battery detected (Desktop PC / Direct AC power).",
                "Máy tính này không có pin, đang dùng nguồn điện trực tiếp.",
                "No battery detected, sir. Running on direct AC power.",
                JarvisSeverity.Nominal,
                new List<JarvisQuickAction> { new(vi ? "🔋 Mở Tab Pin" : "🔋 Open Battery", JarvisActionType.OpenTab, 4) });
        }

        double wear = b.WearLevelPercent ?? 0;
        var sev = wear >= 40 || (!b.IsPluggedIn && b.ChargePercent is <= 20f) ? JarvisSeverity.Warning : JarvisSeverity.Nominal;

        var sb = new StringBuilder();
        sb.AppendLine(vi ? "🔋 CHẨN ĐOÁN PIN & ĐỘ CHAI PIN" : "🔋 BATTERY HEALTH & WEAR DIAGNOSTICS");
        sb.AppendLine($"• {(vi ? "Mức pin" : "Charge")}: {FormattingHelper.FormatPercent(b.ChargePercent)} ({(b.IsCharging ? (vi ? "Đang sạc" : "Charging") : b.IsPluggedIn ? (vi ? "Cắm nguồn AC" : "Plugged in") : (vi ? "Đang dùng pin" : "Discharging"))})");
        sb.AppendLine($"• {(vi ? "Độ chai pin" : "Wear Level")}: {FormattingHelper.FormatPercent(b.WearLevelPercent)} | {(vi ? "Sức khỏe" : "Health")}: {FormattingHelper.FormatPercent(b.HealthPercent)}");
        sb.AppendLine($"• {(vi ? "Đánh giá" : "Assessment")}: {FormattingHelper.GetWearAssessment(b.WearLevelPercent, vi)}");
        if (b.DesignCapacityMwh.HasValue && b.FullChargeCapacityMwh.HasValue)
            sb.AppendLine($"• {(vi ? "Dung lượng" : "Capacity")}: {b.FullChargeCapacityMwh:N0} / {b.DesignCapacityMwh:N0} mWh" + (b.CycleCount.HasValue ? $" • {b.CycleCount} {(vi ? "chu kỳ" : "cycles")}" : ""));
        if (b.ChargeDischargeRateW.HasValue)
            sb.AppendLine($"• {(vi ? "Công suất" : "Rate")}: {b.ChargeDischargeRateW:+0.00;-0.00} W");

        sb.AppendLine(vi
            ? $"\n💡 Mẹo bảo vệ pin: Duy trì mức pin từ 20% đến {settings.BatteryChargeLimitPercent}% và tránh để máy quá nóng khi vừa sạc vừa chạy tác vụ nặng."
            : $"\n💡 Care Tip: Keep battery between 20% and {settings.BatteryChargeLimitPercent}% and avoid heavy heat while charging.");

        string spokenVi = $"Pin hiện còn {Math.Round(b.ChargePercent ?? 0)} phần trăm. Độ chai pin là {Math.Round(wear)} phần trăm, đánh giá {FormattingHelper.GetWearAssessment(b.WearLevelPercent, true)}.";
        string spokenEn = $"Battery is at {Math.Round(b.ChargePercent ?? 0)} percent. Wear level is {Math.Round(wear)} percent, rated {FormattingHelper.GetWearAssessment(b.WearLevelPercent, false)}.";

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
        sb.AppendLine($"• RAM: {snap.Memory.UsedGb:0.2} / {snap.Memory.TotalGb:0.2} GB ({snap.Memory.LoadPercent:0.#}%) — {(vi ? "Còn trống" : "Free")}: {snap.Memory.AvailableGb:0.2} GB");

        if (snap.TopProcesses.Count > 0)
        {
            sb.AppendLine(vi ? "\n📋 Top tiến trình tiêu tốn tài nguyên nhất:" : "\n📋 Top Resource-Intensive Processes:");
            foreach (var p in snap.TopProcesses.Take(5))
            {
                string mem = p.MemoryMb >= 1024 ? $"{p.MemoryMb / 1024.0:0.00} GB" : $"{p.MemoryMb:0} MB";
                sb.AppendLine($"  • {p.Name} — CPU {p.CpuPercent:0.0}% | RAM {mem}");
            }
        }

        if (sev >= JarvisSeverity.Warning)
            sb.AppendLine(vi ? "\n🛠 Khuyến nghị: Đóng các ứng dụng/tab trình duyệt chiếm RAM/CPU cao ở danh sách trên, hoặc kiểm tra RAM tại mục Kiểm tra máy." : "\n🛠 Guidance: Close top memory/CPU consumers above or run a RAM integrity check in PC Diagnostics.");

        var top = snap.TopProcesses.FirstOrDefault();
        string spokenVi = $"RAM đang sử dụng {Math.Round(snap.Memory.LoadPercent)} phần trăm, CPU tải {Math.Round(snap.Cpu.TotalLoadPercent ?? 0)} phần trăm." +
                          (top != null ? $" Ứng dụng nặng nhất hiện tại là {top.Name}." : "");
        string spokenEn = $"RAM utilization is {Math.Round(snap.Memory.LoadPercent)} percent and CPU load is {Math.Round(snap.Cpu.TotalLoadPercent ?? 0)} percent." +
                          (top != null ? $" Top active process is {top.Name}." : "");

        return new JarvisResponse(
            sb.ToString().TrimEnd(),
            spokenVi,
            spokenEn,
            sev,
            new List<JarvisQuickAction>
            {
                new(vi ? "📊 Tab Tổng quan" : "📊 Overview", JarvisActionType.OpenTab, 0),
                new(vi ? "🧪 Test RAM" : "🧪 RAM Test", JarvisActionType.OpenTab, 6)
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
                          (snap.HottestDriveTempC.HasValue ? $"Nhiệt độ ổ nóng nhất là {Math.Round(snap.HottestDriveTempC.Value)} độ C." : "Không ghi nhận cảnh báo nhiệt độ ổ cứng.");
        string spokenEn = $"Detected {snap.Drives.Count} storage drives. " +
                          (snap.HottestDriveTempC.HasValue ? $"Hottest drive is at {Math.Round(FormattingHelper.ToDisplayTemp(snap.HottestDriveTempC.Value, f))} degrees." : "No thermal warnings reported.");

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
        sb.AppendLine($"• CPU: {snap.Cpu.Name} ({snap.Cpu.PhysicalCores}C / {snap.Cpu.LogicalProcessors}T)");
        sb.AppendLine($"• RAM: {snap.Memory.TotalGb:0.#} GB" + (snap.Memory.Modules.Count > 0 ? $" ({snap.Memory.Modules.Count}× {snap.Memory.Modules[0].MemoryType} @ {snap.Memory.Modules[0].SpeedMhz} MHz)" : ""));
        foreach (var g in snap.Gpus)
            sb.AppendLine($"• GPU: {g.Name}" + (g.VramTotalMb.HasValue ? $" ({g.VramTotalMb / 1024f:0.#} GB VRAM)" : ""));
        sb.AppendLine($"• Mainboard: {snap.Motherboard.Manufacturer} {snap.Motherboard.Product} (BIOS {snap.Motherboard.BiosVersion})");
        sb.AppendLine($"• OS: {snap.Motherboard.OsName}");

        string spokenVi = $"Cấu hình máy gồm vi xử lý {snap.Cpu.Name}, bộ nhớ RAM {Math.Round(snap.Memory.TotalGb)} gigabyte" +
                          (snap.PrimaryGpu != null ? $" và đồ họa {snap.PrimaryGpu.Name}." : ".");
        string spokenEn = $"System runs on {snap.Cpu.Name} with {Math.Round(snap.Memory.TotalGb)} gigabytes of memory" +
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
                new(vi ? "📄 Xuất báo cáo" : "📄 Export Report", JarvisActionType.ExportReport)
            });
    }

    private JarvisResponse BuildNetworkResponse(HardwareSnapshot snap, AppSettings settings)
    {
        bool vi = settings.UseJarvisVietnamese;
        var text = vi
            ? $"🌐 MẠNG & THỜI GIAN HOẠT ĐỘNG\n" +
              $"• Card mạng: {(string.IsNullOrWhiteSpace(snap.Network.ActiveAdapter) ? "--" : snap.Network.ActiveAdapter)}\n" +
              $"• Tốc độ hiện tại: ↓ {FormattingHelper.FormatNetSpeed(snap.Network.DownloadBytesPerSec)}  |  ↑ {FormattingHelper.FormatNetSpeed(snap.Network.UploadBytesPerSec)}\n" +
              $"• Thời gian bật máy (Uptime): {snap.Motherboard.Uptime:d\\d\\ hh\\h\\ mm\\m\\ ss\\s}"
            : $"🌐 NETWORK & SYSTEM UPTIME\n" +
              $"• Active Adapter: {(string.IsNullOrWhiteSpace(snap.Network.ActiveAdapter) ? "--" : snap.Network.ActiveAdapter)}\n" +
              $"• Live Throughput: ↓ {FormattingHelper.FormatNetSpeed(snap.Network.DownloadBytesPerSec)}  |  ↑ {FormattingHelper.FormatNetSpeed(snap.Network.UploadBytesPerSec)}\n" +
              $"• System Uptime: {snap.Motherboard.Uptime:d\\d\\ hh\\h\\ mm\\m\\ ss\\s}";

        return new JarvisResponse(
            text,
            $"Tốc độ tải xuống hiện tại là {FormattingHelper.FormatNetSpeed(snap.Network.DownloadBytesPerSec)}.",
            $"Current download speed is {FormattingHelper.FormatNetSpeed(snap.Network.DownloadBytesPerSec)}, sir.",
            JarvisSeverity.Nominal,
            new List<JarvisQuickAction>
            {
                new(vi ? "🌐 Test Ping & Jitter" : "🌐 Ping & Jitter Test", JarvisActionType.OpenTab, 6)
            });
    }

    private JarvisResponse BuildHelpResponse(AppSettings settings)
    {
        bool vi = settings.UseJarvisVietnamese;
        string text = vi
            ? "🤖 HƯỚNG DẪN TƯƠNG TÁC VỚI Pulse\n" +
              "• Hỏi thông số: \"Tình trạng máy\", \"Nhiệt độ\", \"Độ chai pin\", \"Sao máy lag?\", \"Ổ cứng\", \"Cấu hình\", \"Âm lịch hôm nay\".\n" +
              "• Điều khiển trực tiếp: \"Kiểm tra máy\", \"Cài phần mềm\", \"Test màn hình\", \"Test phím\", \"Test chuột\", \"Bật/tắt cửa sổ nổi\", \"Bật/tắt Taskbar\", \"Đổi giao diện\", \"Ghi CSV\", \"Tắt tiếng\".\n" +
              "• Nhập giọng nói: Bấm nút 🎙 Micro (lệnh nhanh offline) hoặc nhấn Win + H trong ô nhập để nói tiếng Việt tự nhiên!\n" +
              "• Phím tắt toàn cục: Ctrl+Alt+J (Mở Pulse), Ctrl+Alt+F (Nổi), Ctrl+Alt+X (Xuyên chuột), Ctrl+Alt+T (Taskbar)."
            : "🤖 Pulse INTERACTION GUIDE\n" +
              "• Ask Telemetry: \"System status\", \"Temperatures\", \"Battery wear\", \"Why is PC slow?\", \"Storage\", \"Hardware specs\", \"Lunar calendar\".\n" +
              "• Direct Commands: \"PC Diagnostics\", \"Install apps\", \"Dead pixel test\", \"Keyboard test\", \"Mouse test\", \"Toggle floating\", \"Toggle taskbar\", \"Dark mode\", \"Log CSV\", \"Mute\".\n" +
              "• Voice Input: Click 🎙 Mic for offline voice commands, or press Win + H inside the input box for Windows Voice Typing.\n" +
              "• Global Hotkeys: Ctrl+Alt+J (Summon Pulse), Ctrl+Alt+F (Floating), Ctrl+Alt+X (Click-through), Ctrl+Alt+T (Taskbar).";

        return new JarvisResponse(
            text,
            "Bạn có thể hỏi nhiệt độ, pin, ứng dụng nặng, lịch âm, hoặc ra lệnh mở kiểm tra máy và cài phần mềm.",
            "You can ask about thermals, battery wear, lag, lunar calendar, or issue direct system commands, sir.",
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
        string normalized = query.Trim().TrimEnd('.', '!', '?').Trim();
        return commands.Any(command => string.Equals(normalized, command, StringComparison.OrdinalIgnoreCase));
    }

    private static bool ContainsAny(string haystack, params string[] needles)
    {
        foreach (var n in needles)
            if (haystack.Contains(n, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
}
