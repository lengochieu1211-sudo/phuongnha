using System.Management;
namespace SysPulseMonitor.Services;

// Independent read-only WMI inventory, intentionally excludes USB/removable storage and non-PCI display adapters.
internal static class HardwareIdentityProbe
{
    private static string S(ManagementObject r,string field)=>(r[field]?.ToString()??"").Trim();
    private static long Size(ManagementObject r,string field)=>r[field]==null?0:Convert.ToInt64(r[field]);
    internal static HardwareInventoryScan Read()
    {
        var scan=new HardwareInventoryScan();
        void Kind(string kind,string scope,string query,Func<ManagementObject,HardwareIdentity?> map)
        {
            var batch=new List<HardwareIdentity>();
            try
            {
                using var search=new ManagementObjectSearcher(scope,query);
                search.Options.Timeout=TimeSpan.FromSeconds(5);
                using var rows=search.Get();
                foreach(ManagementObject r in rows)using(r)
                {
                    var item=map(r);
                    if(item!=null)batch.Add(item);
                    if(batch.Count>128)throw new InvalidDataException("Inventory limit");
                }
                // An empty category is unverified, not evidence that every device was removed.
                if(batch.Count==0)return;
                scan.Items.AddRange(batch);scan.CompleteKinds.Add(kind);
            }
            catch { /* incomplete category withheld */ }
        }
        Kind("CPU",@"\\.\root\cimv2","SELECT Name,Manufacturer,SocketDesignation FROM Win32_Processor",r=>
        {
            string model=S(r,"Name");if(model.Length==0)throw new InvalidDataException();
            return new("CPU",S(r,"SocketDesignation"),model,S(r,"Manufacturer"),0,"");
        });
        Kind("Board",@"\\.\root\cimv2","SELECT Manufacturer,Product,SerialNumber FROM Win32_BaseBoard",r=>
        {
            string model=S(r,"Product");if(model.Length==0)throw new InvalidDataException();
            return new("Board","Board",model,S(r,"Manufacturer"),0,HardwareIdentity.DigestSerial(S(r,"SerialNumber")));
        });
        Kind("RAM",@"\\.\root\cimv2","SELECT DeviceLocator,BankLabel,Manufacturer,PartNumber,Capacity,SerialNumber FROM Win32_PhysicalMemory",r=>
        {
            long bytes=Size(r,"Capacity");if(bytes<=0)throw new InvalidDataException();
            string slot=S(r,"DeviceLocator");if(slot.Length==0)slot=S(r,"BankLabel");
            return new("RAM",slot,S(r,"PartNumber"),S(r,"Manufacturer"),bytes,HardwareIdentity.DigestSerial(S(r,"SerialNumber")));
        });
        Kind("GPU",@"\\.\root\cimv2","SELECT Name,AdapterCompatibility,PNPDeviceID FROM Win32_VideoController",r=>
        {
            string pnp=S(r,"PNPDeviceID");if(!pnp.StartsWith("PCI\\VEN_",StringComparison.OrdinalIgnoreCase))return null;
            string model=S(r,"Name");if(model.Length==0)throw new InvalidDataException();
            // Windows may enumerate eGPU/docked PCI devices; advise confirming physical changes rather than claim theft.
            return new("GPU","",model,S(r,"AdapterCompatibility"),0,"");
        });
        Kind("Storage",@"\\.\root\Microsoft\Windows\Storage","SELECT Model,FriendlyName,SerialNumber,Size,BusType FROM MSFT_PhysicalDisk",r=>
        {
            int bus=r["BusType"]==null?0:Convert.ToInt32(r["BusType"]);
            if(bus is 7 or 12 or 13 or 15 or 16)return null; // USB, SD, MMC, file-backed, Storage Spaces not monitored by default
            if(bus is not(10 or 11 or 17))throw new InvalidDataException("Unknown/internal ambiguous bus");
            long size=Size(r,"Size");string model=S(r,"Model");if(model.Length==0)model=S(r,"FriendlyName");
            if(size<=0||model.Length==0)throw new InvalidDataException();
            return new("Storage","",model,"",size,HardwareIdentity.DigestSerial(S(r,"SerialNumber")));
        });
        scan.ScannedUtc=DateTime.UtcNow;return scan;
    }
}
