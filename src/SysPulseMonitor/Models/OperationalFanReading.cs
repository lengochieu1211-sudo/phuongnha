namespace SysPulseMonitor.Models;

// HP CMI numeric sensor MOF units: 18 = RPM, type 5 = Tachometer.
// Some platforms use Other/Air Flow for a named fan; never reinterpret a percent or command as RPM.
// Only actual measured current readings from a working/explicitly stopped sensor are accepted.
public static class OperationalFanReading
{
    public static bool IsHp(string manufacturer) =>
        manufacturer.Equals("HP", StringComparison.OrdinalIgnoreCase) ||
        manufacturer.StartsWith("Hewlett-Packard", StringComparison.OrdinalIgnoreCase);

    public static string Vendor(string system, string board, string model)
    {
        foreach(string value in new[]{system,board})
        {
            string s=value.Trim();
            if(IsHp(s)||s.Equals("HP Inc.",StringComparison.OrdinalIgnoreCase)) return "HP";
            if(s.StartsWith("Dell",StringComparison.OrdinalIgnoreCase)) return "Dell";
            if(s.StartsWith("Lenovo",StringComparison.OrdinalIgnoreCase)||s.Equals("IBM",StringComparison.OrdinalIgnoreCase))
                return model.Contains("ThinkPad",StringComparison.OrdinalIgnoreCase)?"ThinkPad":"Lenovo";
            if(s.StartsWith("ASUS",StringComparison.OrdinalIgnoreCase)) return "ASUS";
            if(s.StartsWith("Acer",StringComparison.OrdinalIgnoreCase)) return "Acer";
            if(s.StartsWith("MSI",StringComparison.OrdinalIgnoreCase)||s.StartsWith("Micro-Star",StringComparison.OrdinalIgnoreCase)) return "MSI";
            if(s.StartsWith("Gigabyte",StringComparison.OrdinalIgnoreCase)) return "Gigabyte";
            if(s.StartsWith("ASRock",StringComparison.OrdinalIgnoreCase)) return "ASRock";
            if(s.StartsWith("Samsung",StringComparison.OrdinalIgnoreCase)) return "Samsung";
            if(s.StartsWith("Huawei",StringComparison.OrdinalIgnoreCase)) return "Huawei";
            if(s.StartsWith("Fujitsu",StringComparison.OrdinalIgnoreCase)) return "Fujitsu";
            if(s.StartsWith("Toshiba",StringComparison.OrdinalIgnoreCase)||s.StartsWith("Dynabook",StringComparison.OrdinalIgnoreCase)) return "Dynabook";
            if(s.StartsWith("Microsoft",StringComparison.OrdinalIgnoreCase)&&model.Contains("Surface",StringComparison.OrdinalIgnoreCase)) return "Surface";
        }
        return "";
    }

    public static float? DecodeDell(string name,int? type,int? baseUnits,int? rateUnits,int? formulation,int? modifier,
        double? raw,int? status,int? health,string? state)
    {
        // Dell DCIM enum is distinct from HP: RPM=19, no additional rate, directly measured.
        if (baseUnits!=19 || rateUnits!=0 || formulation!=2 || health!=5) return null;
        return Decode(name,type,18,modifier,raw,status,state);
    }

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
            state.Contains("Failure", StringComparison.OrdinalIgnoreCase) ||
            state.Contains("No Contact", StringComparison.OrdinalIgnoreCase) || state.Contains("Lost Communication",StringComparison.OrdinalIgnoreCase) ||
            state.Contains("Unavailable",StringComparison.OrdinalIgnoreCase) || state.Contains("Invalid",StringComparison.OrdinalIgnoreCase)) return null;
        double rpm = currentReading.Value * Math.Pow(10, unitModifier.Value);
        if (operationalStatus == 10 && rpm != 0) return null;
        return double.IsFinite(rpm) && rpm >= 0 && rpm <= 100000 ? (float)rpm : null;
    }
}
