using System.Management;
using System.Runtime.InteropServices;

namespace SysPulseMonitor.Services;

internal sealed record InventoryRow(string Name, string Kind, string Version, string Status);
internal sealed record InventoryResult(string Summary, List<InventoryRow> Rows);
internal static class SystemInventoryService
{
    private static IEnumerable<Dictionary<string,string>> Query(string query)
    {
        using var search = new ManagementObjectSearcher(query);
        using var results = search.Get();
        foreach (ManagementObject item in results)
        {
            using (item)
            {
                var row = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                foreach (PropertyData p in item.Properties)
                    row[p.Name] = Convert.ToString(p.Value, System.Globalization.CultureInfo.InvariantCulture) ?? "";
                yield return row;
            }
        }
    }
    private static string V(Dictionary<string,string> row,string key) => row.GetValueOrDefault(key,"");
    internal static string DriverStatus(string code,bool known,bool vi) => code switch
    {
        "28" => vi ? "Thiếu driver (28)" : "Missing driver (28)",
        "0" => known ? (vi ? "Đã cài" : "Installed") : (vi ? "Chưa rõ phiên bản" : "Version unknown"),
        "" => vi ? "Chưa xác minh" : "Unverified",
        _ => (vi ? "Mã lỗi thiết bị " : "Device problem code ") + code
    };
    internal static InventoryResult Drivers(bool vi)
    {
        var devices = Query("SELECT Name,PNPClass,PNPDeviceID,ConfigManagerErrorCode FROM Win32_PnPEntity").ToList();
        List<Dictionary<string,string>> drivers;
        bool driverQueryOk=true;
        try { drivers=Query("SELECT DeviceID,DriverVersion,DriverProviderName FROM Win32_PnPSignedDriver").ToList(); }
        catch { drivers=new(); driverQueryOk=false; }
        var byId=drivers.Where(d=>!string.IsNullOrWhiteSpace(V(d,"DeviceID"))).GroupBy(d=>V(d,"DeviceID"),StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.First(),StringComparer.OrdinalIgnoreCase);
        string machine=vi?"Model chưa xác định":"Unknown model";
        try {
            var m=Query("SELECT Manufacturer,Model,PCSystemType FROM Win32_ComputerSystem").FirstOrDefault();
            if(m!=null) machine=V(m,"Manufacturer")+" "+V(m,"Model")+" • "+(V(m,"PCSystemType") switch { "2" => "Laptop", "1" => "Desktop PC", _ => vi?"Loại máy chưa xác định":"Unknown form factor" });
        } catch {}
        var rows=devices.OrderBy(d=>V(d,"ConfigManagerErrorCode")=="28"?0:V(d,"ConfigManagerErrorCode")!="0"?1:2).ThenBy(d=>V(d,"Name")).Select(d=>{
            byId.TryGetValue(V(d,"PNPDeviceID"),out var drv);
            string ver=drv==null?"—":V(drv,"DriverVersion");
            return new InventoryRow(V(d,"Name"),drv==null?V(d,"PNPClass"):V(drv,"DriverProviderName"),ver,DriverStatus(V(d,"ConfigManagerErrorCode"),drv!=null,vi));
        }).ToList();
        return new(machine+" • "+(vi?"Thiết bị: ":"Devices: ")+rows.Count+(driverQueryOk?"":vi?" • Không đọc được phiên bản driver":" • Driver versions unavailable"),rows);
    }
    internal static InventoryResult DriverUpdates(bool vi)
    {
        object? session=null,searcher=null,result=null,updates=null;
        try
        {
            session=Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session",true)!)!;
            dynamic s=session; searcher=s.CreateUpdateSearcher(); dynamic q=searcher;
            q.Online=true;
            result=q.Search("IsInstalled=0 and IsHidden=0 and Type='Driver'");
            dynamic r=result; int status=(int)r.ResultCode;
            if(status!=2) throw new InvalidOperationException((vi?"Windows Update chưa xác nhận kết quả hoàn chỉnh: ":"Windows Update returned incomplete results: ")+status);
            updates=r.Updates; dynamic list=updates;
            var rows=new List<InventoryRow>();
            for(int i=0;i<(int)list.Count;i++)
            {
                object? update=null;
                try { update=list.Item(i); dynamic item=update; rows.Add(new((string)item.Title,"Windows Update","—",vi?"Có bản cập nhật":"Update available")); }
                finally { Release(update); }
            }
            return new(vi?$"Windows Update: {rows.Count} bản driver phù hợp được cung cấp.":$"Windows Update: {rows.Count} applicable driver updates offered.",rows);
        }
        finally { Release(updates); Release(result); Release(searcher); Release(session); }
    }
    private static void Release(object? obj) { if(obj!=null && Marshal.IsComObject(obj)) Marshal.FinalReleaseComObject(obj); }
    internal static string LicenseStatus(string code,bool vi) => code switch
    {
        "0" => vi?"Chưa kích hoạt":"Unlicensed",
        "1" => vi?"Đã kích hoạt (cục bộ)":"Activated (local)",
        "2" or "3" or "6" => vi?"Trong thời gian ân hạn":"Grace period",
        "4" => vi?"Không chính hãng (hệ thống báo)":"Non-genuine (reported)",
        "5" => vi?"Yêu cầu kích hoạt":"Activation required",
        _ => vi?"Chưa xác minh":"Unverified"
    };
    internal static InventoryResult Licenses(bool vi)
    {
        var rows=new List<InventoryRow>();
        var notes=new List<string>();
        // Never read/display product keys or collect activation-server identities.
        try {
            var all=Query("SELECT Name,Description,LicenseStatus FROM SoftwareLicensingProduct WHERE PartialProductKey IS NOT NULL").ToList();
            foreach(var d in all.Where(x=>V(x,"Name").Contains("Windows",StringComparison.OrdinalIgnoreCase)||V(x,"Name").Contains("Office",StringComparison.OrdinalIgnoreCase)))
                rows.Add(new(V(d,"Name"),V(d,"Description"),"—",LicenseStatus(V(d,"LicenseStatus"),vi)));
            if(!all.Any(x=>V(x,"Name").Contains("Windows",StringComparison.OrdinalIgnoreCase))) notes.Add(vi?"Windows: chưa xác minh":"Windows: unverified");
        }catch { notes.Add(vi?"Windows: không đọc được dịch vụ bản quyền":"Windows licensing unavailable"); }
        try {
            foreach(var d in Query("SELECT Name,Description,LicenseStatus FROM OfficeSoftwareProtectionProduct WHERE PartialProductKey IS NOT NULL"))
                rows.Add(new(V(d,"Name"),V(d,"Description"),"—",LicenseStatus(V(d,"LicenseStatus"),vi)));
        } catch { notes.Add(vi?"Office: dịch vụ bản quyền riêng không khả dụng":"Office licensing provider unavailable"); }
        if(!rows.Any(x=>x.Name.Contains("Office",StringComparison.OrdinalIgnoreCase))) notes.Add(vi?"Office/Microsoft 365: chưa xác minh, kiểm tra Tài khoản trong Office":"Office/Microsoft 365: unverified; check Office Account");
        notes.Add(vi?"KMS có thể hợp lệ; trạng thái kích hoạt không chứng minh bản quyền hợp pháp hoặc crack.":"KMS may be legitimate; activation alone cannot establish legal licensing or cracking.");
        return new(string.Join(" • ",notes),rows);
    }
}
