namespace SysPulseMonitor.Services;

// Lightweight cross-platform shim for settings storage. FormattingHelper is now the real application source.
public static class SettingsService
{
    public static string SettingsDirectory => Path.Combine(Path.GetTempPath(), "SysPulseMonitorTests");
}
