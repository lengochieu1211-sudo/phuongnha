using System.Drawing;
using SysPulseMonitor.Models;

namespace SysPulseMonitor.Services;

public static class FormattingHelper
{
    // Localize only application-defined labels; preserve device, sensor and model names verbatim.
    public static string OnOff(bool enabled, bool vi) => vi ? (enabled ? "Bật" : "Tắt") : (enabled ? "On" : "Off");
    public static string YesNo(bool? value, bool vi) => value.HasValue
        ? (vi ? (value.Value ? "Có" : "Không") : (value.Value ? "Yes" : "No"))
        : (vi ? "Chưa xác minh" : "Unverified");
    public static string MonthTitle(DateTime month, bool vi) =>
        vi ? $"Tháng {month.Month} / {month.Year}" : month.ToString("MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-US"));
    public static string SensorTypeLabel(string type, bool vi)
    {
        if (!vi) return type;
        return type.ToUpperInvariant() switch
        {
            "VOLTAGE" => "Điện áp", "CURRENT" => "Dòng điện", "CLOCK" => "Xung nhịp",
            "TEMPERATURE" => "Nhiệt độ", "LOAD" => "Mức tải", "FAN" => "Quạt",
            "FLOW" => "Lưu lượng", "CONTROL" => "Điều khiển", "LEVEL" => "Mức",
            "FACTOR" => "Hệ số", "POWER" => "Công suất", "DATA" => "Dữ liệu",
            "SMALLDATA" => "Dữ liệu", "THROUGHPUT" => "Thông lượng",
            "TIMESPAN" => "Thời gian", "ENERGY" => "Năng lượng", "NOISE" => "Độ ồn",
            "FREQUENCY" => "Tần số", "HUMIDITY" => "Độ ẩm", _ => type
        };
    }
    public static string DriveHealthLabel(string value, bool vi) => value.Trim().ToUpperInvariant() switch
    {
        "" or "UNKNOWN" => vi ? "Chưa xác minh" : "Unverified",
        "HEALTHY" or "OK" => vi ? "Tốt" : "Healthy",
        "WARNING" or "DEGRADED" => vi ? "Cần theo dõi" : "Warning",
        "UNHEALTHY" or "ERROR" or "PRED FAIL" => vi ? "Có dấu hiệu lỗi" : "Unhealthy",
        _ => value // Preserve vendor/Windows status when not recognized.
    };

    public static string OperationErrorLabel(Exception e,bool vi)=>e switch
    {
        UnauthorizedAccessException => vi?"Không có quyền truy cập.":"Access denied.",
        System.IO.FileNotFoundException => vi?"Không tìm thấy tệp.":"File not found.",
        System.IO.DirectoryNotFoundException => vi?"Không tìm thấy thư mục.":"Folder not found.",
        System.IO.InvalidDataException => vi?"Dữ liệu không hợp lệ.":"Invalid data.",
        System.IO.IOException => vi?"Lỗi đọc hoặc ghi tệp.":"File read or write failed.",
        TimeoutException => vi?"Hết thời gian chờ.":"Timed out.",
        OperationCanceledException => vi?"Đã hủy tác vụ.":"Operation cancelled.",
        _ => vi?"Tác vụ không hoàn tất. Hãy thử lại.":"Operation incomplete. Please retry."
    };
    public static string HottestDriveLabel(HardwareSnapshot snap,bool vi)=>
        DriveMetricLabel(snap.Drives.Where(d=>TelemetryValues.Finite(d.TempC).HasValue).OrderByDescending(d=>d.TempC).FirstOrDefault()?.MediaType,vi);
    public static string VoiceStatusLabel(string code,bool vi)=>code switch
    {
        "voice:prepare-error" => vi ? "Không chuẩn bị được giọng Việt R2. Kiểm tra gói cài và dung lượng." : "Unable to prepare Vietnamese R2 voice. Check the installer and free space.",
        "voice:standard-user" => vi ? "Mở SysPulse bằng quyền người dùng thường để dùng giọng tích hợp." : "Open SysPulse as a standard user to use the bundled voice.",
        "voice:permissions" => vi ? "Chưa xác minh được quyền chạy giọng nói." : "Voice process permissions could not be verified.",
        "voice:legacy-missing" => vi ? "Chưa có gói giọng Việt R1. Chọn giọng tích hợp R2." : "Vietnamese R1 voice unavailable. Select bundled R2.",
        "voice:speak-error" => vi ? "Không phát được giọng Việt. Kiểm tra gói giọng và thử lại." : "Unable to play Vietnamese voice. Check the voice pack and retry.",
        "voice:cancel" => vi ? "Đã dừng chuẩn bị giọng AI." : "Voice preparation cancelled.",
        _ => code
    };
    // Translate known generic labels only. Preserve vendor and unknown sensor identifiers.
    public static string SensorNameLabel(string value,bool vi)
    {
        if(!vi||string.IsNullOrWhiteSpace(value))return value;
        string key=value.Trim();
        string localized=key.ToUpperInvariant() switch
        {
            "CPU PACKAGE" or "PACKAGE" => "Toàn bộ CPU",
            "CPU TEMPERATURE" => "Nhiệt độ CPU",
            "CPU TOTAL" => "Tổng CPU",
            "CPU CORE" or "CORE" => "Nhân CPU",
            "CORE MAX" or "CPU CORE MAX" => "Nhân nóng nhất",
            "CORE AVERAGE" or "CPU CORE AVERAGE" => "Trung bình các nhân",
            "GPU CORE" => "Nhân đồ họa",
            "GPU MEMORY" => "Bộ nhớ đồ họa",
            "GPU HOT SPOT" or "GPU HOTSPOT" => "Điểm nóng GPU",
            "GPU TOTAL" => "Tổng GPU",
            "MEMORY USED" or "USED MEMORY" => "RAM đã dùng",
            "MEMORY AVAILABLE" or "AVAILABLE MEMORY" => "RAM khả dụng",
            "MEMORY LOAD" => "Mức sử dụng RAM",
            "TOTAL ACTIVITY" => "Mức hoạt động",
            "READ RATE" => "Tốc độ đọc",
            "WRITE RATE" => "Tốc độ ghi",
            "TOTAL LOAD" => "Tổng mức tải",
            "BUS SPEED" or "BUS CLOCK" => "Xung cơ sở",
            "FAN" => "Quạt",
            "SYSTEM FAN" => "Quạt hệ thống",
            "CPU FAN" => "Quạt CPU",
            "GPU FAN" => "Quạt GPU",
            "ACPI THERMAL ZONE" => "Vùng nhiệt ACPI",
            "CPU DIE" => "Lõi bán dẫn CPU",
            _ => ""
        };
        if(localized.Length>0)return localized;
        var numbered=System.Text.RegularExpressions.Regex.Match(key,@"^(CPU Core|Core|Fan)\s*#?\s*(\d+)$",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if(numbered.Success)return (numbered.Groups[1].Value.Equals("Fan",StringComparison.OrdinalIgnoreCase)?"Quạt ":"Nhân CPU ")+numbered.Groups[2].Value;
        return value;
    }
    public static string HardwareTypeLabel(string value,bool vi) => value.Trim().ToUpperInvariant() switch
    {
        "" or "UNKNOWN" => vi?"Chưa xác minh":"Unverified",
        "DISK" or "STORAGE" => vi?"Ổ lưu trữ":"Storage",
        "MEMORY" => vi?"Bộ nhớ":"Memory",
        "MOTHERBOARD" => vi?"Bo mạch chủ":"Motherboard",
        "NETWORK" => vi?"Mạng":"Network",
        "BATTERY" => vi?"Pin":"Battery",
        "GPUINTEL" => "GPU Intel",
        "GPUNVIDIA" => "GPU NVIDIA",
        "GPUAMD" => "GPU AMD",
        "CPU" => "CPU",
        _ => value
    };
    public static string DriveMetricLabel(string? media,bool vi) =>
        media?.Contains("NVMe",StringComparison.OrdinalIgnoreCase)==true?"NVMe":
        media?.Contains("SSD",StringComparison.OrdinalIgnoreCase)==true?"SSD":
        media?.Contains("HDD",StringComparison.OrdinalIgnoreCase)==true?"HDD":vi?"Ổ đĩa":"Drive";

    public static float ToDisplayTemp(float tempC, bool useFahrenheit) =>
        useFahrenheit ? (tempC * 9f / 5f) + 32f : tempC;

    public static string FormatTemp(float? tempC, bool useFahrenheit, string fallback = "--")
    {
        if (!TelemetryValues.Finite(tempC).HasValue)
            return fallback;
        float val = ToDisplayTemp(tempC.Value, useFahrenheit);
        string unit = useFahrenheit ? "°F" : "°C";
        return $"{val:0.#}{unit}";
    }

    public static string FormatTempShort(float? tempC, bool useFahrenheit)
    {
        if (!TelemetryValues.Finite(tempC).HasValue) return "--";
        float val = ToDisplayTemp(tempC.Value, useFahrenheit);
        return $"{Math.Round(val):0}{(useFahrenheit ? "°F" : "°C")}";
    }

    public static string FormatPercent(float? pct, string fallback = "--")
    {
        if (!TelemetryValues.Finite(pct).HasValue) return fallback;
        return $"{pct.Value:0.#}%";
    }

    public static string FormatPercent(double? pct, string fallback = "--")
    {
        if (!TelemetryValues.Finite(pct).HasValue) return fallback;
        return $"{pct.Value:0.#}%";
    }

    public static string FormatClock(float? mhz)
    {
        if (!TelemetryValues.Finite(mhz).HasValue || mhz.Value <= 0) return "--";
        return mhz.Value >= 1000f ? $"{mhz.Value / 1000f:0.00} GHz" : $"{mhz.Value:0} MHz";
    }

    public static string FormatNetSpeed(float bytesPerSec)
    {
        if (!float.IsFinite(bytesPerSec) || bytesPerSec < 0) return "--";
        if (bytesPerSec < 1024f) return $"{bytesPerSec:0} B/s";
        if (bytesPerSec < 1024f * 1024f) return $"{bytesPerSec / 1024f:0.#} KB/s";
        if (bytesPerSec < 1024f * 1024f * 1024f) return $"{bytesPerSec / (1024f * 1024f):0.0} MB/s";
        return $"{bytesPerSec / (1024f * 1024f * 1024f):0.00} GB/s";
    }

    public static Color GetTemperatureColor(float? tempC, AppSettings settings, Color normalColor, bool lightTheme = false)
    {
        if (!TelemetryValues.Finite(tempC).HasValue) return lightTheme ? Color.FromArgb(100, 116, 139) : Color.FromArgb(148, 163, 184);
        if (tempC.Value >= settings.TempCriticalC) return lightTheme ? Color.FromArgb(220, 38, 38) : Color.FromArgb(248, 113, 113);
        if (tempC.Value >= settings.TempWarningC) return lightTheme ? Color.FromArgb(217, 119, 6) : Color.FromArgb(251, 191, 36);
        return normalColor;
    }

    public static Color GetDiskTemperatureColor(float? tempC, AppSettings settings, Color normalColor, bool lightTheme = false)
    {
        if (!TelemetryValues.Finite(tempC).HasValue) return lightTheme ? Color.FromArgb(100, 116, 139) : Color.FromArgb(148, 163, 184);
        float crit = settings.DiskTempAlertC;
        float warn = Math.Max(42f, crit - 8f);
        if (tempC.Value >= crit) return lightTheme ? Color.FromArgb(220, 38, 38) : Color.FromArgb(248, 113, 113);
        if (tempC.Value >= warn) return lightTheme ? Color.FromArgb(217, 119, 6) : Color.FromArgb(251, 191, 36);
        return normalColor;
    }

    public static Color GetWearLevelColor(double? wearPercent, bool lightTheme = false)
    {
        if (!TelemetryValues.Finite(wearPercent).HasValue) return lightTheme ? Color.FromArgb(100, 116, 139) : Color.FromArgb(148, 163, 184);
        if (wearPercent.Value >= 40.0) return lightTheme ? Color.FromArgb(220, 38, 38) : Color.FromArgb(248, 113, 113);
        if (wearPercent.Value >= 20.0) return lightTheme ? Color.FromArgb(217, 119, 6) : Color.FromArgb(251, 191, 36);
        return lightTheme ? Color.FromArgb(5, 150, 105) : Color.FromArgb(52, 211, 153);
    }

    public static string GetWearAssessment(double? wearPercent, bool vi)
    {
        if (!TelemetryValues.Finite(wearPercent).HasValue) return vi ? "Không xác định" : "Unknown";
        if (wearPercent.Value < 10.0) return vi ? "Rất tốt (Gần như mới)" : "Excellent (Like New)";
        if (wearPercent.Value < 20.0) return vi ? "Tốt (Hao mòn nhẹ)" : "Good (Light Wear)";
        if (wearPercent.Value < 35.0) return vi ? "Trung bình (Đã chai vừa)" : "Fair (Moderate Wear)";
        if (wearPercent.Value < 50.0) return vi ? "Chai nhiều (Nên cân nhắc thay pin)" : "Worn (Consider Replacement)";
        return vi ? "Chai nghiêm trọng (Cần thay pin)" : "Critical Wear (Replace Soon)";
    }

    public static Color ParseHexColor(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        try
        {
            return ColorTranslator.FromHtml(hex);
        }
        catch
        {
            return fallback;
        }
    }

    public static List<(string Label, string Value, Color ValueColor)> BuildMetricTokens(
        HardwareSnapshot snap,
        MetricSelection sel,
        AppSettings settings,
        bool compactLabels,
        bool lightTheme = false)
    {
        var items = new List<(string, string, Color)>();
        Color normalVal = lightTheme ? Color.FromArgb(15, 23, 42) : Color.FromArgb(241, 245, 249);
        Color accentCyan = lightTheme ? Color.FromArgb(2, 132, 199) : Color.FromArgb(56, 189, 248);
        Color accentGreen = lightTheme ? Color.FromArgb(5, 150, 105) : Color.FromArgb(52, 211, 153);
        Color accentPurple = lightTheme ? Color.FromArgb(124, 58, 237) : Color.FromArgb(167, 139, 250);

        if (sel.CpuTemp)
        {
            items.Add((
                "CPU",
                FormatTempShort(snap.Cpu.PackageTempC, settings.UseFahrenheit),
                GetTemperatureColor(snap.Cpu.PackageTempC, settings, accentCyan, lightTheme)));
        }

        if (sel.CpuLoad)
        {
            items.Add((
                sel.CpuTemp ? (compactLabels ? (settings.IsVietnamese ? "Tải" : "Load") : "CPU%") : "CPU",
                FormatPercent(snap.Cpu.TotalLoadPercent),
                normalVal));
        }

        if (sel.CpuClock && snap.Cpu.CurrentClockMhz.HasValue)
        {
            items.Add((settings.IsVietnamese?"Xung":"CLK", FormatClock(snap.Cpu.CurrentClockMhz), accentCyan));
        }

        if (sel.CpuPower && snap.Cpu.PackagePowerW.HasValue)
        {
            items.Add((settings.IsVietnamese?"C.suất":"PWR", $"{snap.Cpu.PackagePowerW.Value:0.#}W", accentPurple));
        }

        var gpu = snap.PrimaryGpu;
        if (sel.GpuTemp && gpu != null)
        {
            items.Add((
                "GPU",
                FormatTempShort(gpu.CoreTempC, settings.UseFahrenheit),
                GetTemperatureColor(gpu.CoreTempC, settings, accentGreen, lightTheme)));
        }

        if (sel.GpuLoad && gpu != null)
        {
            items.Add((
                sel.GpuTemp ? "GPU%" : "GPU",
                FormatPercent(gpu.CoreLoadPercent),
                normalVal));
        }

        if (sel.RamUsage)
        {
            string val = snap.Memory.TotalGb<=0||!double.IsFinite(snap.Memory.TotalGb)||!float.IsFinite(snap.Memory.LoadPercent)?"--":compactLabels
                ? $"{snap.Memory.LoadPercent:0}%"
                : $"{snap.Memory.UsedGb:0.0}/{snap.Memory.TotalGb:0.#}G ({snap.Memory.LoadPercent:0}%)";
            items.Add(("RAM", val, accentPurple));
        }

        if (sel.DiskTemp)
        {
            if (sel.DiskAllDrives && snap.Drives.Any(d => d.TempC.HasValue))
            {
                int idx = 1;
                foreach (var d in snap.Drives.Where(d => d.TempC.HasValue).Take(4))
                {
                    string tag = DriveMetricLabel(d.MediaType,settings.IsVietnamese)+idx;
                    items.Add((
                        tag,
                        FormatTempShort(d.TempC, settings.UseFahrenheit),
                        GetDiskTemperatureColor(d.TempC, settings, accentCyan, lightTheme)));
                    idx++;
                }
            }
            else
            {
                float? hottest = snap.HottestDriveTempC;
                string label=HottestDriveLabel(snap,settings.IsVietnamese);
                items.Add((
                    label,
                    FormatTempShort(hottest, settings.UseFahrenheit),
                    GetDiskTemperatureColor(hottest, settings, accentCyan, lightTheme)));
            }
        }

        if (sel.BatteryPercent && snap.Battery.Present)
        {
            string chg = snap.Battery.ConfirmedCharging ? "⚡" : "";
            items.Add((
                settings.IsVietnamese ? "Pin" : "BAT",
                $"{chg}{FormatPercent(snap.Battery.ChargePercent)}",
                snap.Battery.ChargePercent is < 20f ? (lightTheme ? Color.FromArgb(220, 38, 38) : Color.FromArgb(248, 113, 113)) : accentGreen));
        }

        if (sel.BatteryWear && snap.Battery.Present)
        {
            items.Add((
                settings.IsVietnamese ? "Chai" : "Wear",
                FormatPercent(snap.Battery.WearLevelPercent),
                GetWearLevelColor(snap.Battery.WearLevelPercent, lightTheme)));
        }

        if (sel.NetSpeed)
        {
            items.Add((
                "↓",
                FormatNetSpeed(snap.Network.DownloadBytesPerSec),
                accentCyan));
            items.Add((
                "↑",
                FormatNetSpeed(snap.Network.UploadBytesPerSec),
                accentGreen));
        }

        if (sel.FanRpm && snap.PrimaryFanRpm.HasValue)
        {
            items.Add((settings.IsVietnamese?"Quạt":"Fan", $"{snap.PrimaryFanRpm.Value:0} RPM", normalVal));
        }

        if (sel.LunarDate)
        {
            var lunar = VietnameseLunarCalendar.FromSolar(DateTime.Now);
            Color lunarCol = lunar.IsMung1OrRam
                ? Color.FromArgb(251, 191, 36)
                : (lightTheme ? Color.FromArgb(180, 83, 9) : Color.FromArgb(253, 224, 71));
            string leap = lunar.IsLeapMonth ? (settings.IsVietnamese ? "N" : "L") : "";
            items.Add((
                settings.IsVietnamese ? "ÂL" : "LUN",
                $"{lunar.Day}/{lunar.Month}{leap}",
                lunarCol));
        }

        if (sel.ClockTime)
        {
            items.Add((
                "",
                DateTime.Now.ToString("HH:mm"),
                normalVal));
        }

        if (items.Count == 0)
        {
            items.Add(("CPU", FormatTempShort(snap.Cpu.PackageTempC, settings.UseFahrenheit), accentCyan));
        }

        return items;
    }
}
