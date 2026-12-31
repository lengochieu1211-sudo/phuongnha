using SysPulseMonitor.Models;

namespace SysPulseMonitor.Services;

public static class CpuTemperatureSelector
{
    // Only values from actual CPU hardware are eligible. ACPI system thermal
    // zones, TjMax headroom and board socket sensors are not CPU die readings.
    public static (float? Value, string Source) Select(IEnumerable<SensorEntry> sensors)
    {
        var candidates = sensors
            .Where(s => string.Equals(s.HardwareType, "Cpu", StringComparison.OrdinalIgnoreCase)
                && string.Equals(s.SensorType, "Temperature", StringComparison.OrdinalIgnoreCase)
                && IsValid(s.Value) && Priority(s.Name) > 0)
            .Select(s => (Sensor: s, Rank: Priority(s.Name)))
            .OrderByDescending(s => s.Rank)
            .ThenByDescending(s => s.Sensor.Value)
            .FirstOrDefault();
        return candidates.Sensor is not null
            ? (candidates.Sensor.Value, candidates.Sensor.Name)
            : (null, "");
    }

    public static bool IsValid(float? value) => value is float v && float.IsFinite(v) && v > 0 && v <= 150;

    private static int Priority(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return 0;
        bool Has(string part) => name.Contains(part, StringComparison.OrdinalIgnoreCase);
        if (Has("Distance") || Has("TjMax") || Has("Limit") || Has("Offset")) return 0;
        if (Has("Package")) return 50;
        if (Has("Tctl") || Has("Tdie") || Has("CPU Die")) return 40;
        if (Has("Core Max")) return 35;
        if (Has("Core") && !Has("Average")) return 30;
        if (Has("Core Average")) return 25;
        if (Has("CCD") || Has("CPU Temperature") || name.Trim().Equals("CPU", StringComparison.OrdinalIgnoreCase)) return 20;
        return 0;
    }
}
