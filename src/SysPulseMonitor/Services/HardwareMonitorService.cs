using System.Management;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using LibreHardwareMonitor.Hardware;
using SysPulseMonitor.Models;
using SysPulseMonitor.Native;

namespace SysPulseMonitor.Services;

public sealed class HardwareMonitorService : IDisposable
{
    private readonly Computer _computer;
    private readonly UpdateVisitor _visitor = new();
    private readonly ProcessMonitorService _processMonitor = new();
    private readonly object _syncLock = new();
    private readonly Dictionary<string, (float Min, float Max)> _minMax = new(StringComparer.OrdinalIgnoreCase);
    private List<TopProcessInfo> _lastTopProcesses = new();
    private List<TopProcessInfo> _lastTopMemoryProcesses = new();
    private TopProcessInfo? _monitorProcess;
    private DateTime _lastProcessSampleUtc = DateTime.MinValue;
    private DateTime _lastPartitionSampleUtc = DateTime.MinValue;
    private List<DiskPartitionInfo> _cachedPartitions = new();
    private ulong _prevSysIdle;
    private ulong _prevSysKernel;
    private ulong _prevSysUser;
    private bool _hasPrevSysTimes;
    private float? _cachedAcpiTempC;
    private DateTime _lastAcpiReadUtc = DateTime.MinValue;
    private List<DiskSmartObservation> _cachedWmiDiskSmart = new();
    private Task<List<DiskSmartObservation>>? _diskSmartTask;
    private DateTime _diskSmartCachedUtc=DateTime.MinValue;
    private DateTime _lastDiskSmartReadUtc = DateTime.MinValue;
    private DateTime _lastWmiBatteryReadUtc = DateTime.MinValue;
    private double? _cachedWmiBatDesign;
    private double? _cachedWmiBatFull;
    private int? _cachedWmiBatCycles;
    private string? _cachedWmiBatName;
    private string? _cachedWmiBatMfg;

    // Static hardware info cached once at startup
    private CpuInfo _staticCpu = new();
    private MotherboardInfo _staticBoard = new();
    private List<RamModuleInfo> _staticRamModules = new();
    private int? _firmwareMemoryDevices;
    private double? _firmwareRamMaxGb;
    private bool _ramInventoryComplete;
    private List<GpuInfo> _staticGpus = new();
    private List<StorageDriveInfo> _staticDrives = new();
    private bool _staticLoaded;
    private bool _isAdmin;
    private bool? _pawnIoInstalled;
    private DateTime _lastPawnIoCheckUtc = DateTime.MinValue;
    private bool _disposed;
    private Task<(List<SensorEntry> Sensors, string Status, string Provider, int? WindowsCount)>? _oemFanTask;
    private List<SensorEntry> _oemFanReadings = new();
    private string _oemFanStatus = "";
    private string _oemFanProvider = "";
    private int? _windowsFanDeviceCount;
    private DateTime _oemFanCompletedUtc = DateTime.MinValue;
    private DateTime _oemFanStartedUtc = DateTime.MinValue;
    private DateTime _oemFanNextUtc = DateTime.MinValue;

    // Rolling history (60 samples, guarded by _syncLock)
    private const int HistoryCapacity = 60;
    private readonly Queue<float> _cpuTempHistory = new(HistoryCapacity);
    private readonly Queue<float> _cpuLoadHistory = new(HistoryCapacity);
    private readonly Queue<float> _gpuTempHistory = new(HistoryCapacity);
    private readonly Queue<float> _ramLoadHistory = new(HistoryCapacity);
    private readonly Queue<float> _diskTempHistory = new(HistoryCapacity);

    private bool _localSuspended;
    public HardwareSnapshot LatestSnapshot { get; private set; } = new() { Timestamp = DateTime.MinValue };

    public HardwareMonitorService()
    {
        _isAdmin = CheckIsAdministrator();
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsMotherboardEnabled = true,
            IsControllerEnabled = true,
            IsNetworkEnabled = true,
            IsStorageEnabled = true,
            IsBatteryEnabled = true,
            IsPsuEnabled = true
        };
    }

    public void Initialize()
    {
        lock (_syncLock)
        {
            if (_disposed) return;
            try { _pawnIoInstalled = LibreHardwareMonitor.PawnIo.PawnIo.IsInstalled; }
            catch { _pawnIoInstalled = null; }
            try
            {
                if (!_localSuspended) _computer.Open();
            }
            catch
            {
                // Continue gracefully with WMI/Win32 fallback if kernel driver is unavailable
                Program.WriteStartupLog("Hardware monitor open failed; using available Windows metrics.");
            }

            if (!_staticLoaded)
            {
                LoadStaticWmiSpecs();
                _staticLoaded = true;
            }
        }
    }

    internal void SuspendLocalForWorker()
    {
        lock (_syncLock)
        {
            if (_disposed || _localSuspended) return;
            _localSuspended = true;
            try { _computer.Close(); } catch { }
            _minMax.Clear();
        }
    }

    internal void ResumeLocalAfterWorker()
    {
        lock (_syncLock)
        {
            if (_disposed || !_localSuspended) return;
            _localSuspended = false;
            try { _computer.Open(); } catch { }
            _minMax.Clear();
        }
    }

    internal HardwareSnapshot AdoptWorkerSnapshot(HardwareSnapshot snapshot)
    {
        lock (_syncLock)
        {
            if (_disposed) return LatestSnapshot;
            snapshot.SensorWorkerActive = true;
            snapshot.IsAdministrator = _isAdmin; // reflects UI process, not sensor process
            foreach(var sensor in snapshot.AllSensors)
            {
                // UI owns resettable min/max, including remote samples.
                if (sensor.Value is float v && float.IsFinite(v))
                {
                    if (_minMax.TryGetValue(sensor.Identifier, out var mm))
                        _minMax[sensor.Identifier] = (Math.Min(mm.Min, v), Math.Max(mm.Max, v));
                    else _minMax[sensor.Identifier] = (v, v);
                    var current = _minMax[sensor.Identifier];
                    sensor.Min = current.Min;
                    sensor.Max = current.Max;
                }
                else { sensor.Min = null; sensor.Max = null; }
            }
            LatestSnapshot = snapshot;
            return snapshot;
        }
    }

    public void ResetMinMax()
    {
        lock (_syncLock)
        {
            _minMax.Clear();
        }
    }

    public HardwareSnapshot Poll()
    {
        lock (_syncLock)
        {
            if (_disposed || _localSuspended) return LatestSnapshot;
            if ((!LatestSnapshot.Cpu.PackageTempC.HasValue || !LatestSnapshot.PrimarySystemFanRpm.HasValue) && DateTime.UtcNow-_lastPawnIoCheckUtc>TimeSpan.FromSeconds(15))
            {
                _lastPawnIoCheckUtc=DateTime.UtcNow;
                try
                {
                    bool installed=LibreHardwareMonitor.PawnIo.PawnIo.IsInstalled;
                    bool newlyAvailable=installed && _pawnIoInstalled!=true;
                    _pawnIoInstalled=installed;
                    if(newlyAvailable){_computer.Close();_computer.Open();}
                }
                catch(Exception ex){Program.WriteStartupLog("Hardware recheck: "+ex.GetType().Name);}
            }
            var snap = new HardwareSnapshot
            {
                Timestamp = DateTime.Now,
                IsAdministrator = _isAdmin,
                Cpu = CloneCpu(_staticCpu),
                Motherboard = CloneBoard(_staticBoard),
                Memory = new MemoryInfo { Modules = _staticRamModules.ToList(), FirmwareMemoryDeviceCount=_firmwareMemoryDevices, FirmwareMaxCapacityGb=_firmwareRamMaxGb, ModuleInventoryComplete=_ramInventoryComplete }
            };

            try
            {
                _computer.Accept(_visitor);
            }
            catch
            {
                // Tolerate transient driver read exceptions
            }

            var coreMap = new Dictionary<int, CpuCoreReading>();
            var lhmGpus = new List<GpuInfo>();
            var lhmDrives = new List<StorageDriveInfo>();
            var lhmBattery = new BatteryInfo();
            float totalNetDown = 0;
            float totalNetUp = 0;
            double totalNetDownGb = 0;
            double totalNetUpGb = 0;
            string activeNic = "";
            float maxNicRate = -1f;

            foreach (IHardware hw in _computer.Hardware)
            {
                try
                {
                    ProcessHardwareNode(hw, snap, coreMap, lhmGpus, lhmDrives, lhmBattery,
                        ref totalNetDown, ref totalNetUp, ref totalNetDownGb, ref totalNetUpGb, ref activeNic, ref maxNicRate);
                }
                catch { /* a failing device must not discard other readings */ }
            }

            // Independent, documented OEM read-only source; never probe raw EC or write control values.
            SupplementOemFanSensors(snap);

            // Finalize CPU cores & zero-driver fallbacks
            snap.Cpu.Cores = coreMap.Values.OrderBy(c => c.Index).ToList();
            var temperature = CpuTemperatureSelector.Select(snap.AllSensors);
            snap.Cpu.PackageTempC = temperature.Value;
            snap.Cpu.TemperatureSource = temperature.Source;
            snap.Cpu.PawnIoInstalled = _pawnIoInstalled;
            if (!snap.Cpu.PackageTempC.HasValue)
                snap.Cpu.AcpiThermalZoneTempC = ReadAcpiThermalFallback();

            if (!snap.Cpu.CurrentClockMhz.HasValue && snap.Cpu.Cores.Any(c => c.ClockMhz.HasValue))
                snap.Cpu.CurrentClockMhz = snap.Cpu.Cores.Where(c => c.ClockMhz.HasValue).Average(c => c.ClockMhz!.Value);
            if (!snap.Cpu.TotalLoadPercent.HasValue && snap.Cpu.Cores.Any(c => c.LoadPercent.HasValue))
                snap.Cpu.TotalLoadPercent = snap.Cpu.Cores.Where(c => c.LoadPercent.HasValue).Average(c => c.LoadPercent!.Value);
            if (!snap.Cpu.TotalLoadPercent.HasValue)
                snap.Cpu.TotalLoadPercent = ReadWin32CpuLoadFallback();

            // Finalize Memory via Win32 GlobalMemoryStatusEx (always accurate even without admin)
            FillMemoryStatus(snap.Memory);

            // Finalize GPUs (merge LHM live sensors with WMI static GPU specs)
            snap.Gpus = MergeGpus(lhmGpus, _staticGpus);

            // Finalize Storage drives (merge LHM SMART sensors with WMI static specs & MSFT_StorageReliabilityCounter fallback)
            snap.Drives = MergeDrives(lhmDrives, _staticDrives);
            SupplementDrivesFromWmiSmart(snap.Drives);
            if (DateTime.UtcNow-_lastPartitionSampleUtc>=TimeSpan.FromSeconds(15))
            {
                _cachedPartitions=ReadLogicalPartitions();
                _lastPartitionSampleUtc=DateTime.UtcNow;
            }
            snap.Partitions=_cachedPartitions.ToList();

            // Finalize Battery (combine IOCTL + LHM + WMI + GetSystemPowerStatus)
            snap.Battery = BuildBatteryInfo(lhmBattery);

            // Finalize Network
            snap.Network = new NetworkInfo
            {
                ActiveAdapter = activeNic,
                DownloadBytesPerSec = totalNetDown,
                UploadBytesPerSec = totalNetUp,
                TotalDownloadedGb = totalNetDownGb,
                TotalUploadedGb = totalNetUpGb
            };

            // Uptime
            snap.Motherboard.Uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);

            // Enumerating all processes is comparatively expensive; use a wall-clock cadence, not every second tick.
            if (DateTime.UtcNow-_lastProcessSampleUtc>=TimeSpan.FromSeconds(3))
            {
                var groups=_processMonitor.SampleGroups(5);
                _lastTopProcesses=groups.Cpu;_lastTopMemoryProcesses=groups.Memory;_monitorProcess=groups.Own;
                _lastProcessSampleUtc=DateTime.UtcNow;
            }
            snap.TopProcesses = _lastTopProcesses.ToList();
            snap.TopMemoryProcesses = _lastTopMemoryProcesses.ToList();
            snap.MonitorCpuPercent = _monitorProcess is {CpuSampleKnown:true}?_monitorProcess.CpuPercent:null;
            snap.MonitorMemoryMb = _monitorProcess?.MemoryMb;

            // Update rolling history (only push valid positive sensor readings so charts never dip to 0 on transient nulls)
            if (snap.Cpu.PackageTempC.HasValue) PushHistory(_cpuTempHistory, snap.Cpu.PackageTempC.Value);
            if (snap.Cpu.TotalLoadPercent.HasValue) PushHistory(_cpuLoadHistory, snap.Cpu.TotalLoadPercent.Value);
            if (snap.PrimaryGpu?.CoreTempC is float gt) PushHistory(_gpuTempHistory, gt);
            PushHistory(_ramLoadHistory, snap.Memory.LoadPercent);
            if (snap.HottestDriveTempC is float dt) PushHistory(_diskTempHistory, dt);

            // Attach thread-safe immutable copies for lock-free UI chart rendering
            snap.CpuTempHistory = _cpuTempHistory.ToArray();
            snap.CpuLoadHistory = _cpuLoadHistory.ToArray();
            snap.GpuTempHistory = _gpuTempHistory.ToArray();
            snap.DiskTempHistory = _diskTempHistory.ToArray();

            LatestSnapshot = snap;
            return snap;
        }
    }


    // HP Client Management Interface exposes actual numeric sensor readings on supported HP systems.
    // Single nonblocking request, slow retry when unavailable, no stale values after a missed refresh.
    private void SupplementOemFanSensors(HardwareSnapshot snap)
    {
        if (!OperatingSystem.IsWindows() || snap.PrimarySystemFanRpm.HasValue) return;
        string vendor=OperationalFanReading.Vendor(snap.Motherboard.SystemManufacturer,snap.Motherboard.Manufacturer,snap.Motherboard.SystemModel);
        DateTime now = DateTime.UtcNow;
        if (_oemFanTask is { IsCompleted: true })
        {
            try
            {
                var result = _oemFanTask.GetAwaiter().GetResult();
                _oemFanReadings = result.Sensors;
                _oemFanStatus = result.Status;
                _oemFanProvider = result.Provider;
                _windowsFanDeviceCount = result.WindowsCount;
            }
            catch { _oemFanReadings = new(); _oemFanStatus = "Unavailable"; _windowsFanDeviceCount=null; }
            _oemFanCompletedUtc = _oemFanStartedUtc; // age from request start, not delayed completion
            _oemFanNextUtc = now.AddSeconds(_oemFanStatus == "Measured" ? 5 : 60);
            _oemFanTask = null;
        }
        if (_oemFanTask == null && now >= _oemFanNextUtc)
        {
            _oemFanStartedUtc = now;
            _oemFanTask = Task.Run(()=>ReadOemFanSensors(vendor));
        }
        snap.OemFanProbeStatus = _oemFanStatus;
        snap.OemFanProvider = _oemFanProvider;
        if (now - _oemFanCompletedUtc <= TimeSpan.FromSeconds(90) && now >= _oemFanCompletedUtc)
            snap.WindowsFanDeviceCount = _windowsFanDeviceCount;
        // A failed/late update must never cause a cached RPM to masquerade as a fresh live reading.
        if (now - _oemFanCompletedUtc > TimeSpan.FromSeconds(10) || now < _oemFanCompletedUtc)
        {
            if (_oemFanStatus == "Measured") snap.OemFanProbeStatus = "Unavailable";
            return;
        }
        foreach (var entry in _oemFanReadings)
        {
            var reading = new SensorEntry { HardwareName = entry.HardwareName, HardwareType = entry.HardwareType,
                SensorType = entry.SensorType, Identifier = entry.Identifier, Name = entry.Name, Value = entry.Value, Unit = entry.Unit };
            if (reading.Value is float value)
            {
                if (_minMax.TryGetValue(reading.Identifier, out var mm))
                    _minMax[reading.Identifier] = (Math.Min(mm.Min, value), Math.Max(mm.Max, value));
                else _minMax[reading.Identifier] = (value, value);
                var range = _minMax[reading.Identifier];
                reading.Min = range.Min; reading.Max = range.Max;
                snap.Fans.Add(new FanInfo { Source = reading.HardwareName, Name = reading.Name, HardwareType = reading.HardwareType,
                    Identifier = reading.Identifier, Rpm = value });
            }
            snap.AllSensors.Add(reading);
            snap.Motherboard.BoardSensors.Add(reading);
        }
    }


    private static (List<SensorEntry> Sensors, string Status, string Provider, int? WindowsCount) ReadOemFanSensors(string vendor)
    {
        if (vendor=="HP")
        {
            var hp=ReadHpFanSensors();
            return (hp.Sensors,hp.Status,"HP CMI",hp.Status=="Measured"?null:ReadWindowsFanCount());
        }
        if(vendor=="Dell")
        {
            var dell=ReadDellFanSensors();
            return (dell.Sensors,dell.Status,"Dell Command Monitor",dell.Status=="Measured"?null:ReadWindowsFanCount());
        }
        return (new(), "", "", ReadWindowsFanCount());
    }

    // Windows Win32_Fan is an inventory, not a source of measured speed.
    // Do not query DesiredSpeed, PWM or infer RPM by temperature.
    private static int? ReadWindowsFanCount()
    {
        try
        {
            using var search=new ManagementObjectSearcher("SELECT DeviceID FROM Win32_Fan");
            search.Options.Timeout=TimeSpan.FromSeconds(3); search.Options.ReturnImmediately=true; search.Options.Rewindable=false;
            using var result=search.Get();
            var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(ManagementObject row in result) using(row)
            {
                string id=Convert.ToString(row["DeviceID"])??"";
                if(id.Length>0) ids.Add(id);
            }
            return ids.Count;
        }
        catch {return null;}
    }

    private static (List<SensorEntry> Sensors, string Status) ReadDellFanSensors()
    {
        var sensors=new List<SensorEntry>();
        try
        {
            using var search=new ManagementObjectSearcher(@"\\.\root\dcim\sysman",
                "SELECT ElementName, DeviceID, SensorType, BaseUnits, RateUnits, ValueFormulation, UnitModifier, CurrentReading, OperationalStatus, HealthState, CurrentState FROM DCIM_NumericSensor WHERE BaseUnits=19");
            search.Options.Timeout=TimeSpan.FromSeconds(3); search.Options.ReturnImmediately=true; search.Options.Rewindable=false;
            using var result=search.Get();
            foreach(ManagementObject row in result) using(row)
            {
                try
                {
                    string name=Convert.ToString(row["ElementName"])??"", id=Convert.ToString(row["DeviceID"])??"";
                    if(name.Length==0 || id.Length==0 || sensors.Any(s=>s.Identifier.Equals("dell-dcm/fan/"+id,StringComparison.OrdinalIgnoreCase))) continue;
                    int? Int(string key)=>row[key]==null?null:Convert.ToInt32(row[key],System.Globalization.CultureInfo.InvariantCulture);
                    int? type=Int("SensorType"), units=Int("BaseUnits");
                    if(units!=19 || !OperationalFanReading.IsFan(name,type,18)) continue;
                    int? status=null;
                    var rawStatus=row["OperationalStatus"];
                    if(rawStatus is Array states)
                    {
                        var converted=states.Cast<object>().Select(x=>Convert.ToInt32(x,System.Globalization.CultureInfo.InvariantCulture)).Distinct().ToArray();
                        if(converted.Length==1) status=converted[0];
                    }
                    else if(rawStatus!=null) status=Convert.ToInt32(rawStatus,System.Globalization.CultureInfo.InvariantCulture);
                    double? raw=row["CurrentReading"]==null?null:Convert.ToDouble(row["CurrentReading"],System.Globalization.CultureInfo.InvariantCulture);
                    float? rpm=OperationalFanReading.DecodeDell(name,type,units,Int("RateUnits"),Int("ValueFormulation"),Int("UnitModifier"),raw,status,Int("HealthState"),Convert.ToString(row["CurrentState"]));
                    sensors.Add(new SensorEntry{HardwareName="Dell Command Monitor",HardwareType="Motherboard",SensorType="Fan",Name=name,Identifier="dell-dcm/fan/"+id,Value=rpm,Unit="RPM"});
                }
                catch {}
            }
            return(sensors,sensors.Any(s=>s.Value.HasValue)?"Measured":sensors.Count>0?"NoValidReading":"NoSensor");
        }
        catch {return(new(),"Unavailable");}
    }

    private static (List<SensorEntry> Sensors, string Status) ReadHpFanSensors()
    {
        var sensors = new List<SensorEntry>();
        try
        {
            using var search = new ManagementObjectSearcher(@"\\.\root\HP\InstrumentedBIOS",
                "SELECT Name, SensorType, BaseUnits, UnitModifier, CurrentReading, OperationalStatus, CurrentState FROM HP_BIOSNumericSensor WHERE BaseUnits=18");
            search.Options.Timeout = TimeSpan.FromSeconds(3);
            search.Options.ReturnImmediately = true; search.Options.Rewindable = false;
            using var rows = search.Get();
            foreach (ManagementObject row in rows)
            {
                using (row)
                {
                    try
                    {
                        string name = Convert.ToString(row["Name"]) ?? "";
                        if (string.IsNullOrWhiteSpace(name) || sensors.Any(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) continue;
                        int? Int(string key) => row[key] == null ? null : Convert.ToInt32(row[key], System.Globalization.CultureInfo.InvariantCulture);
                        double? raw = row["CurrentReading"] == null ? null : Convert.ToDouble(row["CurrentReading"], System.Globalization.CultureInfo.InvariantCulture);
                        int? type = Int("SensorType"), unit = Int("BaseUnits");
                        if (!OperationalFanReading.IsFan(name, type, unit)) continue;
                        float? rpm = OperationalFanReading.Decode(name, type, unit, Int("UnitModifier"), raw, Int("OperationalStatus"), Convert.ToString(row["CurrentState"]));
                        sensors.Add(new SensorEntry { HardwareName = "HP CMI", HardwareType = "Motherboard", SensorType = "Fan",
                            Name = name, Identifier = "hp-cmi/fan/" + name, Value = rpm, Unit = "RPM" });
                    }
                    catch { /* incomplete row cannot become a reading */ }
                }
            }
            return (sensors, sensors.Any(s => s.Value.HasValue) ? "Measured" : sensors.Count > 0 ? "NoValidReading" : "NoSensor");
        }
        catch { return (new(), "Unavailable"); }
    }

    private static IEnumerable<(IHardware Owner, ISensor Sensor)> EnumerateSensors(IHardware root)
    {
        var pending = new Stack<IHardware>();
        var seenNodes = new HashSet<IHardware>(ReferenceEqualityComparer.Instance);
        var seenSensors = new HashSet<string>(StringComparer.Ordinal);
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (!seenNodes.Add(node)) continue;
            ISensor[] sensors;
            IHardware[] children;
            try { sensors = node.Sensors; } catch { sensors = Array.Empty<ISensor>(); }
            try { children = node.SubHardware; } catch { children = Array.Empty<IHardware>(); }
            foreach (var sensor in sensors)
                if (seenSensors.Add(sensor.Identifier.ToString())) yield return (node, sensor);
            foreach (var child in children) pending.Push(child);
        }
    }

    private void ProcessHardwareNode(
        IHardware hw,
        HardwareSnapshot snap,
        Dictionary<int, CpuCoreReading> coreMap,
        List<GpuInfo> lhmGpus,
        List<StorageDriveInfo> lhmDrives,
        BatteryInfo lhmBattery,
        ref float totalNetDown,
        ref float totalNetUp,
        ref double totalNetDownGb,
        ref double totalNetUpGb,
        ref string activeNic,
        ref float maxNicRate)
    {
        var ownedSensors = EnumerateSensors(hw).ToList();
        // Read each sensor value once; all summary and detail consumers use the same finite observation.
        var allSensors = new List<(ISensor Sensor, float Value)>(ownedSensors.Count);

        foreach (var owned in ownedSensors)
        {
            var s = owned.Sensor;
            var owner = owned.Owner;
            string id = s.Identifier.ToString();
            // A failed property read must not discard unrelated fan/temperature sensors.
            float? val = null, min = null, max = null;
            try { val = s.Value; } catch { }
            try { min = s.Min; } catch { }
            try { max = s.Max; } catch { }
            val = TelemetryValues.Finite(val);
            min = TelemetryValues.Finite(min);
            max = TelemetryValues.Finite(max);
            if (val is float measured) allSensors.Add((s, measured));

            if (val.HasValue)
            {
                if (_minMax.TryGetValue(id, out var mm))
                {
                    mm = (Math.Min(mm.Min, val.Value), Math.Max(mm.Max, val.Value));
                    _minMax[id] = mm;
                }
                else
                {
                    mm = (val.Value, val.Value);
                    _minMax[id] = mm;
                }
                min = mm.Min;
                max = mm.Max;
            }

            var entry = new SensorEntry
            {
                HardwareName = owner.Name,
                HardwareType = owner.HardwareType.ToString(),
                SensorType = s.SensorType.ToString(),
                Name = s.Name,
                Identifier = id,
                Value = val,
                Min = min,
                Max = max,
                Unit = GetUnit(s.SensorType)
            };
            snap.AllSensors.Add(entry);

            if (owner.HardwareType is HardwareType.Motherboard or HardwareType.SuperIO or HardwareType.Cooler or HardwareType.EmbeddedController)
                snap.Motherboard.BoardSensors.Add(entry);
            // Valid zero RPM is a stopped fan, not an unavailable reading.
            if (s.SensorType == SensorType.Fan && val is >= 0 && float.IsFinite(val.Value))
                snap.Fans.Add(new FanInfo { Source = owner.Name, Name = s.Name, HardwareType = owner.HardwareType.ToString(),
                    Identifier = id, Rpm = val.Value });
        }

        switch (hw.HardwareType)
        {
            case HardwareType.Cpu:
                if (string.IsNullOrWhiteSpace(snap.Cpu.Name) || snap.Cpu.Name == "Unknown CPU")
                    snap.Cpu.Name = hw.Name;

                foreach (var (s, v) in allSensors)
                {
                    string name = s.Name;

                    if (s.SensorType == SensorType.Temperature)
                    {
                        if (!CpuTemperatureSelector.IsValid(v)
                            || name.Contains("Distance", StringComparison.OrdinalIgnoreCase)
                            || name.Contains("TjMax", StringComparison.OrdinalIgnoreCase)
                            || name.Contains("Limit", StringComparison.OrdinalIgnoreCase))
                            continue;

                        if (TryExtractCoreIndex(name, out int idx))
                        {
                            var cr = GetOrAddCore(coreMap, idx, name);
                            cr.TempC = v;
                        }
                    }
                    else if (s.SensorType == SensorType.Load)
                    {
                        if (name.Contains("CPU Total", StringComparison.OrdinalIgnoreCase))
                            snap.Cpu.TotalLoadPercent = v;
                        else if (TryExtractCoreIndex(name, out int idx))
                        {
                            var cr = GetOrAddCore(coreMap, idx, name);
                            // If hyperthreaded (Thread #1 / Thread #2), keep max or average cleanly
                            cr.LoadPercent = cr.LoadPercent.HasValue ? Math.Max(cr.LoadPercent.Value, v) : v;
                        }
                    }
                    else if (s.SensorType == SensorType.Clock)
                    {
                        if (name.Contains("Effective", StringComparison.OrdinalIgnoreCase))
                            continue;

                        if (name.Contains("Bus", StringComparison.OrdinalIgnoreCase))
                            snap.Cpu.BusClockMhz = v;
                        else if (TryExtractCoreIndex(name, out int idx))
                        {
                            var cr = GetOrAddCore(coreMap, idx, name);
                            cr.ClockMhz = v;
                        }
                        else if (!snap.Cpu.CurrentClockMhz.HasValue)
                        {
                            snap.Cpu.CurrentClockMhz = v;
                        }
                    }
                    else if (s.SensorType == SensorType.Power)
                    {
                        if (name.Contains("Package", StringComparison.OrdinalIgnoreCase) || !snap.Cpu.PackagePowerW.HasValue)
                            snap.Cpu.PackagePowerW = v;
                    }
                    else if (s.SensorType == SensorType.Voltage)
                    {
                        if (name.Contains("Core", StringComparison.OrdinalIgnoreCase) ||
                            name.Contains("VID", StringComparison.OrdinalIgnoreCase) ||
                            !snap.Cpu.CoreVoltageV.HasValue)
                        {
                            if (v > 0.2f && v < 2.5f)
                                snap.Cpu.CoreVoltageV = v;
                        }
                    }
                }
                break;

            case HardwareType.GpuNvidia:
            case HardwareType.GpuAmd:
            case HardwareType.GpuIntel:
                var gpu = new GpuInfo
                {
                    Name = hw.Name,
                    Vendor = hw.HardwareType switch
                    {
                        HardwareType.GpuNvidia => "NVIDIA",
                        HardwareType.GpuAmd => "AMD",
                        HardwareType.GpuIntel => "Intel",
                        _ => ""
                    }
                };
                foreach (var (s, v) in allSensors)
                {

                    string n = s.Name;

                    switch (s.SensorType)
                    {
                        case SensorType.Temperature:
                            if (!float.IsFinite(v) || v <= 0 || v > 150) break;
                            if (n.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase)) gpu.HotSpotTempC = v;
                            else if (n.Contains("Core", StringComparison.OrdinalIgnoreCase) || n.Contains("GPU Temperature", StringComparison.OrdinalIgnoreCase) || n.Equals("GPU", StringComparison.OrdinalIgnoreCase) || n.Contains("Package", StringComparison.OrdinalIgnoreCase)) gpu.CoreTempC = v;
                            break;
                        case SensorType.Load:
                            if (n.Contains("Core", StringComparison.OrdinalIgnoreCase) || n.Contains("D3D 3D", StringComparison.OrdinalIgnoreCase))
                                gpu.CoreLoadPercent = Math.Max(gpu.CoreLoadPercent ?? 0, v);
                            else if (n.Contains("Memory", StringComparison.OrdinalIgnoreCase))
                                gpu.MemoryLoadPercent = v;
                            break;
                        case SensorType.Clock:
                            if (n.Contains("Core", StringComparison.OrdinalIgnoreCase)) gpu.CoreClockMhz = v;
                            else if (n.Contains("Memory", StringComparison.OrdinalIgnoreCase)) gpu.MemoryClockMhz = v;
                            break;
                        case SensorType.SmallData:
                            if (n.Contains("Memory Used", StringComparison.OrdinalIgnoreCase)) gpu.VramUsedMb = v;
                            else if (n.Contains("Memory Total", StringComparison.OrdinalIgnoreCase)) gpu.VramTotalMb = v;
                            break;
                        case SensorType.Power:
                            if (!gpu.PowerW.HasValue || n.Contains("Package", StringComparison.OrdinalIgnoreCase)) gpu.PowerW = v;
                            break;
                        case SensorType.Fan:
                            if (v >= 0 && float.IsFinite(v))
                                gpu.FanRpm = Math.Max(gpu.FanRpm ?? 0, v);
                            break;
                        case SensorType.Control:
                            if (n.Contains("Fan", StringComparison.OrdinalIgnoreCase)) gpu.FanPercent = v;
                            break;
                    }
                }
                lhmGpus.Add(gpu);
                break;

            case HardwareType.Storage:
                var drive = new StorageDriveInfo
                {
                    Name = hw.Name,
                    MediaType = InferMediaType(hw.Name, "")
                };
                foreach (var (s, v) in allSensors)
                {

                    string n = s.Name;

                    switch (s.SensorType)
                    {
                        case SensorType.Temperature:
                            if (!drive.TempC.HasValue || n.Equals("Temperature", StringComparison.OrdinalIgnoreCase) || n.Contains("Composite", StringComparison.OrdinalIgnoreCase))
                                drive.TempC = v;
                            break;
                        case SensorType.Level:
                            if (n.Contains("Remaining Life", StringComparison.OrdinalIgnoreCase) || n.Contains("Available Spare", StringComparison.OrdinalIgnoreCase))
                            {
                                if (!drive.RemainingLifePercent.HasValue || n.Contains("Remaining Life", StringComparison.OrdinalIgnoreCase))
                                    drive.RemainingLifePercent = v;
                            }
                            else if (n.Contains("Percentage Used", StringComparison.OrdinalIgnoreCase))
                            {
                                drive.RemainingLifePercent = Math.Clamp(100f - v, 0f, 100f);
                            }
                            break;
                        case SensorType.Load:
                            if (n.Contains("Used Space", StringComparison.OrdinalIgnoreCase)) drive.UsedSpacePercent = v;
                            else if (n.Contains("Total Activity", StringComparison.OrdinalIgnoreCase)) drive.ActivityPercent = v;
                            break;
                        case SensorType.Throughput:
                            if (n.Contains("Read Rate", StringComparison.OrdinalIgnoreCase)) drive.ReadRateMbPerSec = v / (1024f * 1024f);
                            else if (n.Contains("Write Rate", StringComparison.OrdinalIgnoreCase)) drive.WriteRateMbPerSec = v / (1024f * 1024f);
                            break;
                        case SensorType.Data:
                            if (n.Contains("Data Written", StringComparison.OrdinalIgnoreCase)) drive.DataWrittenGb = v;
                            break;
                        case SensorType.Factor:
                            if (n.Contains("Power On Hours", StringComparison.OrdinalIgnoreCase)) drive.PowerOnHours = v;
                            break;
                    }
                }
                lhmDrives.Add(drive);
                break;

            case HardwareType.Battery:
                lhmBattery.Present = true;
                if (string.IsNullOrWhiteSpace(lhmBattery.Name)) lhmBattery.Name = hw.Name;
                foreach (var (s, v) in allSensors)
                {

                    string n = s.Name;

                    if (s.SensorType == SensorType.Level)
                    {
                        if (n.Contains("Degradation", StringComparison.OrdinalIgnoreCase))
                            lhmBattery.ExplicitWearLevelPercent = v;
                        else if (n.Contains("Charge", StringComparison.OrdinalIgnoreCase))
                            lhmBattery.ChargePercent = v;
                    }
                    else if (s.SensorType == SensorType.Energy)
                    {
                        if (n.Contains("Designed", StringComparison.OrdinalIgnoreCase)) lhmBattery.DesignCapacityMwh = v;
                        else if (n.Contains("Fully-Charged", StringComparison.OrdinalIgnoreCase) || n.Contains("Full", StringComparison.OrdinalIgnoreCase)) lhmBattery.FullChargeCapacityMwh = v;
                        else if (n.Contains("Remaining", StringComparison.OrdinalIgnoreCase)) lhmBattery.RemainingCapacityMwh = v;
                    }
                    else if (s.SensorType == SensorType.Voltage && v > 0)
                    {
                        lhmBattery.VoltageV = v;
                    }
                    else if (s.SensorType == SensorType.Power)
                    {
                        if (n.Contains("Charge", StringComparison.OrdinalIgnoreCase) && v > 0)
                        {
                            lhmBattery.ChargeDischargeRateW = v;
                            lhmBattery.IsCharging = true;
                        }
                        else if (n.Contains("Discharge", StringComparison.OrdinalIgnoreCase) && v > 0)
                        {
                            lhmBattery.ChargeDischargeRateW = -v;
                        }
                    }
                    else if (s.SensorType == SensorType.TimeSpan && v > 0)
                    {
                        lhmBattery.EstimatedRemaining = TimeSpan.FromSeconds(v);
                    }
                }
                break;

            case HardwareType.Network:
                float nicDown = 0, nicUp = 0;
                foreach (var (s, v) in allSensors)
                {

                    if (s.SensorType == SensorType.Throughput)
                    {
                        if (s.Name.Contains("Download", StringComparison.OrdinalIgnoreCase)) nicDown += v;
                        else if (s.Name.Contains("Upload", StringComparison.OrdinalIgnoreCase)) nicUp += v;
                    }
                    else if (s.SensorType == SensorType.Data)
                    {
                        if (s.Name.Contains("Downloaded", StringComparison.OrdinalIgnoreCase)) totalNetDownGb += v;
                        else if (s.Name.Contains("Uploaded", StringComparison.OrdinalIgnoreCase)) totalNetUpGb += v;
                    }
                }
                totalNetDown += nicDown;
                totalNetUp += nicUp;
                if (nicDown + nicUp > maxNicRate)
                {
                    maxNicRate = nicDown + nicUp;
                    activeNic = hw.Name;
                }
                break;
        }
    }

    private void LoadStaticWmiSpecs()
    {
        if (!OperatingSystem.IsWindows()) return;

        // 1. CPU
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, Manufacturer, SocketDesignation, Description, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, L2CacheSize, L3CacheSize, VirtualizationFirmwareEnabled, Architecture FROM Win32_Processor");
            using var results = searcher.Get();
            foreach (ManagementObject obj in results)
            {
                using (obj)
                {
                    _staticCpu = new CpuInfo
                    {
                        Name = (obj["Name"]?.ToString() ?? "Unknown CPU").Trim(),
                        Manufacturer = (obj["Manufacturer"]?.ToString() ?? "").Trim(),
                        Socket = (obj["SocketDesignation"]?.ToString() ?? "").Trim(),
                        Description = (obj["Description"]?.ToString() ?? "").Trim(),
                        PhysicalCores = Convert.ToInt32(obj["NumberOfCores"] ?? Environment.ProcessorCount),
                        LogicalProcessors = Convert.ToInt32(obj["NumberOfLogicalProcessors"] ?? Environment.ProcessorCount),
                        BaseClockMhz = Convert.ToInt32(obj["MaxClockSpeed"] ?? 0),
                        MaxClockMhz = Convert.ToInt32(obj["MaxClockSpeed"] ?? 0),
                        L2Cache = FormatCacheKb(obj["L2CacheSize"]),
                        L3Cache = FormatCacheKb(obj["L3CacheSize"]),
                        VirtualizationEnabled = Convert.ToBoolean(obj["VirtualizationFirmwareEnabled"] ?? false),
                        Architecture = DecodeCpuArchitecture(obj["Architecture"])
                    };
                    break;
                }
            }
        }
        catch { }

        // System OEM identity is distinct from motherboard manufacturer on assembled PCs.
        try
        {
            using var systemSearcher=new ManagementObjectSearcher("SELECT Manufacturer, Model FROM Win32_ComputerSystem");
            using var systems=systemSearcher.Get();
            foreach(ManagementObject item in systems) using(item)
            {
                _staticBoard.SystemManufacturer=(Convert.ToString(item["Manufacturer"])??"").Trim();
                _staticBoard.SystemModel=(Convert.ToString(item["Model"])??"").Trim();
                break;
            }
        }
        catch {}
        // 2. Motherboard + BIOS + OS
        try
        {
            using var boardSearcher = new ManagementObjectSearcher("SELECT Manufacturer, Product, Version, SerialNumber FROM Win32_BaseBoard");
            using var results = boardSearcher.Get();
            foreach (ManagementObject obj in results)
            {
                using (obj)
                {
                    _staticBoard.Manufacturer = (obj["Manufacturer"]?.ToString() ?? "").Trim();
                    _staticBoard.Product = (obj["Product"]?.ToString() ?? "").Trim();
                    _staticBoard.Version = (obj["Version"]?.ToString() ?? "").Trim();
                    _staticBoard.SerialNumber = (obj["SerialNumber"]?.ToString() ?? "").Trim();
                    break;
                }
            }
        }
        catch { }

        try
        {
            using var biosSearcher = new ManagementObjectSearcher("SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS");
            using var results = biosSearcher.Get();
            foreach (ManagementObject obj in results)
            {
                using (obj)
                {
                    _staticBoard.BiosVendor = (obj["Manufacturer"]?.ToString() ?? "").Trim();
                    _staticBoard.BiosVersion = (obj["SMBIOSBIOSVersion"]?.ToString() ?? "").Trim();
                    string rawDate = obj["ReleaseDate"]?.ToString() ?? "";
                    _staticBoard.BiosDate = rawDate.Length >= 8
                        ? $"{rawDate[..4]}-{rawDate[4..6]}-{rawDate[6..8]}"
                        : rawDate;
                    break;
                }
            }
        }
        catch { }

        try
        {
            using var osSearcher = new ManagementObjectSearcher("SELECT Caption, Version, BuildNumber, OSArchitecture FROM Win32_OperatingSystem");
            using var results = osSearcher.Get();
            foreach (ManagementObject obj in results)
            {
                using (obj)
                {
                    _staticBoard.OsName = $"{obj["Caption"]?.ToString()?.Trim()} ({obj["OSArchitecture"]})";
                    _staticBoard.OsVersion = $"{obj["Version"]} (Build {obj["BuildNumber"]})";
                    break;
                }
            }
        }
        catch { }

        // 3. RAM Modules
        var modules = new List<RamModuleInfo>();
        _ramInventoryComplete=false;
        try
        {
            using var ramSearcher = new ManagementObjectSearcher("SELECT DeviceLocator, Manufacturer, PartNumber, Capacity, Speed, ConfiguredClockSpeed, SMBIOSMemoryType, MemoryType, FormFactor, ConfiguredVoltage FROM Win32_PhysicalMemory");
            using var results = ramSearcher.Get();
            foreach (ManagementObject obj in results)
            {
                using (obj)
                {
                    ulong capBytes = Convert.ToUInt64(obj["Capacity"] ?? 0UL);
                    int cfgSpeed = Convert.ToInt32(obj["ConfiguredClockSpeed"] ?? 0);
                    int reportedSpeed=Convert.ToInt32(obj["Speed"] ?? 0);
                    int speed = cfgSpeed > 0 ? cfgSpeed : reportedSpeed;
                    int smbiosType = Convert.ToInt32(obj["SMBIOSMemoryType"] ?? 0);
                    int legacyType = Convert.ToInt32(obj["MemoryType"] ?? 0);
                    int mv = Convert.ToInt32(obj["ConfiguredVoltage"] ?? 0);

                    modules.Add(new RamModuleInfo
                    {
                        Slot = (obj["DeviceLocator"]?.ToString() ?? "DIMM").Trim(),
                        Manufacturer = (obj["Manufacturer"]?.ToString() ?? "Unknown").Trim(),
                        PartNumber = (obj["PartNumber"]?.ToString() ?? "").Trim(),
                        CapacityGb = capBytes / (1024.0 * 1024.0 * 1024.0),
                        SpeedMhz = speed,
                        ReportedSpeedMhz=reportedSpeed>0?reportedSpeed:null,
                        ConfiguredSpeedMhz=cfgSpeed>0?cfgSpeed:null,
                        MemoryType = DecodeDdrType(smbiosType > 0 ? smbiosType : legacyType),
                        FormFactor = DecodeRamFormFactor(Convert.ToInt32(obj["FormFactor"] ?? 0)),
                        Voltage = mv > 0 ? $"{mv / 1000.0:0.00} V" : "--"
                    });
                }
            }
            _ramInventoryComplete=modules.Count>0&&modules.All(m=>m.CapacityGb>0);
        }
        catch { }
        _staticRamModules = modules;
        _firmwareMemoryDevices=null;_firmwareRamMaxGb=null;
        try
        {
            using var arraySearcher=new ManagementObjectSearcher("SELECT MemoryDevices, MaxCapacityEx FROM Win32_PhysicalMemoryArray WHERE Use=3");
            arraySearcher.Options.Timeout=TimeSpan.FromSeconds(5);
            using var arrays=arraySearcher.Get();
            int slots=0, count=0;ulong kb=0;bool slotsKnown=true,maxKnown=true;
            foreach(ManagementObject row in arrays)using(row)
            {
                count++;int n=Convert.ToInt32(row["MemoryDevices"]??0);ulong max=Convert.ToUInt64(row["MaxCapacityEx"]??0UL);
                if(n<=0||n>256)slotsKnown=false;else slots=checked(slots+n);
                if(max==0)maxKnown=false;else kb=checked(kb+max);
            }
            double gb=kb/(1024d*1024d);
            if(count>0&&slotsKnown&&slots>0&&(!_ramInventoryComplete||slots>=modules.Count))_firmwareMemoryDevices=slots;
            if(count>0&&maxKnown&&gb>0&&gb<=1024*1024d&&(!_ramInventoryComplete||gb>=modules.Sum(m=>m.CapacityGb)))_firmwareRamMaxGb=gb;
        }
        catch { }

        // 4. GPUs
        var gpus = new List<GpuInfo>();
        try
        {
            using var gpuSearcher = new ManagementObjectSearcher("SELECT Name, AdapterCompatibility, DriverVersion, AdapterRAM, CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate FROM Win32_VideoController");
            using var results = gpuSearcher.Get();
            foreach (ManagementObject obj in results)
            {
                using (obj)
                {
                    string name = (obj["Name"]?.ToString() ?? "").Trim();
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    ulong ramBytes = Convert.ToUInt64(obj["AdapterRAM"] ?? 0UL);
                    string res = "";
                    if (obj["CurrentHorizontalResolution"] != null && obj["CurrentVerticalResolution"] != null)
                    {
                        res = $"{obj["CurrentHorizontalResolution"]}×{obj["CurrentVerticalResolution"]}";
                        if (obj["CurrentRefreshRate"] != null) res += $" @ {obj["CurrentRefreshRate"]}Hz";
                    }
                    gpus.Add(new GpuInfo
                    {
                        Name = name,
                        Vendor = (obj["AdapterCompatibility"]?.ToString() ?? "").Trim(),
                        DriverVersion = (obj["DriverVersion"]?.ToString() ?? "").Trim(),
                        VramTotalMb = ramBytes > 0 ? ramBytes / (1024f * 1024f) : null,
                        Resolution = res
                    });
                }
            }
        }
        catch { }
        _staticGpus = gpus;

        // 5. Storage Drives (Win32_DiskDrive + MSFT_PhysicalDisk for NVMe/SSD/HDD type & health)
        var drives = new List<StorageDriveInfo>();
        var mediaByModel = new List<(string Model,string Serial,string Media,string Bus)>();
        try
        {
            using var msftSearcher = new ManagementObjectSearcher(@"\\.\root\Microsoft\Windows\Storage",
                "SELECT FriendlyName, Model, SerialNumber, MediaType, BusType, HealthStatus FROM MSFT_PhysicalDisk");
            using var results = msftSearcher.Get();
            foreach (ManagementObject obj in results)
            {
                using (obj)
                {
                    string model = (obj["Model"]?.ToString() ?? obj["FriendlyName"]?.ToString() ?? "").Trim();
                    int media = Convert.ToInt32(obj["MediaType"] ?? 0);
                    int bus = Convert.ToInt32(obj["BusType"] ?? 0);
                    int health = obj["HealthStatus"]==null?-1:Convert.ToInt32(obj["HealthStatus"]);

                    string busStr = bus switch
                    {
                        17 => "NVMe",
                        11 => "SATA",
                        7 => "USB",
                        10 => "SAS",
                        8 => "RAID",
                        _ => "Unknown"
                    };
                    string mediaStr = media switch
                    {
                        4 => bus == 17 ? "NVMe SSD" : bus==11 ? "SATA SSD" : "SSD",
                        3 => "HDD",
                        5 => "SCM",
                        _ => bus == 17 ? "NVMe SSD" : "Disk"
                    };
                    string healthStr = health switch
                    {
                        0 => "Healthy",
                        1 => "Warning",
                        2 => "Unhealthy",
                        _ => "Unknown"
                    };
                    if (!string.IsNullOrWhiteSpace(model))
                        mediaByModel.Add((model,(obj["SerialNumber"]?.ToString()??"").Trim(),mediaStr,busStr));
                }
            }
        }
        catch { }

        try
        {
            using var diskSearcher = new ManagementObjectSearcher("SELECT Model, InterfaceType, FirmwareRevision, SerialNumber, Size, Status FROM Win32_DiskDrive");
            using var results = diskSearcher.Get();
            foreach (ManagementObject obj in results)
            {
                using (obj)
                {
                    string model = (obj["Model"]?.ToString() ?? "Disk Drive").Trim();
                    string iface = (obj["InterfaceType"]?.ToString() ?? "").Trim();
                    ulong sizeBytes = Convert.ToUInt64(obj["Size"] ?? 0UL);
                    string status = (obj["Status"]?.ToString() ?? "Unknown").Trim();

                    string mediaType = InferMediaType(model, iface);
                    string health = status;

                    string serial=(obj["SerialNumber"]?.ToString()??"").Trim();
                    string verifiedBus="";
                    string digest=HardwareIdentity.DigestSerial(serial);
                    var matches=mediaByModel.Where(k=>digest.Length>0&&HardwareIdentity.DigestSerial(k.Serial)==digest).ToList();
                    if(matches.Count==1){mediaType=matches[0].Media;iface=matches[0].Bus;verifiedBus=iface=="Unknown"?"":iface;}

                    drives.Add(new StorageDriveInfo
                    {
                        Name = model,
                        MediaType = mediaType,
                        InterfaceType = iface,
                        VerifiedBusType=verifiedBus,
                        Firmware = (obj["FirmwareRevision"]?.ToString() ?? "").Trim(),
                        SerialNumber = (obj["SerialNumber"]?.ToString() ?? "").Trim(),
                        SizeGb = sizeBytes / (1024.0 * 1024.0 * 1024.0),
                        HealthStatus = "Unknown" // Static startup values are not live verified SMART telemetry.
                    });
                }
            }
        }
        catch { }
        var repeatedSerials=drives.Where(d=>HardwareIdentity.DigestSerial(d.SerialNumber).Length>0).GroupBy(d=>HardwareIdentity.DigestSerial(d.SerialNumber)).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
        foreach(var d in drives.Where(d=>repeatedSerials.Contains(HardwareIdentity.DigestSerial(d.SerialNumber))))d.VerifiedBusType="";
        _staticDrives = drives;
    }

    private BatteryInfo BuildBatteryInfo(BatteryInfo lhm)
    {
        var bat = new BatteryInfo
        {
            Present = lhm.Present,
            Name = lhm.Name,
            ChargePercent = lhm.ChargePercent,
            DesignCapacityMwh = lhm.DesignCapacityMwh,
            FullChargeCapacityMwh = lhm.FullChargeCapacityMwh,
            RemainingCapacityMwh = lhm.RemainingCapacityMwh,
            ExplicitWearLevelPercent = lhm.ExplicitWearLevelPercent,
            VoltageV = lhm.VoltageV,
            ChargeDischargeRateW = lhm.ChargeDischargeRateW,
            EstimatedRemaining = lhm.EstimatedRemaining,
            IsCharging = lhm.IsCharging
        };

        // 1. Direct Windows Kernel IOCTL (most authoritative for Design/Full/CycleCount)
        var raw = BatteryIoctlReader.ReadPrimaryBattery();
        if (raw is { Present: true })
        {
            bat.Present = true;
            if (!string.IsNullOrWhiteSpace(raw.DeviceName)) bat.Name = raw.DeviceName;
            if (!string.IsNullOrWhiteSpace(raw.Manufacturer)) bat.Manufacturer = raw.Manufacturer;
            if (!string.IsNullOrWhiteSpace(raw.Chemistry)) bat.Chemistry = raw.Chemistry;
            if (raw.DesignCapacityMwh.HasValue) bat.DesignCapacityMwh = raw.DesignCapacityMwh;
            if (raw.FullChargeCapacityMwh.HasValue) bat.FullChargeCapacityMwh = raw.FullChargeCapacityMwh;
            if (raw.RemainingCapacityMwh.HasValue) bat.RemainingCapacityMwh = raw.RemainingCapacityMwh;
            if (raw.CycleCount.HasValue) bat.CycleCount = raw.CycleCount;
            if (raw.VoltageV.HasValue) bat.VoltageV = raw.VoltageV;
            if (raw.RateW.HasValue) bat.ChargeDischargeRateW = raw.RateW;
            if (raw.ChargePercent.HasValue) bat.ChargePercent = raw.ChargePercent;
            if (raw.PowerStateKnown)
            {
                bat.IsCharging = raw.IsCharging;
                bat.IsPluggedIn = raw.IsPowerOnline;
                bat.AcStateKnown = true;
                bat.ChargeStateKnown = true;
            }
            if (bat.DesignCapacityMwh is > 0 && bat.FullChargeCapacityMwh is > 0)
                bat.ExplicitWearLevelPercent = null; // Prefer exact Design vs Full formula when available
        }

        // 2. Win32 GetSystemPowerStatus (always available for AC status, %, estimated time)
        if (OperatingSystem.IsWindows() && Win32Api.GetSystemPowerStatus(out var pwr))
        {
            bool hasBat = (pwr.BatteryFlag & 128) == 0 && pwr.BatteryFlag != 255;
            if (hasBat)
            {
                bat.Present = true;
                bat.ApplyWindowsPowerFlags(pwr.ACLineStatus,pwr.BatteryFlag);
                if (pwr.BatteryLifePercent <= 100 && !bat.ChargePercent.HasValue)
                    bat.ChargePercent = pwr.BatteryLifePercent;
                if (pwr.BatteryLifeTime > 0 && !bat.EstimatedRemaining.HasValue)
                    bat.EstimatedRemaining = TimeSpan.FromSeconds(pwr.BatteryLifeTime);
            }
        }

        // 3. WMI root\WMI fallback if Design/Full still missing (throttled every 30s)
        if (bat.Present && (!bat.DesignCapacityMwh.HasValue || !bat.FullChargeCapacityMwh.HasValue))
        {
            TrySupplementBatteryFromWmi(bat);
        }

        if (bat.Present)
        {
            bat.Status = bat.DescribePowerState(false);
        }
        else
        {
            bat.Status = "No Battery (Desktop PC)";
        }

        return bat;
    }

    private void TrySupplementBatteryFromWmi(BatteryInfo bat)
    {
        if (!OperatingSystem.IsWindows()) return;

        if ((DateTime.UtcNow - _lastWmiBatteryReadUtc).TotalSeconds >= 30.0)
        {
            _lastWmiBatteryReadUtc = DateTime.UtcNow;

            try
            {
                using var staticS = new ManagementObjectSearcher(@"\\.\root\WMI", "SELECT DesignedCapacity, DeviceName, ManufactureName FROM BatteryStaticData");
                using var results = staticS.Get();
                foreach (ManagementObject obj in results)
                {
                    using (obj)
                    {
                        double dc = Convert.ToDouble(obj["DesignedCapacity"] ?? 0);
                        if (dc > 0) _cachedWmiBatDesign = dc;
                        string? dn = obj["DeviceName"]?.ToString()?.Trim();
                        if (!string.IsNullOrWhiteSpace(dn)) _cachedWmiBatName = dn;
                        string? mn = obj["ManufactureName"]?.ToString()?.Trim();
                        if (!string.IsNullOrWhiteSpace(mn)) _cachedWmiBatMfg = mn;
                        break;
                    }
                }
            }
            catch { }

            try
            {
                using var fullS = new ManagementObjectSearcher(@"\\.\root\WMI", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity");
                using var results = fullS.Get();
                foreach (ManagementObject obj in results)
                {
                    using (obj)
                    {
                        double fc = Convert.ToDouble(obj["FullChargedCapacity"] ?? 0);
                        if (fc > 0) _cachedWmiBatFull = fc;
                        break;
                    }
                }
            }
            catch { }

            try
            {
                using var cycS = new ManagementObjectSearcher(@"\\.\root\WMI", "SELECT CycleCount FROM BatteryCycleCount");
                using var results = cycS.Get();
                foreach (ManagementObject obj in results)
                {
                    using (obj)
                    {
                        int cc = Convert.ToInt32(obj["CycleCount"] ?? 0);
                        if (cc > 0) _cachedWmiBatCycles = cc;
                        break;
                    }
                }
            }
            catch { }
        }

        if (_cachedWmiBatDesign.HasValue && !bat.DesignCapacityMwh.HasValue) bat.DesignCapacityMwh = _cachedWmiBatDesign;
        if (_cachedWmiBatFull.HasValue && !bat.FullChargeCapacityMwh.HasValue) bat.FullChargeCapacityMwh = _cachedWmiBatFull;
        if (_cachedWmiBatCycles.HasValue && !bat.CycleCount.HasValue) bat.CycleCount = _cachedWmiBatCycles;
        if (!string.IsNullOrWhiteSpace(_cachedWmiBatName) && string.IsNullOrWhiteSpace(bat.Name)) bat.Name = _cachedWmiBatName;
        if (!string.IsNullOrWhiteSpace(_cachedWmiBatMfg) && string.IsNullOrWhiteSpace(bat.Manufacturer)) bat.Manufacturer = _cachedWmiBatMfg;
    }

    private static void FillMemoryStatus(MemoryInfo mem)
    {
        if (!OperatingSystem.IsWindows()) return;
        var ms = new Win32Api.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Win32Api.MEMORYSTATUSEX>() };
        if (Win32Api.GlobalMemoryStatusEx(ref ms))
        {
            const double gb = 1024.0 * 1024.0 * 1024.0;
            mem.TotalGb = ms.ullTotalPhys / gb;
            mem.AvailableGb = ms.ullAvailPhys / gb;
            mem.UsedGb = Math.Max(0, mem.TotalGb - mem.AvailableGb);
            mem.LoadPercent = ms.dwMemoryLoad;
            mem.VirtualTotalGb = ms.ullTotalPageFile / gb;
            mem.VirtualUsedGb = Math.Max(0, (ms.ullTotalPageFile - ms.ullAvailPageFile) / gb);
        }
    }

    private float? ReadWin32CpuLoadFallback()
    {
        if (!OperatingSystem.IsWindows()) return null;
        if (!Win32Api.GetSystemTimes(out var idleFt, out var kernelFt, out var userFt))
            return null;

        ulong idle = idleFt.ToUInt64();
        ulong kernel = kernelFt.ToUInt64();
        ulong user = userFt.ToUInt64();

        if (!_hasPrevSysTimes)
        {
            _prevSysIdle = idle;
            _prevSysKernel = kernel;
            _prevSysUser = user;
            _hasPrevSysTimes = true;
            return null;
        }

        ulong idleDelta = idle - _prevSysIdle;
        ulong totalDelta = (kernel - _prevSysKernel) + (user - _prevSysUser);
        _prevSysIdle = idle;
        _prevSysKernel = kernel;
        _prevSysUser = user;

        if (totalDelta == 0) return 0f;
        double busy = (1.0 - (double)idleDelta / totalDelta) * 100.0;
        return (float)Math.Clamp(busy, 0.0, 100.0);
    }

    private float? ReadAcpiThermalFallback()
    {
        if (!OperatingSystem.IsWindows()) return null;
        if ((DateTime.UtcNow - _lastAcpiReadUtc).TotalSeconds < 2.0)
            return _cachedAcpiTempC;

        _lastAcpiReadUtc = DateTime.UtcNow;
        try
        {
            using var searcher = new ManagementObjectSearcher(@"\\.\root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
            using var results = searcher.Get();
            float? maxValid = null;
            foreach (ManagementObject obj in results)
            {
                using (obj)
                {
                    double raw = Convert.ToDouble(obj["CurrentTemperature"] ?? 0);
                    double celsius = (raw / 10.0) - 273.15;
                    if (celsius >= 15.0 && celsius <= 115.0)
                    {
                        float c = (float)celsius;
                        maxValid = maxValid.HasValue ? Math.Max(maxValid.Value, c) : c;
                    }
                }
            }
            _cachedAcpiTempC = maxValid;
        }
        catch
        {
            _cachedAcpiTempC = null;
            // ACPI thermal zone unavailable on some desktops
        }
        return _cachedAcpiTempC;
    }

    private sealed record DiskSmartObservation(string Name,string Serial,string Status,float? Temp,float? Life);
    private static string NormalizeIdentity(string value)=>value.Trim().ToUpperInvariant();
    private static bool ValidSerial(string value)
    {
        string normalized=NormalizeIdentity(value);
        return normalized.Length>=4&&normalized.Any(c=>c!='0')&&normalized is not ("UNKNOWN" or "NONE" or "DEFAULT STRING" or "TO BE FILLED BY O.E.M.");
    }

    private static List<DiskSmartObservation> ReadDiskObservations()
    {
        var observations=new List<DiskSmartObservation>();
        try
        {
            using var query=new ManagementObjectSearcher(@"\\.\root\Microsoft\Windows\Storage",
                "SELECT DeviceId, FriendlyName, Model, SerialNumber, HealthStatus FROM MSFT_PhysicalDisk");
            query.Options.Timeout=TimeSpan.FromSeconds(4);
            using var rows=query.Get();
            var identities=new List<(string Id,string Name,string Serial,string Status)>();
            foreach(ManagementObject d in rows)
            {
                using(d)
                {
                    string id=(d["DeviceId"]?.ToString()??"").Trim();
                    string name=(d["Model"]?.ToString()??d["FriendlyName"]?.ToString()??"").Trim();
                    string serial=(d["SerialNumber"]?.ToString()??"").Trim();
                    int status=d["HealthStatus"]==null?-1:Convert.ToInt32(d["HealthStatus"]);
                    if(id.Length>0)identities.Add((id,name,serial,status switch{0=>"Healthy",1=>"Warning",2=>"Unhealthy",_=>"Unknown"}));
                }
            }
            var counters=new Dictionary<string,(float? Temp,float? Life)>(StringComparer.OrdinalIgnoreCase);
            var ambiguous=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using var rel=new ManagementObjectSearcher(@"\\.\root\Microsoft\Windows\Storage","SELECT DeviceId, Temperature, Wear FROM MSFT_StorageReliabilityCounter");
                rel.Options.Timeout=TimeSpan.FromSeconds(4);
                using var results=rel.Get();
                foreach(ManagementObject item in results)
                {
                    using(item)
                    {
                        string id=(item["DeviceId"]?.ToString()??"").Trim();
                        if(id.Length==0)continue;
                        if(counters.ContainsKey(id)){ambiguous.Add(id);continue;}
                        float? temp=item["Temperature"]==null?null:Convert.ToSingle(item["Temperature"]);
                        float? wear=item["Wear"]==null?null:Convert.ToSingle(item["Wear"]);
                        counters[id]=(MaintenanceAdvisor.ValidTemperature(temp)?temp:null,MaintenanceAdvisor.ValidPercent(wear)?100-wear:null);
                    }
                }
            }
            catch{} // Status is independently available even where reliability counters are unsupported.
            foreach(var item in identities.Where(x=>identities.Count(y=>y.Id.Equals(x.Id,StringComparison.OrdinalIgnoreCase))==1))
            {
                (float? Temp,float? Life) data=!ambiguous.Contains(item.Id)&&counters.TryGetValue(item.Id,out var ct)?ct:(null,null);
                observations.Add(new(item.Name,item.Serial,item.Status,data.Item1,data.Item2));
            }
        }
        catch { observations.Clear(); }
        return observations;
    }

    private void SupplementDrivesFromWmiSmart(List<StorageDriveInfo> drives)
    {
        if(!OperatingSystem.IsWindows()||drives.Count==0)return;
        var now=DateTime.UtcNow;
        if(_diskSmartTask is {IsCompleted:true} completed)
        {
            _cachedWmiDiskSmart=completed.Status==TaskStatus.RanToCompletion?completed.Result:new();
            _diskSmartCachedUtc=_lastDiskSmartReadUtc;_diskSmartTask=null;
        }
        if(_diskSmartTask==null&&now-_lastDiskSmartReadUtc>=TimeSpan.FromSeconds(30))
        {
            _lastDiskSmartReadUtc=now;
            _diskSmartTask=Task.Run(ReadDiskObservations);
        }
        foreach(var drive in drives)
        {
            drive.HealthStatus="Unknown";drive.HealthStatusSource="";drive.HealthStatusObservedUtc=null;
            if(now-_diskSmartCachedUtc>TimeSpan.FromSeconds(90))continue;
            // Prefer exact unique serial. Exact model name is only a fallback when both sides are unique.
            var candidates=ValidSerial(drive.SerialNumber)
                ? _cachedWmiDiskSmart.Where(x=>ValidSerial(x.Serial)&&NormalizeIdentity(x.Serial)==NormalizeIdentity(drive.SerialNumber)).ToList()
                : new List<DiskSmartObservation>();
            if(candidates.Count==0&&drives.Count(d=>NormalizeIdentity(d.Name)==NormalizeIdentity(drive.Name))==1)
                candidates=_cachedWmiDiskSmart.Where(x=>NormalizeIdentity(x.Name)==NormalizeIdentity(drive.Name)&&
                    (!ValidSerial(drive.SerialNumber)||!ValidSerial(x.Serial)||NormalizeIdentity(x.Serial)==NormalizeIdentity(drive.SerialNumber))).ToList();
            if(candidates.Count!=1)continue;
            var observed=candidates[0];
            if(ValidSerial(observed.Serial)&&drives.Count(d=>ValidSerial(d.SerialNumber)&&NormalizeIdentity(d.SerialNumber)==NormalizeIdentity(observed.Serial))>1)continue;
            drive.HealthStatus=observed.Status;drive.HealthStatusSource="MSFT_PhysicalDisk";drive.HealthStatusObservedUtc=_diskSmartCachedUtc;
            drive.TempC??=observed.Temp;drive.RemainingLifePercent??=observed.Life;
        }
    }

    public static List<SmartDeepDriveInfo> ReadDeepSmartDetails()
    {
        var list = new List<SmartDeepDriveInfo>();
        if (!OperatingSystem.IsWindows()) return list;

        try
        {
            var idToName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (var diskSearcher = new ManagementObjectSearcher(@"\\.\root\Microsoft\Windows\Storage",
                "SELECT DeviceId, FriendlyName, Model FROM MSFT_PhysicalDisk"))
            using (var diskResults = diskSearcher.Get())
            {
                foreach (ManagementObject d in diskResults)
                {
                    using (d)
                    {
                        string id = (d["DeviceId"]?.ToString() ?? "").Trim();
                        string nm = (d["Model"]?.ToString() ?? d["FriendlyName"]?.ToString() ?? "").Trim();
                        if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(nm))
                            idToName[id] = nm;
                    }
                }
            }

            using var relSearcher = new ManagementObjectSearcher(@"\\.\root\Microsoft\Windows\Storage",
                "SELECT DeviceId, PowerOnHours, Temperature, Wear, ReadErrorsTotal, WriteErrorsTotal, ReadErrorsUncorrected FROM MSFT_StorageReliabilityCounter");
            using var relResults = relSearcher.Get();
            foreach (ManagementObject r in relResults)
            {
                using (r)
                {
                    string id = (r["DeviceId"]?.ToString() ?? "").Trim();
                    string name = idToName.TryGetValue(id, out string? n) ? n : $"Disk #{id}";
                    ulong? poh = r["PowerOnHours"] != null ? Convert.ToUInt64(r["PowerOnHours"]) : null;
                    int? temp = r["Temperature"] != null ? Convert.ToInt32(r["Temperature"]) : null;
                    if (temp is <= 0 or > 110) temp = null;
                    int? wear = r["Wear"] != null ? Convert.ToInt32(r["Wear"]) : null;
                    ulong? rErr = r["ReadErrorsTotal"] != null ? Convert.ToUInt64(r["ReadErrorsTotal"]) : null;
                    ulong? wErr = r["WriteErrorsTotal"] != null ? Convert.ToUInt64(r["WriteErrorsTotal"]) : null;
                    ulong? uncorr = r["ReadErrorsUncorrected"] != null ? Convert.ToUInt64(r["ReadErrorsUncorrected"]) : null;
                    list.Add(new SmartDeepDriveInfo(name, poh, temp, wear, rErr, wErr, uncorr));
                }
            }
        }
        catch { }
        return list;
    }

    private static List<GpuInfo> MergeGpus(List<GpuInfo> live, List<GpuInfo> wmi)
    {
        var result = new List<GpuInfo>();
        var usedWmi = new HashSet<int>();

        foreach (var g in live)
        {
            for (int i = 0; i < wmi.Count; i++)
            {
                if (usedWmi.Contains(i)) continue;
                if (NamesLooselyMatch(g.Name, wmi[i].Name))
                {
                    g.DriverVersion = wmi[i].DriverVersion;
                    g.Resolution = wmi[i].Resolution;
                    g.VramTotalMb ??= wmi[i].VramTotalMb;
                    usedWmi.Add(i);
                    break;
                }
            }
            result.Add(g);
        }

        for (int i = 0; i < wmi.Count; i++)
        {
            if (!usedWmi.Contains(i))
            {
                var w = wmi[i];
                result.Add(new GpuInfo
                {
                    Name = w.Name,
                    Vendor = w.Vendor,
                    DriverVersion = w.DriverVersion,
                    Resolution = w.Resolution,
                    VramTotalMb = w.VramTotalMb
                });
            }
        }
        return result;
    }

    private static List<StorageDriveInfo> MergeDrives(List<StorageDriveInfo> live, List<StorageDriveInfo> wmi)
    {
        var result = new List<StorageDriveInfo>();
        var usedWmi = new HashSet<int>();

        foreach (var d in live)
        {
            for (int i = 0; i < wmi.Count; i++)
            {
                if (usedWmi.Contains(i)) continue;
                if (string.Equals(d.Name.Trim(),wmi[i].Name.Trim(),StringComparison.OrdinalIgnoreCase) &&
                    live.Count(x=>string.Equals(x.Name.Trim(),d.Name.Trim(),StringComparison.OrdinalIgnoreCase))==1 &&
                    wmi.Count(x=>string.Equals(x.Name.Trim(),d.Name.Trim(),StringComparison.OrdinalIgnoreCase))==1)
                {
                    d.MediaType = wmi[i].MediaType;
                    d.InterfaceType = wmi[i].InterfaceType;
                    d.VerifiedBusType=wmi[i].VerifiedBusType;
                    d.Firmware = wmi[i].Firmware;
                    d.SerialNumber = wmi[i].SerialNumber;
                    d.SizeGb = wmi[i].SizeGb;
                    d.HealthStatus = "Unknown";
                    usedWmi.Add(i);
                    break;
                }
            }
            result.Add(d);
        }

        for (int i = 0; i < wmi.Count; i++)
        {
            if (!usedWmi.Contains(i))
            {
                var w = wmi[i];
                result.Add(new StorageDriveInfo
                {
                    Name = w.Name,
                    MediaType = w.MediaType,
                    InterfaceType = w.InterfaceType,
                    VerifiedBusType=w.VerifiedBusType,
                    Firmware = w.Firmware,
                    SerialNumber = w.SerialNumber,
                    SizeGb = w.SizeGb,
                    HealthStatus = "Unknown"
                });
            }
        }
        return result;
    }

    private static List<DiskPartitionInfo> ReadLogicalPartitions()
    {
        var list = new List<DiskPartitionInfo>();
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                if (d.DriveType is not (DriveType.Fixed or DriveType.Removable) || !d.IsReady) continue;
                const double gb = 1024.0 * 1024.0 * 1024.0;
                list.Add(new DiskPartitionInfo
                {
                    DriveLetter = d.Name.TrimEnd('\\'),
                    Label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? "Local Disk" : d.VolumeLabel,
                    FileSystem = d.DriveFormat,
                    TotalGb = d.TotalSize / gb,
                    FreeGb = d.AvailableFreeSpace / gb
                });
            }
        }
        catch { }
        return list;
    }

    public string GenerateTextReport(HardwareSnapshot snap, AppSettings settings)
    {
        bool vi = settings.IsVietnamese;
        string L(string viet, string english) => vi ? viet : english;
        string Temp(float? v) => FormattingHelper.FormatTemp(v, settings.UseFahrenheit);
        string Num(float? v, string format = "0.##") => TelemetryValues.Finite(v)?.ToString(format) ?? "--";
        string NumD(double? v, string format = "0.##") => TelemetryValues.Finite(v)?.ToString(format) ?? "--";
        string SensorValue(float? v, string unit) => unit == "°C" ? Temp(v) :
            TelemetryValues.Finite(v).HasValue ? $"{Num(v)} {unit}".Trim() : "--";
        var sb = new StringBuilder();
        sb.AppendLine("============================================================");
        sb.AppendLine("  SysPulse Monitor · " + L("Báo cáo phần cứng và cảm biến", "Hardware and sensor report"));
        sb.AppendLine($"  {L("Thời điểm tạo","Generated")}: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"  {L("Thời điểm đo","Sample")}: {(snap.Timestamp == DateTime.MinValue ? L("Chưa có dữ liệu","Not yet available") : snap.Timestamp.ToString("yyyy-MM-dd HH:mm:ss"))}");
        if (!SensorBridgeProtocol.IsFreshSample(snap.Timestamp, DateTime.UtcNow))
            sb.AppendLine(L("  Lưu ý: Dữ liệu cảm biến có thể đã cũ, không phải số đo hiện tại.", "  Note: sensor data may be stale; this is not a current reading."));
        sb.AppendLine($"  {L("Máy tính","Machine")}: {snap.Motherboard.ComputerName} | {L("Ứng dụng có quyền quản trị","Elevated UI")}: {FormattingHelper.YesNo(snap.IsAdministrator,vi)} | {L("Tiến trình cảm biến riêng","Sensor worker active")}: {FormattingHelper.YesNo(snap.SensorWorkerActive,vi)}");
        sb.AppendLine("============================================================");
        sb.AppendLine();
        sb.AppendLine("[CPU]");
        sb.AppendLine($"  {L("Tên bộ xử lý","Processor")}: {snap.Cpu.Name}");
        sb.AppendLine($"  {L("Số nhân / luồng","Cores / threads")}: {(snap.Cpu.PhysicalCores > 0 && snap.Cpu.LogicalProcessors > 0 ? $"{snap.Cpu.PhysicalCores} / {snap.Cpu.LogicalProcessors}" : "--")} | {L("Đế cắm","Socket")}: {snap.Cpu.Socket}");
        sb.AppendLine($"  {L("Nhiệt độ / tải","Temperature / load")}: {Temp(snap.Cpu.PackageTempC)} | {FormattingHelper.FormatPercent(snap.Cpu.TotalLoadPercent)}");
        sb.AppendLine($"  {L("Quạt","Fan telemetry")}: {snap.DescribeFanTelemetry(vi)}");
        sb.AppendLine($"  {L("Nguồn nhiệt độ CPU","CPU temperature source")}: {snap.Cpu.TemperatureSource} | {L("Đã cài PawnIO","PawnIO installed")}: {FormattingHelper.YesNo(snap.Cpu.PawnIoInstalled,vi)} | {L("Vùng nhiệt ACPI (không phải CPU)","ACPI zone (not CPU)")}: {Temp(snap.Cpu.AcpiThermalZoneTempC)}");
        sb.AppendLine($"  {L("Xung nhịp / công suất","Clock / power")}: {FormattingHelper.FormatClock(snap.Cpu.CurrentClockMhz)} | {(TelemetryValues.Finite(snap.Cpu.PackagePowerW).HasValue ? $"{Num(snap.Cpu.PackagePowerW, "0.0")} W" : "--")}");
        sb.AppendLine();
        sb.AppendLine(L("[BO MẠCH CHỦ VÀ HỆ ĐIỀU HÀNH]","[MOTHERBOARD & OS]"));
        sb.AppendLine($"  {L("Bo mạch chủ","Board")}: {snap.Motherboard.Manufacturer} {snap.Motherboard.Product} ({snap.Motherboard.Version})");
        sb.AppendLine($"  BIOS: {snap.Motherboard.BiosVendor} {snap.Motherboard.BiosVersion} ({snap.Motherboard.BiosDate})");
        sb.AppendLine($"  {L("Hệ điều hành","OS")}: {snap.Motherboard.OsName} {snap.Motherboard.OsVersion}");
        sb.AppendLine();
        sb.AppendLine(L("[BỘ NHỚ RAM]","[MEMORY]"));
        sb.AppendLine($"  {L("Đã dùng / tổng","Used / total")}: {(snap.Memory.TotalGb > 0 ? $"{NumD(snap.Memory.UsedGb,"0.00")} / {NumD(snap.Memory.TotalGb,"0.00")} GB ({FormattingHelper.FormatPercent(snap.Memory.LoadPercent)})" : "--")}");
        foreach (var m in snap.Memory.Modules)
            sb.AppendLine($"  - {m.Slot}: {m.CapacityGb:0.#} GB {FormattingHelper.HardwareTypeLabel(m.MemoryType,vi)} @ {(m.SpeedMhz>0?m.SpeedMhz.ToString()+" MHz":"--")} ({m.Manufacturer} {m.PartNumber})");
        sb.AppendLine();
        sb.AppendLine("[GPU]");
        foreach (var g in snap.Gpus)
            sb.AppendLine($"  - {g.Name} | {L("Nhiệt độ","Temperature")}: {Temp(g.CoreTempC)} | {L("Tải","Load")}: {FormattingHelper.FormatPercent(g.CoreLoadPercent)} | {L("Trình điều khiển","Driver")}: {g.DriverVersion}");
        sb.AppendLine();
        sb.AppendLine(L("[Ổ CỨNG (HDD / SSD / NVMe)]","[STORAGE (HDD / SSD / NVMe)]"));
        foreach (var d in snap.Drives)
            sb.AppendLine($"  - {d.Name} [{FormattingHelper.HardwareTypeLabel(d.MediaType,vi)}] | {d.SizeGb:0.#} GB | {L("Nhiệt độ","Temperature")}: {Temp(d.TempC)} | {L("Tuổi thọ còn lại","Remaining life")}: {FormattingHelper.FormatPercent(d.RemainingLifePercent)} | {L("Tình trạng","Health")}: {FormattingHelper.DriveHealthLabel(d.HealthStatus,vi)}");
        sb.AppendLine();
        sb.AppendLine(L("[PIN]","[BATTERY]"));
        if (snap.Battery.Present)
        {
            sb.AppendLine($"  {L("Tên và hãng pin","Battery name and vendor")}: {snap.Battery.Manufacturer} {snap.Battery.Name} ({snap.Battery.Chemistry})");
            sb.AppendLine($"  {L("Mức pin","Charge")}: {FormattingHelper.FormatPercent(snap.Battery.ChargePercent)} ({snap.Battery.DescribePowerState(vi)})");
            sb.AppendLine($"  {L("Dung lượng thiết kế","Design capacity")}: {NumD(snap.Battery.DesignCapacityMwh,"0")} mWh");
            sb.AppendLine($"  {L("Dung lượng sạc đầy","Full charge capacity")}: {NumD(snap.Battery.FullChargeCapacityMwh,"0")} mWh");
            sb.AppendLine($"  {L("Độ chai pin","Wear level")}: {FormattingHelper.FormatPercent(snap.Battery.WearLevelPercent)} ({L("Sức khỏe","Health")}: {FormattingHelper.FormatPercent(snap.Battery.HealthPercent)})");
            sb.AppendLine($"  {L("Số chu kỳ sạc","Cycle count")}: {snap.Battery.CycleCount?.ToString() ?? "--"}");
        }
        else sb.AppendLine("  " + L("Không phát hiện pin.","No battery detected."));
        sb.AppendLine();
        sb.AppendLine(L("[TẤT CẢ CẢM BIẾN]","[ALL SENSORS]"));
        foreach (var sensor in snap.AllSensors)
            sb.AppendLine($"  [{sensor.HardwareName}] {FormattingHelper.SensorTypeLabel(sensor.SensorType,vi),-12} {FormattingHelper.SensorNameLabel(sensor.Name,vi),-32} {L("Hiện tại","Current")}: {SensorValue(sensor.Value,sensor.Unit)} | {L("Nhỏ nhất","Min")}: {SensorValue(sensor.Min,sensor.Unit)} | {L("Lớn nhất","Max")}: {SensorValue(sensor.Max,sensor.Unit)}");
        return sb.ToString();
    }

    public string GenerateJsonReport(HardwareSnapshot snap) =>
        TelemetryValues.SerializeReport(snap);

    private static bool TryExtractCoreIndex(string sensorName, out int index)
    {
        var m = Regex.Match(sensorName, @"Core\s*#?(\d+)", RegexOptions.IgnoreCase);
        if (m.Success && int.TryParse(m.Groups[1].Value, out index))
            return true;
        index = -1;
        return false;
    }

    private static CpuCoreReading GetOrAddCore(Dictionary<int, CpuCoreReading> map, int idx, string name)
    {
        if (!map.TryGetValue(idx, out var cr))
        {
            string prefix = name.Contains("E-Core", StringComparison.OrdinalIgnoreCase)
                ? "E-Core"
                : name.Contains("P-Core", StringComparison.OrdinalIgnoreCase)
                    ? "P-Core"
                    : "Core";
            cr = new CpuCoreReading { Index = idx, Label = $"{prefix} #{idx}" };
            map[idx] = cr;
        }
        return cr;
    }

    private static bool NamesLooselyMatch(string a, string b)
    {
        string na = Regex.Replace(a ?? "", @"[^a-zA-Z0-9]", "").ToLowerInvariant();
        string nb = Regex.Replace(b ?? "", @"[^a-zA-Z0-9]", "").ToLowerInvariant();
        if (na.Length < 4 || nb.Length < 4) return false;
        return na.Contains(nb) || nb.Contains(na);
    }

    private static string InferMediaType(string model, string iface)
    {
        string m = (model + " " + iface).ToUpperInvariant();
        if (m.Contains("NVME") || m.Contains("PCIE")) return "NVMe SSD";
        if (m.Contains("SSD") || m.Contains("SOLID") || m.Contains("EVO") || m.Contains("PRO") && m.Contains("SAMSUNG") || m.Contains("SN5") || m.Contains("SN7") || m.Contains("SN8"))
            return "SSD";
        return "HDD / Disk";
    }

    private static string DecodeDdrType(int code) => code switch
    {
        20 => "DDR",
        21 => "DDR2",
        24 => "DDR3",
        26 => "DDR4",
        27 => "LPDDR",
        28 => "LPDDR2",
        29 => "LPDDR3",
        30 => "LPDDR4",
        34 => "DDR5",
        35 => "LPDDR5",
        _ => "RAM"
    };

    private static string DecodeRamFormFactor(int code) => code switch
    {
        8 => "DIMM",
        12 => "SO-DIMM",
        13 => "Row of Chips",
        _ => "DIMM"
    };

    private static string DecodeCpuArchitecture(object? val) => Convert.ToInt32(val ?? 9) switch
    {
        0 => "x86",
        5 => "ARM",
        9 => "x64 (AMD64)",
        12 => "ARM64",
        _ => "x64"
    };

    private static string FormatCacheKb(object? kbObj)
    {
        if (kbObj == null) return "--";
        long kb = Convert.ToInt64(kbObj);
        if (kb <= 0) return "--";
        return kb >= 1024 ? $"{kb / 1024.0:0.#} MB" : $"{kb} KB";
    }

    private static string GetUnit(SensorType type) => type switch
    {
        SensorType.Temperature => "°C",
        SensorType.Load or SensorType.Control or SensorType.Level => "%",
        SensorType.Clock => "MHz",
        SensorType.Voltage => "V",
        SensorType.Current => "A",
        SensorType.Power => "W",
        SensorType.Fan => "RPM",
        SensorType.Data => "GB",
        SensorType.SmallData => "MB",
        SensorType.Throughput => "B/s",
        SensorType.Energy => "mWh",
        SensorType.TimeSpan => "s",
        _ => ""
    };

    private static void PushHistory(Queue<float> q, float value)
    {
        if (q.Count >= HistoryCapacity) q.Dequeue();
        q.Enqueue(value);
    }

    private static CpuInfo CloneCpu(CpuInfo s) => new()
    {
        Name = s.Name,
        Manufacturer = s.Manufacturer,
        Socket = s.Socket,
        Architecture = s.Architecture,
        Description = s.Description,
        PhysicalCores = s.PhysicalCores,
        LogicalProcessors = s.LogicalProcessors,
        BaseClockMhz = s.BaseClockMhz,
        MaxClockMhz = s.MaxClockMhz,
        L2Cache = s.L2Cache,
        L3Cache = s.L3Cache,
        VirtualizationEnabled = s.VirtualizationEnabled
    };

    private static MotherboardInfo CloneBoard(MotherboardInfo s) => new()
    {
        SystemManufacturer = s.SystemManufacturer,
        SystemModel = s.SystemModel,
        Manufacturer = s.Manufacturer,
        Product = s.Product,
        Version = s.Version,
        SerialNumber = s.SerialNumber,
        BiosVendor = s.BiosVendor,
        BiosVersion = s.BiosVersion,
        BiosDate = s.BiosDate,
        OsName = s.OsName,
        OsVersion = s.OsVersion,
        ComputerName = s.ComputerName
    };

    private static bool CheckIsAdministrator()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        lock (_syncLock)
        {
            if (_disposed) return;
            _disposed = true;
            try { _computer.Close(); } catch { }
        }
    }

    private sealed class UpdateVisitor : IVisitor
    {
        public void VisitComputer(IComputer computer) => computer.Traverse(this);
        public void VisitHardware(IHardware hardware)
        {
            try { hardware.Update(); } catch { }
            foreach (IHardware sub in hardware.SubHardware)
            {
                try { sub.Accept(this); } catch { }
            }
        }
        public void VisitSensor(ISensor sensor) { }
        public void VisitParameter(IParameter parameter) { }
    }
}
