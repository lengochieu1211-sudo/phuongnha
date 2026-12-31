using System.Runtime.InteropServices;
using System.Text;

namespace SysPulseMonitor.Native;

public sealed class RawBatteryData
{
    public bool Present { get; set; }
    public string DeviceName { get; set; } = "";
    public string Manufacturer { get; set; } = "";
    public string Chemistry { get; set; } = "";
    public double? DesignCapacityMwh { get; set; }
    public double? FullChargeCapacityMwh { get; set; }
    public double? RemainingCapacityMwh { get; set; }
    public int? CycleCount { get; set; }
    public float? VoltageV { get; set; }
    public float? RateW { get; set; }
    public bool IsCharging { get; set; }
    public bool PowerStateKnown { get; set; }
    public bool IsDischarging { get; set; }
    public bool IsPowerOnline { get; set; }
    public float? ChargePercent { get; set; }
}

/// <summary>
/// Direct Windows Kernel IOCTL battery query (same underlying API as powercfg /batteryreport).
/// Reliably reads DesignedCapacity, FullChargedCapacity, CycleCount, Chemistry, Voltage, and Rate
/// even when WMI or third-party sensor layers omit battery wear data.
/// </summary>
internal static class BatteryIoctlReader
{
    private static readonly Guid GUID_DEVCLASS_BATTERY = new(0x72631e54, 0x78A4, 0x11d0, 0xbc, 0xf7, 0x00, 0xaa, 0x00, 0xb7, 0xb3, 0x2a);

    private const uint DIGCF_PRESENT = 0x00000002;
    private const uint DIGCF_DEVICEINTERFACE = 0x00000010;
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;

    private const uint IOCTL_BATTERY_QUERY_TAG = 0x294040;
    private const uint IOCTL_BATTERY_QUERY_INFORMATION = 0x294044;
    private const uint IOCTL_BATTERY_QUERY_STATUS = 0x29404C;

    private const uint BATTERY_POWER_ON_LINE = 0x00000001;
    private const uint BATTERY_DISCHARGING = 0x00000002;
    private const uint BATTERY_CHARGING = 0x00000004;
    private const uint BATTERY_CAPACITY_RELATIVE = 0x40000000;

    private enum BATTERY_QUERY_INFORMATION_LEVEL
    {
        BatteryInformation = 0,
        BatteryGranularityInformation = 1,
        BatteryTemperature = 2,
        BatteryEstimatedTime = 3,
        BatteryDeviceName = 4,
        BatteryManufactureDate = 5,
        BatteryManufactureName = 6,
        BatteryUniqueID = 7,
        BatterySerialNumber = 8
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public uint cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BATTERY_QUERY_INFORMATION
    {
        public uint BatteryTag;
        public BATTERY_QUERY_INFORMATION_LEVEL InformationLevel;
        public uint AtRate;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BATTERY_INFORMATION
    {
        public uint Capabilities;
        public byte Technology;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 3)]
        public byte[] Reserved;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public byte[] Chemistry;
        public uint DesignedCapacity;
        public uint FullChargedCapacity;
        public uint DefaultAlert1;
        public uint DefaultAlert2;
        public uint CriticalBias;
        public uint CycleCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BATTERY_WAIT_STATUS
    {
        public uint BatteryTag;
        public uint Timeout;
        public uint PowerState;
        public uint LowCapacity;
        public uint HighCapacity;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BATTERY_STATUS
    {
        public uint PowerState;
        public uint Capacity;
        public uint Voltage;
        public int Rate;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData, IntPtr deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize, out uint requiredSize, IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr CreateFile(string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(IntPtr hDevice, uint dwIoControlCode, IntPtr lpInBuffer, uint nInBufferSize, IntPtr lpOutBuffer, uint nOutBufferSize, out uint lpBytesReturned, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    public static RawBatteryData? ReadPrimaryBattery()
    {
        if (!OperatingSystem.IsWindows()) return null;

        Guid guid = GUID_DEVCLASS_BATTERY;
        IntPtr hdev = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (hdev == IntPtr.Zero || hdev == new IntPtr(-1))
            return null;

        try
        {
            double totalDesign = 0;
            double totalFull = 0;
            double totalRemain = 0;
            double totalRateW = 0;
            bool hasRate = false;
            int? maxCycles = null;
            float? voltageV = null;
            bool anyFound = false;
            bool anyStatus = false;
            bool anyCharging = false;
            bool anyDischarging = false;
            bool anyOnline = false;
            string deviceName = "";
            string manufacturer = "";
            string chemistry = "";

            for (uint index = 0; index < 8; index++)
            {
                var did = new SP_DEVICE_INTERFACE_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                if (!SetupDiEnumDeviceInterfaces(hdev, IntPtr.Zero, ref guid, index, ref did))
                    break;

                SetupDiGetDeviceInterfaceDetail(hdev, ref did, IntPtr.Zero, 0, out uint reqSize, IntPtr.Zero);
                if (reqSize == 0) continue;

                IntPtr detailBuf = Marshal.AllocHGlobal((int)reqSize);
                try
                {
                    // cbSize of SP_DEVICE_INTERFACE_DETAIL_DATA is 8 on 64-bit, 6 on 32-bit Unicode
                    Marshal.WriteInt32(detailBuf, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetail(hdev, ref did, detailBuf, reqSize, out _, IntPtr.Zero))
                        continue;

                    string? devicePath = Marshal.PtrToStringAuto(detailBuf + 4);
                    if (string.IsNullOrWhiteSpace(devicePath)) continue;

                    // Prefer GENERIC_READ (works reliably as standard user / asInvoker for query IOCTLs)
                    IntPtr hBattery = CreateFile(devicePath, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, IntPtr.Zero);
                    if (hBattery == IntPtr.Zero || hBattery == new IntPtr(-1))
                        hBattery = CreateFile(devicePath, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, IntPtr.Zero);
                    if (hBattery == IntPtr.Zero || hBattery == new IntPtr(-1))
                        continue;

                    try
                    {
                        uint timeout = 0;
                        uint tag = 0;
                        IntPtr pTimeout = Marshal.AllocHGlobal(sizeof(uint));
                        IntPtr pTag = Marshal.AllocHGlobal(sizeof(uint));
                        try
                        {
                            Marshal.WriteInt32(pTimeout, (int)timeout);
                            if (!DeviceIoControl(hBattery, IOCTL_BATTERY_QUERY_TAG, pTimeout, sizeof(uint), pTag, sizeof(uint), out _, IntPtr.Zero))
                                continue;
                            tag = (uint)Marshal.ReadInt32(pTag);
                        }
                        finally
                        {
                            Marshal.FreeHGlobal(pTimeout);
                            Marshal.FreeHGlobal(pTag);
                        }

                        if (tag == 0) continue;

                        bool isRelativeCapacity = false;
                        if (QueryBatteryInfo(hBattery, tag, out var bInfo))
                        {
                            anyFound = true;
                            isRelativeCapacity = (bInfo.Capabilities & BATTERY_CAPACITY_RELATIVE) != 0;
                            if (!isRelativeCapacity)
                            {
                                if (bInfo.DesignedCapacity > 0 && bInfo.DesignedCapacity != 0xFFFFFFFF)
                                    totalDesign += bInfo.DesignedCapacity;
                                if (bInfo.FullChargedCapacity > 0 && bInfo.FullChargedCapacity != 0xFFFFFFFF)
                                    totalFull += bInfo.FullChargedCapacity;
                            }

                            if (bInfo.CycleCount > 0 && bInfo.CycleCount < 100000)
                                maxCycles = Math.Max(maxCycles ?? 0, (int)bInfo.CycleCount);

                            if (string.IsNullOrEmpty(chemistry) && bInfo.Chemistry is { Length: 4 })
                                chemistry = Encoding.ASCII.GetString(bInfo.Chemistry).Trim('\0', ' ');
                        }

                        if (string.IsNullOrEmpty(deviceName))
                            deviceName = QueryBatteryString(hBattery, tag, BATTERY_QUERY_INFORMATION_LEVEL.BatteryDeviceName);
                        if (string.IsNullOrEmpty(manufacturer))
                            manufacturer = QueryBatteryString(hBattery, tag, BATTERY_QUERY_INFORMATION_LEVEL.BatteryManufactureName);

                        if (QueryBatteryStatus(hBattery, tag, out var bStatus))
                        {
                            anyStatus = true;
                            anyFound = true;
                            bool charging = (bStatus.PowerState & BATTERY_CHARGING) != 0;
                            bool discharging = (bStatus.PowerState & BATTERY_DISCHARGING) != 0;
                            if (charging) anyCharging = true;
                            if (discharging) anyDischarging = true;
                            if ((bStatus.PowerState & BATTERY_POWER_ON_LINE) != 0) anyOnline = true;

                            if (!isRelativeCapacity && bStatus.Capacity != 0xFFFFFFFF)
                                totalRemain += bStatus.Capacity;
                            if (bStatus.Voltage > 0 && bStatus.Voltage != 0xFFFFFFFF)
                                voltageV = bStatus.Voltage / 1000f;
                            if (bStatus.Rate != unchecked((int)0x80000000) && Math.Abs(bStatus.Rate) < 500000)
                            {
                                double w = bStatus.Rate / 1000.0;
                                // Normalize OEM sign differences: negative when discharging, positive when charging
                                if (discharging && !charging) w = -Math.Abs(w);
                                else if (charging && !discharging) w = Math.Abs(w);
                                totalRateW += w;
                                hasRate = true;
                            }
                        }
                    }
                    finally
                    {
                        CloseHandle(hBattery);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(detailBuf);
                }
            }

            if (!anyFound) return null;

            float? chargePct = totalFull > 0 && totalRemain >= 0
                ? (float)Math.Clamp((totalRemain / totalFull) * 100.0, 0.0, 100.0)
                : null;

            return new RawBatteryData
            {
                Present = true,
                DeviceName = deviceName,
                Manufacturer = manufacturer,
                Chemistry = chemistry,
                DesignCapacityMwh = totalDesign > 0 ? totalDesign : null,
                FullChargeCapacityMwh = totalFull > 0 ? totalFull : null,
                RemainingCapacityMwh = totalRemain > 0 ? totalRemain : null,
                CycleCount = maxCycles,
                VoltageV = voltageV,
                RateW = hasRate ? (float)totalRateW : null,
                IsCharging = anyCharging,
                PowerStateKnown = anyStatus,
                IsDischarging = anyDischarging,
                IsPowerOnline = anyOnline,
                ChargePercent = chargePct
            };
        }
        catch
        {
            return null;
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(hdev);
        }
    }

    private static bool QueryBatteryInfo(IntPtr hBattery, uint tag, out BATTERY_INFORMATION info)
    {
        info = default;
        var query = new BATTERY_QUERY_INFORMATION
        {
            BatteryTag = tag,
            InformationLevel = BATTERY_QUERY_INFORMATION_LEVEL.BatteryInformation
        };
        int inSize = Marshal.SizeOf<BATTERY_QUERY_INFORMATION>();
        int outSize = Marshal.SizeOf<BATTERY_INFORMATION>();
        IntPtr pIn = Marshal.AllocHGlobal(inSize);
        IntPtr pOut = Marshal.AllocHGlobal(outSize);
        try
        {
            Marshal.StructureToPtr(query, pIn, false);
            if (!DeviceIoControl(hBattery, IOCTL_BATTERY_QUERY_INFORMATION, pIn, (uint)inSize, pOut, (uint)outSize, out _, IntPtr.Zero))
                return false;
            info = Marshal.PtrToStructure<BATTERY_INFORMATION>(pOut);
            return true;
        }
        finally
        {
            Marshal.FreeHGlobal(pIn);
            Marshal.FreeHGlobal(pOut);
        }
    }

    private static bool QueryBatteryStatus(IntPtr hBattery, uint tag, out BATTERY_STATUS status)
    {
        status = default;
        var wait = new BATTERY_WAIT_STATUS { BatteryTag = tag };
        int inSize = Marshal.SizeOf<BATTERY_WAIT_STATUS>();
        int outSize = Marshal.SizeOf<BATTERY_STATUS>();
        IntPtr pIn = Marshal.AllocHGlobal(inSize);
        IntPtr pOut = Marshal.AllocHGlobal(outSize);
        try
        {
            Marshal.StructureToPtr(wait, pIn, false);
            if (!DeviceIoControl(hBattery, IOCTL_BATTERY_QUERY_STATUS, pIn, (uint)inSize, pOut, (uint)outSize, out _, IntPtr.Zero))
                return false;
            status = Marshal.PtrToStructure<BATTERY_STATUS>(pOut);
            return true;
        }
        finally
        {
            Marshal.FreeHGlobal(pIn);
            Marshal.FreeHGlobal(pOut);
        }
    }

    private static string QueryBatteryString(IntPtr hBattery, uint tag, BATTERY_QUERY_INFORMATION_LEVEL level)
    {
        var query = new BATTERY_QUERY_INFORMATION { BatteryTag = tag, InformationLevel = level };
        int inSize = Marshal.SizeOf<BATTERY_QUERY_INFORMATION>();
        const int outSize = 512;
        IntPtr pIn = Marshal.AllocHGlobal(inSize);
        IntPtr pOut = Marshal.AllocHGlobal(outSize);
        try
        {
            Marshal.StructureToPtr(query, pIn, false);
            if (!DeviceIoControl(hBattery, IOCTL_BATTERY_QUERY_INFORMATION, pIn, (uint)inSize, pOut, outSize, out uint bytesRet, IntPtr.Zero) || bytesRet == 0)
                return "";
            int maxChars = Math.Min((int)(bytesRet / 2), outSize / 2);
            if (maxChars <= 0) return "";
            string raw = Marshal.PtrToStringUni(pOut, maxChars) ?? "";
            int nul = raw.IndexOf('\0');
            return (nul >= 0 ? raw[..nul] : raw).Trim();
        }
        finally
        {
            Marshal.FreeHGlobal(pIn);
            Marshal.FreeHGlobal(pOut);
        }
    }
}
