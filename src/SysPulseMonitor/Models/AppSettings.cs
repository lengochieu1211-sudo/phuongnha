using System.Text.Json.Serialization;

namespace SysPulseMonitor.Models;

public enum TaskbarAnchorMode
{
    NearTrayRight = 0,
    LeftSide = 1,
    CustomOffset = 2
}

public enum OverlayLayoutMode
{
    HorizontalBar = 0,
    VerticalCard = 1
}

public enum AppThemeMode
{
    Dark = 0,
    Light = 1,
    SystemAuto = 2,
    LiquidGlass = 3,
    LiquidGlassDark = 4
}

public class MetricSelection
{
    public bool CpuTemp { get; set; } = true;
    public bool CpuLoad { get; set; } = true;
    public bool CpuClock { get; set; } = false;
    public bool CpuPower { get; set; } = false;
    public bool GpuTemp { get; set; } = true;
    public bool GpuLoad { get; set; } = false;
    public bool RamUsage { get; set; } = true;
    public bool DiskTemp { get; set; } = true;
    public bool DiskAllDrives { get; set; } = false;
    public bool BatteryPercent { get; set; } = true;
    public bool BatteryWear { get; set; } = true;
    public bool NetSpeed { get; set; } = false;
    public bool FanRpm { get; set; } = false;
    public bool LunarDate { get; set; } = true;
    public bool ClockTime { get; set; } = false;
}

public class AppSettings
{
    // General
    public string Language { get; set; } = "vi"; // "vi" or "en"
    public AppThemeMode ThemeMode { get; set; } = AppThemeMode.Dark;
    public bool UseFahrenheit { get; set; } = false;
    public int RefreshIntervalMs { get; set; } = 1000;
    public bool EnableEcoBackground { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;
    public bool RememberSensorAccess { get; set; } = false;
    public bool LegacyStartupMigrationHandled { get; set; } = false;
    public bool StartMinimized { get; set; } = false;
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool EnableGlobalHotkeys { get; set; } = true;

    // Temperature & Storage alert thresholds (°C)
    public float TempWarningC { get; set; } = 75f;
    public float TempCriticalC { get; set; } = 88f;
    public float DiskTempAlertC { get; set; } = 60f;

    // Battery Charge Limit (anti-wear reminder)
    public bool EnableBatteryChargeLimitAlert { get; set; } = true;
    public int BatteryChargeLimitPercent { get; set; } = 80;

    // Reminders & Alerts
    public bool EnableReminderToasts { get; set; } = true;
    public bool EnableReminderSound { get; set; } = true;
    public bool EnableMung1RamAutoRemind { get; set; } = true;
    public bool EnableTempAlertNotification { get; set; } = true;
    public bool EnableDiskTempAlertNotification { get; set; } = true;
    public bool EnableLowBatteryAlert { get; set; } = true;

    // Multi-Monitor (0 = Primary, 1..N = Monitor #1..N)
    public int TaskbarMonitorIndex { get; set; } = 0;

    // Floating Always-on-Top Overlay
    public bool ShowFloatingOverlay { get; set; } = true;
    public OverlayLayoutMode FloatingLayout { get; set; } = OverlayLayoutMode.HorizontalBar;
    public double FloatingOpacity { get; set; } = 0.92;
    public float FloatingFontSize { get; set; } = 9.5f;
    public bool FloatingClickThrough { get; set; } = false;
    public bool FloatingLockPosition { get; set; } = false;
    public bool FloatingHideInFullscreen { get; set; } = false;
    public int FloatingX { get; set; } = 24;
    public int FloatingY { get; set; } = 24;
    public string FloatingBgHex { get; set; } = "#0D1526";
    public string FloatingTextHex { get; set; } = "#F8FAFC";
    public MetricSelection FloatingMetrics { get; set; } = new();

    // Taskbar Docked Overlay (Win 10 & Win 11)
    public bool ShowTaskbarOverlay { get; set; } = true;
    public TaskbarAnchorMode TaskbarAnchor { get; set; } = TaskbarAnchorMode.NearTrayRight;
    public int TaskbarOffsetX { get; set; } = 8;
    public bool TaskbarTwoRows { get; set; } = true;
    public bool TaskbarAutoTheme { get; set; } = true;
    public bool TaskbarHideInFullscreen { get; set; } = true;
    public float TaskbarFontSize { get; set; } = 8.5f;
    public MetricSelection TaskbarMetrics { get; set; } = new()
    {
        CpuTemp = true,
        CpuLoad = true,
        GpuTemp = true,
        RamUsage = true,
        DiskTemp = true,
        BatteryPercent = true,
        BatteryWear = true,
        LunarDate = true,
        NetSpeed = false
    };

    // System Tray Dynamic Icons
    public bool ShowTrayCpuTemp { get; set; } = true;
    public bool ShowTrayGpuTemp { get; set; } = false;
    public bool ShowTrayDiskTemp { get; set; } = false;
    public bool ShowTrayBatteryWear { get; set; } = false;

    // Pulse Floating Virtual Assistant (HUD Orb + Voice + Proactive Sentinel)
    public bool ShowJarvisOrb { get; set; } = true;
    public bool JarvisVoiceEnabled { get; set; } = true;
    public bool JarvisProactiveAlerts { get; set; } = true;
    public bool EnableUsageHabits { get; set; } = false;
    public bool EnableUsageBreakReminder { get; set; } = true;
    public int UsageBreakMinutes { get; set; } = 60;
    public bool JarvisStartupGreeting { get; set; } = true;
    public string JarvisVietnameseVoiceMode { get; set; } = "bundled"; // windows, local (legacy R1), bundled (R2)
    public string JarvisVoiceLanguage { get; set; } = "vi"; // "vi", "en", or "auto"
    public int JarvisVoiceRate { get; set; } = 0;       // -4..+4
    public int JarvisVoiceVolume { get; set; } = 85;    // 10..100
    public int JarvisOrbSize { get; set; } = 72;        // 56..96 px
    public int JarvisOrbX { get; set; } = -1;           // -1 = auto anchor bottom-right
    public int JarvisOrbY { get; set; } = -1;
    public bool JarvisLockPosition { get; set; } = false;
    public bool JarvisHideInFullscreen { get; set; } = true;

    [JsonIgnore]
    public bool IsVietnamese => !string.Equals(Language, "en", StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool UseJarvisVietnamese =>
        string.Equals(JarvisVoiceLanguage, "vi", StringComparison.OrdinalIgnoreCase)
        || (string.Equals(JarvisVoiceLanguage, "auto", StringComparison.OrdinalIgnoreCase) && IsVietnamese)
        || (!string.Equals(JarvisVoiceLanguage, "en", StringComparison.OrdinalIgnoreCase) && IsVietnamese);

    public static AppSettings CreateDefault() => new();
}

/// <summary>Process-local one-shot; does not acquire a privilege or persist permission.</summary>
public sealed class SensorAccessLaunchGate
{
    private bool _attempted;
    public void MarkManualAttempt() => _attempted = true;
    public bool TryConsume(bool optIn,bool initialized,bool foreground,bool protectedInstall,bool alreadyElevated,bool workerActive)
    {
        if (_attempted || !optIn || !initialized || !foreground || !protectedInstall || alreadyElevated || workerActive) return false;
        _attempted=true;
        return true;
    }
}
