namespace SysPulseMonitor.Models;

// HP CMI numeric sensor MOF units: 18 = RPM, type 5 = Tachometer.
// Some platforms use Other/Air Flow for a named fan; never reinterpret a percent or command as RPM.
// Only actual measured current readings from a working/explicitly stopped sensor are accepted.
public static class OperationalFanReading
{
    public static bool IsHp(string manufacturer) =>
        manufacturer.Equals("HP", StringComparison.OrdinalIgnoreCase) ||
        manufacturer.StartsWith("Hewlett-Packard", StringComparison.OrdinalIgnoreCase);

    public static bool IsFan(string name, int? sensorType, int? baseUnits) =>
        baseUnits == 18 && !string.IsNullOrWhiteSpace(name) &&
        (sensorType == 5 || ((sensorType == 1 || sensorType == 12) && name.Contains("fan", StringComparison.OrdinalIgnoreCase)));

    public static float? Decode(string name, int? sensorType, int? baseUnits, int? unitModifier,
        double? currentReading, int? operationalStatus, string? currentState)
    {
        if (!IsFan(name, sensorType, baseUnits) || unitModifier is null or < -6 or > 6 ||
            currentReading is null || !double.IsFinite(currentReading.Value) || currentReading.Value < 0 ||
            operationalStatus is not (2 or 10)) return null;
        string state = currentState?.Trim() ?? "";
        if (state.Contains("Not Present", StringComparison.OrdinalIgnoreCase) ||
            state.Contains("Unknown", StringComparison.OrdinalIgnoreCase) ||
            state.Contains("Error", StringComparison.OrdinalIgnoreCase) ||
            state.Contains("Failure", StringComparison.OrdinalIgnoreCase)) return null;
        double rpm = currentReading.Value * Math.Pow(10, unitModifier.Value);
        if (operationalStatus == 10 && rpm != 0) return null;
        return double.IsFinite(rpm) && rpm >= 0 && rpm <= 100000 ? (float)rpm : null;
    }
}
