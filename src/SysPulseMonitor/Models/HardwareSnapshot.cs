namespace SysPulseMonitor.Models;

public class SensorEntry
{
    public string HardwareName { get; set; } = "";
    public string HardwareType { get; set; } = "";
    public string SensorType { get; set; } = "";
    public string Name { get; set; } = "";
    public string Identifier { get; set; } = "";
    public float? Value { get; set; }
    public float? Min { get; set; }
    public float? Max { get; set; }
    public string Unit { get; set; } = "";
}

public class CpuCoreReading
{
    public int Index { get; set; }
    public string Label { get; set; } = "";
    public float? TempC { get; set; }
    public float? ClockMhz { get; set; }
    public float? LoadPercent { get; set; }
}

public class CpuInfo
{
    public string Name { get; set; } = "Unknown CPU";
    public string Manufacturer { get; set; } = "";
    public string Socket { get; set; } = "";
    public string Architecture { get; set; } = "";
    public string Description { get; set; } = "";
    public int PhysicalCores { get; set; }
    public int LogicalProcessors { get; set; }
    public int BaseClockMhz { get; set; }
    public int MaxClockMhz { get; set; }
    public string L2Cache { get; set; } = "";
    public string L3Cache { get; set; } = "";
    public bool VirtualizationEnabled { get; set; }

    // Live readings
    public float? PackageTempC { get; set; }
    public string TemperatureSource { get; set; } = "";
    public bool? PawnIoInstalled { get; set; }
    public float? AcpiThermalZoneTempC { get; set; }
    public float? TotalLoadPercent { get; set; }
    public float? CurrentClockMhz { get; set; }
    public float? BusClockMhz { get; set; }
    public float? PackagePowerW { get; set; }
    public float? CoreVoltageV { get; set; }
    public List<CpuCoreReading> Cores { get; set; } = new();
}

public class MotherboardInfo
{
    public string SystemManufacturer { get; set; } = "";
    public string SystemModel { get; set; } = "";
    public string Manufacturer { get; set; } = "";
    public string Product { get; set; } = "";
    public string Version { get; set; } = "";
    public string SerialNumber { get; set; } = "";
    public string BiosVendor { get; set; } = "";
    public string BiosVersion { get; set; } = "";
    public string BiosDate { get; set; } = "";
    public string OsName { get; set; } = "";
    public string OsVersion { get; set; } = "";
    public string ComputerName { get; set; } = Environment.MachineName;
    public TimeSpan Uptime { get; set; }
    public List<SensorEntry> BoardSensors { get; set; } = new();
}

public class RamModuleInfo
{
    public string Slot { get; set; } = "";
    public string Manufacturer { get; set; } = "";
    public string PartNumber { get; set; } = "";
    public string MemoryType { get; set; } = "";
    public string FormFactor { get; set; } = "";
    public double CapacityGb { get; set; }
    public int SpeedMhz { get; set; }
    public int? ReportedSpeedMhz { get; set; }
    public int? ConfiguredSpeedMhz { get; set; }
    public string Voltage { get; set; } = "";
}

public class MemoryInfo
{
    public double TotalGb { get; set; }
    public double UsedGb { get; set; }
    public double AvailableGb { get; set; }
    public float LoadPercent { get; set; }
    public double VirtualUsedGb { get; set; }
    public double VirtualTotalGb { get; set; }
    public List<RamModuleInfo> Modules { get; set; } = new();
    public int? FirmwareMemoryDeviceCount { get; set; }
    public double? FirmwareMaxCapacityGb { get; set; }
    public bool ModuleInventoryComplete { get; set; }
}

public class GpuInfo
{
    public string Name { get; set; } = "";
    public string Vendor { get; set; } = "";
    public string DriverVersion { get; set; } = "";
    public string Resolution { get; set; } = "";
    public float? CoreTempC { get; set; }
    public float? HotSpotTempC { get; set; }
    public float? CoreLoadPercent { get; set; }
    public float? MemoryLoadPercent { get; set; }
    public float? CoreClockMhz { get; set; }
    public float? MemoryClockMhz { get; set; }
    public float? VramUsedMb { get; set; }
    public float? VramTotalMb { get; set; }
    public float? PowerW { get; set; }
    public float? FanRpm { get; set; }
    public float? FanPercent { get; set; }
}

public class DiskPartitionInfo
{
    public string DriveLetter { get; set; } = "";
    public string Label { get; set; } = "";
    public string FileSystem { get; set; } = "";
    public double TotalGb { get; set; }
    public double FreeGb { get; set; }
    public double UsedPercent => TotalGb > 0 ? ((TotalGb - FreeGb) / TotalGb) * 100.0 : 0;
}

public class StorageDriveInfo
{
    public string Name { get; set; } = "";
    public string MediaType { get; set; } = "Disk"; // NVMe SSD / SATA SSD / HDD
    public string InterfaceType { get; set; } = "";
    public string VerifiedBusType { get; set; } = "";
    public string Firmware { get; set; } = "";
    public string SerialNumber { get; set; } = "";
    public double SizeGb { get; set; }
    public string HealthStatus { get; set; } = "Unknown";
    public string HealthStatusSource { get; set; } = "";
    public DateTime? HealthStatusObservedUtc { get; set; }
    public float? TempC { get; set; }
    public float? RemainingLifePercent { get; set; }
    public float? UsedSpacePercent { get; set; }
    public float? ActivityPercent { get; set; }
    public float? ReadRateMbPerSec { get; set; }
    public float? WriteRateMbPerSec { get; set; }
    public float? DataWrittenGb { get; set; }
    public float? PowerOnHours { get; set; }
}

public class BatteryInfo
{
    public bool Present { get; set; }
    public string Name { get; set; } = "";
    public string Manufacturer { get; set; } = "";
    public string Chemistry { get; set; } = "";
    public string Status { get; set; } = "";
    public bool IsPluggedIn { get; set; }
    public bool IsCharging { get; set; }
    public bool AcStateKnown { get; set; }
    public bool ChargeStateKnown { get; set; }
    public bool ConfirmedOnAc => AcStateKnown && IsPluggedIn;
    public bool ConfirmedOnBattery => AcStateKnown && !IsPluggedIn;
    public bool ConfirmedCharging => ConfirmedOnAc && ChargeStateKnown && IsCharging;
    public void ApplyWindowsPowerFlags(byte acLineStatus, byte batteryFlag)
    {
        if (acLineStatus is 0 or 1) { AcStateKnown=true; IsPluggedIn=acLineStatus==1; }
        if (batteryFlag!=255 && (batteryFlag & 128)==0)
        {
            ChargeStateKnown=true;
            IsCharging=(batteryFlag & 8)!=0;
        }
    }
    public string DescribePowerState(bool vi)
    {
        if (!AcStateKnown) return vi ? "Chưa rõ nguồn AC" : "AC status unavailable";
        if (!IsPluggedIn) return vi ? "Đang dùng pin" : "On battery";
        if (!ChargeStateKnown) return vi ? "Nguồn AC — chưa rõ trạng thái sạc" : "AC — charge status unavailable";
        return IsCharging ? (vi ? "Nguồn AC — đang sạc" : "AC — charging")
            : (vi ? "Nguồn AC — không sạc" : "AC — not charging");
    }
    public float? ChargePercent { get; set; }
    public double? DesignCapacityMwh { get; set; }
    public double? FullChargeCapacityMwh { get; set; }
    public double? RemainingCapacityMwh { get; set; }

    /// <summary>
    /// Battery wear / degradation level in percent (0% = brand new, 100% = completely degraded).
    /// Độ chai pin (%).
    /// </summary>
    public double? WearLevelPercent
    {
        get
        {
            if (ExplicitWearLevelPercent is double explicitWear && double.IsFinite(explicitWear) && explicitWear>=0 && explicitWear<=100)
                return explicitWear;
            if (DesignCapacityMwh is double design && double.IsFinite(design) && design>0 && FullChargeCapacityMwh is double full && double.IsFinite(full) && full>0)
            {
                double wear = (1.0 - (FullChargeCapacityMwh.Value / DesignCapacityMwh.Value)) * 100.0;
                return Math.Clamp(wear, 0.0, 100.0);
            }
            return null;
        }
    }

    public double? ExplicitWearLevelPercent { get; set; }

    /// <summary>
    /// Remaining battery health in percent (100% - WearLevelPercent).
    /// Sức khỏe pin (%).
    /// </summary>
    public double? HealthPercent => WearLevelPercent.HasValue ? Math.Clamp(100.0 - WearLevelPercent.Value, 0.0, 100.0) : null;

    public int? CycleCount { get; set; }
    public float? VoltageV { get; set; }
    public float? ChargeDischargeRateW { get; set; }
    public TimeSpan? EstimatedRemaining { get; set; }
}

public class NetworkInfo
{
    public string ActiveAdapter { get; set; } = "";
    public float DownloadBytesPerSec { get; set; }
    public float UploadBytesPerSec { get; set; }
    public double TotalDownloadedGb { get; set; }
    public double TotalUploadedGb { get; set; }
}

public class FanInfo
{
    public string Source { get; set; } = "";
    public string Name { get; set; } = "";
    public string HardwareType { get; set; } = "";
    public string Identifier { get; set; } = "";
    public float Rpm { get; set; }
    public float? Percent { get; set; }
}

public class TopProcessInfo
{
    public int Pid { get; set; }
    public string Name { get; set; } = "";
    public float CpuPercent { get; set; }
    public double MemoryMb { get; set; }
    public bool CpuSampleKnown { get; set; } = true;
    public DateTime? StartUtc { get; set; }
    public bool HasWindow { get; set; }
}

public sealed class ThermalWindowSummary
{
    public int Minutes { get; set; }
    public int Samples { get; set; }
    public double CoveredSeconds { get; set; }
    public double WarmSeconds { get; set; }
    public double CriticalSeconds { get; set; }
    public double LoadKnownSeconds { get; set; }
    public double LowLoadWarmSeconds { get; set; }
    public double HighLoadWarmSeconds { get; set; }
    public int Gaps { get; set; }
    public float? MinC { get; set; }
    public float? AverageC { get; set; } // Mean of valid measured samples, no interpolation over gaps
    public float? MaxC { get; set; }
}
public sealed class ThermalMinutePoint
{
    public DateTime AtUtc {get;set;}
    public int Samples {get;set;}
    public double CoveredSeconds {get;set;}
    public int Gaps {get;set;}
    public float MinC {get;set;}
    public float MeanC {get;set;}
    public float MaxC {get;set;}
}
public sealed class ThermalObservation
{
    public ThermalMinutePoint[] MinutePoints {get;set;} = Array.Empty<ThermalMinutePoint>();
    public float WarningThresholdC {get;set;}
    public float CriticalThresholdC {get;set;}
    public bool Valid { get; set; }
    public int Level { get; set; } // 0 normal, 1 monitor, 2 warning, 3 critical
    public double HotSeconds { get; set; }
    public double WarmSeconds { get; set; }
    public double LowLoadWarmSeconds { get; set; }
    public double RecoverySeconds { get; set; }
    public DateTime? LastValidSampleUtc { get; set; }
    public List<ThermalWindowSummary> Windows { get; set; } = new();
    public int Episodes { get; set; }
    public int LowLoadEpisodes { get; set; }
    public float PeakC { get; set; }
    public int Samples { get; set; }
    public bool NewWarning { get; set; }
    public bool NewCritical { get; set; }
}

public sealed class MemoryPressureObservation
{
    public bool Valid { get; set; }
    public double ContinuousHighSeconds { get; set; }
    public double ObservedSeconds { get; set; }
    public double HighSeconds { get; set; }
    public float? PeakPercent { get; set; }
    public int Samples { get; set; }
    public bool NewWarning { get; set; }
}
public sealed record HardwareChangeView(string Kind,string Change,string Before,string After);
public class HardwareSnapshot
{
    [System.Text.Json.Serialization.JsonIgnore]
    public SysPulseMonitor.Services.UsageHabitView UsageHabit {get;set;}=SysPulseMonitor.Services.UsageHabitView.Off;
    public bool HardwareBaselineAvailable {get;set;}
    public DateTime? HardwareBaselineScanUtc {get;set;}
    public bool HardwareBaselineScanFailed {get;set;}
    public string[] HardwareVerifiedKinds {get;set;}=Array.Empty<string>();
    public List<HardwareChangeView> HardwareChanges {get;set;}=new();
    public MemoryPressureObservation? MemoryPressure { get; set; }
    public ThermalObservation? CpuThermal { get; set; }
    public ThermalObservation? GpuThermal { get; set; }
    public ThermalObservation? DriveThermal { get; set; }
    public string DriveThermalName { get; set; } = "";
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public bool IsAdministrator { get; set; }
    public bool SensorWorkerActive { get; set; }
    public bool SensorAccessElevated => IsAdministrator || SensorWorkerActive;
    public CpuInfo Cpu { get; set; } = new();
    public MotherboardInfo Motherboard { get; set; } = new();
    public MemoryInfo Memory { get; set; } = new();
    public List<GpuInfo> Gpus { get; set; } = new();
    public List<StorageDriveInfo> Drives { get; set; } = new();
    public List<DiskPartitionInfo> Partitions { get; set; } = new();
    public BatteryInfo Battery { get; set; } = new();
    public NetworkInfo Network { get; set; } = new();
    public List<FanInfo> Fans { get; set; } = new();
    public string OemFanProbeStatus { get; set; } = "";
    public string OemFanProvider { get; set; } = "";
    public int? WindowsFanDeviceCount { get; set; }
    public List<SensorEntry> AllSensors { get; set; } = new();
    public List<TopProcessInfo> TopProcesses { get; set; } = new();
    public List<TopProcessInfo> TopMemoryProcesses { get; set; } = new();
    public float? MonitorCpuPercent { get; set; }
    public double? MonitorMemoryMb { get; set; }

    // Thread-safe immutable chart history snapshots
    public float[] CpuTempHistory { get; set; } = Array.Empty<float>();
    public float[] CpuLoadHistory { get; set; } = Array.Empty<float>();
    public float[] GpuTempHistory { get; set; } = Array.Empty<float>();
    public float[] DiskTempHistory { get; set; } = Array.Empty<float>();

    public GpuInfo? PrimaryGpu =>
        Gpus.OrderByDescending(g => g.CoreTempC.HasValue ? 2 : 0)
            .ThenByDescending(g => g.VramTotalMb ?? 0)
            .FirstOrDefault();

    public float? HottestDriveTempC =>
        Drives.Where(d => d.TempC.HasValue).Select(d => d.TempC!.Value).DefaultIfEmpty(float.NaN).Max() is var m && !float.IsNaN(m) ? m : null;

    // System cooling and GPU fans are distinct. Unknown legacy type remains readable.
    public float? PrimarySystemFanRpm =>
        Fans.Where(f => !f.HardwareType.StartsWith("Gpu", StringComparison.OrdinalIgnoreCase) &&
            float.IsFinite(f.Rpm) && f.Rpm >= 0)
            .OrderByDescending(f => f.Rpm).Select(f => (float?)f.Rpm).FirstOrDefault();

    public float? PrimaryFanRpm => PrimarySystemFanRpm ??
        Fans.Where(f => float.IsFinite(f.Rpm) && f.Rpm >= 0).OrderByDescending(f => f.Rpm).Select(f => (float?)f.Rpm).FirstOrDefault();

    public string DescribeFanTelemetry(bool vi)
    {
        var valid = Fans.Where(f => float.IsFinite(f.Rpm) && f.Rpm >= 0).OrderByDescending(f => f.Rpm).ToList();
        if (valid.Count > 0)
            return string.Join("; ", valid.Take(4).Select(f => $"{f.Source} / {f.Name}: {f.Rpm:0} RPM")) +
                (valid.Count > 4 ? (vi ? $" (+{valid.Count-4} quạt)" : $" (+{valid.Count-4} fans)") : "") +
                (!PrimarySystemFanRpm.HasValue ? (vi ? "; quạt hệ thống chưa đọc được" : "; system fan RPM unavailable") : "");
        if (OemFanProbeStatus == "NoValidReading")
            return vi ? $"{OemFanProvider}: thấy cảm biến nhưng chưa có RPM hợp lệ" : $"{OemFanProvider}: sensor found but no valid RPM";
        if (OemFanProbeStatus == "Unavailable" && OemFanProvider.Length>0)
            return vi ? $"{OemFanProvider}: chưa công bố RPM hoặc không có quyền đọc" : $"{OemFanProvider}: RPM unavailable or access denied";
        if (WindowsFanDeviceCount is > 0)
            return vi ? $"Windows nhận diện {WindowsFanDeviceCount} thiết bị quạt, chưa có RPM đo được" : $"Windows lists {WindowsFanDeviceCount} fan devices, no measured RPM";
        if (OemFanProbeStatus == "NoSensor" && OemFanProvider.Length>0)
            return vi ? $"{OemFanProvider} và nguồn hiện tại chưa công bố RPM" : $"{OemFanProvider} and current provider expose no RPM";
        int exposed = AllSensors.Count(s => string.Equals(s.SensorType, "Fan", StringComparison.OrdinalIgnoreCase));
        if (exposed > 0)
            return vi ? $"Thấy {exposed} cảm biến quạt nhưng chưa trả RPM" : $"{exposed} fan sensors exposed, no valid RPM";
        if (!SensorAccessElevated)
            return vi ? "Chưa thấy RPM; hãy mở quyền cảm biến" : "No RPM exposed; enable sensor access";
        if (Cpu.PawnIoInstalled == false)
            return vi ? "Chưa thấy RPM; thiếu PawnIO, xem mục CPU" : "No RPM exposed; PawnIO missing, see CPU";
        if (Motherboard.Manufacturer.Equals("HP",StringComparison.OrdinalIgnoreCase) ||
            Motherboard.Manufacturer.StartsWith("Hewlett-Packard",StringComparison.OrdinalIgnoreCase))
            return vi ? "HP: nguồn hiện tại chưa công bố RPM" : "HP: current sensor provider exposes no fan RPM";
        string brand=OperationalFanReading.Vendor(Motherboard.SystemManufacturer,Motherboard.Manufacturer,Motherboard.SystemModel);
        return brand.Length==0 ? (vi ? "Nguồn hiện tại chưa công bố RPM; tùy thiết bị" : "Current sensor provider exposes no fan RPM")
            : (vi ? $"{brand}: nguồn hiện tại chưa công bố RPM; tùy mẫu máy" : $"{brand}: current provider exposes no RPM; model dependent");
    }
}
