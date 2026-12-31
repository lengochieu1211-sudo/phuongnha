namespace SysPulseMonitor.Services;

// Lightweight cross-platform shims so the real ReminderService.cs can be compiled and tested on Linux net8.0 without WinForms/Registry.
public static class SettingsService
{
    public static string SettingsDirectory => Path.Combine(Path.GetTempPath(), "SysPulseMonitorTests");
}

public static class FormattingHelper
{
    public static float ToDisplayTemp(float tempC, bool useFahrenheit) =>
        useFahrenheit ? (tempC * 9f / 5f) + 32f : tempC;

    public static string FormatTemp(float? tempC, bool useFahrenheit, string fallback = "--")
    {
        if (!tempC.HasValue || float.IsNaN(tempC.Value) || float.IsInfinity(tempC.Value))
            return fallback;
        float val = ToDisplayTemp(tempC.Value, useFahrenheit);
        string unit = useFahrenheit ? "°F" : "°C";
        return $"{val:0.#}{unit}";
    }

    public static string FormatPercent(float? pct, string fallback = "--")
    {
        if (!pct.HasValue || float.IsNaN(pct.Value)) return fallback;
        return $"{pct.Value:0.#}%";
    }

    public static string FormatPercent(double? pct, string fallback = "--")
    {
        if (!pct.HasValue || double.IsNaN(pct.Value)) return fallback;
        return $"{pct.Value:0.#}%";
    }

    public static string FormatClock(float? mhz)
    {
        if (!mhz.HasValue || mhz.Value <= 0) return "--";
        return mhz.Value >= 1000f ? $"{mhz.Value / 1000f:0.00} GHz" : $"{mhz.Value:0} MHz";
    }

    public static string FormatNetSpeed(float bytesPerSec)
    {
        if (bytesPerSec < 1024f) return $"{bytesPerSec:0} B/s";
        if (bytesPerSec < 1024f * 1024f) return $"{bytesPerSec / 1024f:0.#} KB/s";
        if (bytesPerSec < 1024f * 1024f * 1024f) return $"{bytesPerSec / (1024f * 1024f):0.0} MB/s";
        return $"{bytesPerSec / (1024f * 1024f * 1024f):0.00} GB/s";
    }

    public static string GetWearAssessment(double? wearPercent, bool vi)
    {
        if (!wearPercent.HasValue) return vi ? "Không xác định" : "Unknown";
        if (wearPercent.Value < 10.0) return vi ? "Rất tốt (Gần như mới)" : "Excellent (Like New)";
        if (wearPercent.Value < 20.0) return vi ? "Tốt (Hao mòn nhẹ)" : "Good (Light Wear)";
        if (wearPercent.Value < 35.0) return vi ? "Trung bình (Đã chai vừa)" : "Fair (Moderate Wear)";
        if (wearPercent.Value < 50.0) return vi ? "Chai nhiều (Nên cân nhắc thay pin)" : "Worn (Consider Replacement)";
        return vi ? "Chai nghiêm trọng (Cần thay pin)" : "Critical Wear (Replace Soon)";
    }
}
