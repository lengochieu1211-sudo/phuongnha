using SysPulseMonitor.Models;

namespace SysPulseMonitor.Services;

public static class UpgradeAdvisor
{
    public static string Describe(HardwareSnapshot snap,bool vi)
    {
        string L(string a,string b)=>vi?a:b;
        string Known(string? s)=>string.IsNullOrWhiteSpace(s)?L("Chưa xác minh","Unverified"):s;
        string Size(double? gb)=>gb is >0&&double.IsFinite(gb.Value)?$"{gb.Value:0.##} GB":L("Chưa xác minh","Unverified");
        string Speed(int? v)=>v is >0?$"{v} MHz":L("Chưa xác minh","Unverified");
        var lines=new List<string>();
        var m=snap.Memory;var b=snap.Motherboard;
        lines.Add($"{L("Máy","System")}: {Known(b.SystemManufacturer)} · {Known(b.SystemModel)}");
        lines.Add($"{L("Bo mạch","Mainboard")}: {Known(b.Manufacturer)} · {Known(b.Product)} · BIOS {Known(b.BiosVersion)}");
        lines.Add("");
        lines.Add(L("RAM · Khả năng nâng cấp","RAM · Upgrade compatibility"));
        lines.Add($"{L("Dung lượng hệ thống đang nhận","OS-reported memory")}: {Size(m.TotalGb)}");
        lines.Add($"{L("Module đã đọc","Modules read")}: {(m.Modules.Count>0?m.Modules.Count.ToString():L("Chưa xác minh","Unverified"))} · {L("Số vị trí SMBIOS báo cáo","SMBIOS-reported memory positions")}: {m.FirmwareMemoryDeviceCount?.ToString()??L("Chưa xác minh","Unverified")}");
        lines.Add($"{L("Tối đa theo phần sụn (SMBIOS)","Firmware-reported maximum (SMBIOS)")}: {Size(m.FirmwareMaxCapacityGb)}");
        lines.Add(L("Tối đa theo hãng, số khe thực sự có thể thay và giới hạn mỗi khe: chưa xác minh; không suy số khe trống từ số vị trí SMBIOS.","OEM maximum, replaceable slots and per-slot limit: unverified; SMBIOS positions do not prove free sockets."));
        foreach(var module in m.Modules.Take(16))
        {
            lines.Add($"• {Known(module.Slot)}: {Size(module.CapacityGb)} · {Known(module.MemoryType)} · {Known(module.FormFactor)} · {Known(module.PartNumber)}");
            lines.Add($"  {L("Tốc độ mô-đun / cấu hình WMI","WMI module / configured speed")}: {Speed(module.ReportedSpeedMhz)} / {Speed(module.ConfiguredSpeedMhz)}");
        }
        if(m.Modules.Count>16)lines.Add(L("… danh sách giới hạn 16 module; xem tab RAM.","… list limited to 16 modules; see RAM tab."));
        if(!m.ModuleInventoryComplete)lines.Add(L("Dữ liệu module chưa đầy đủ; không kết luận cấu hình tương thích.","Module inventory incomplete; compatibility cannot be concluded."));
        if(m.Modules.Where(x=>x.ReportedSpeedMhz>0).Select(x=>x.ReportedSpeedMhz).Distinct().Count()>1)
            lines.Add(L("Module công bố tốc độ khác nhau; khi dùng lẫn có thể chạy theo tốc độ chung thấp hơn.","Modules report different speeds; mixed modules may run at a lower shared speed."));
        lines.Add(L("Ưu tiên bộ RAM đồng bộ đúng DDR, kiểu chân, điện áp và giới hạn CPU/bo mạch. Không xác định số kênh RAM chỉ từ số mô-đun RAM. Đối chiếu tài liệu đúng mã máy trước khi mua.","Prefer matched RAM kits with the correct DDR generation, form factor, voltage and CPU/mainboard limits. Channel count cannot be inferred from module count. Verify the exact OEM model before purchase."));
        lines.Add("");
        lines.Add(L("Ổ lưu trữ · Khả năng nâng cấp","Storage · Upgrade compatibility"));
        foreach(var d in snap.Drives.Take(16))
            lines.Add($"• {Known(d.Name)}: {Size(d.SizeGb)} · {L("Bus đã xác minh","Verified bus")}: {Known(d.VerifiedBusType)}");
        if(snap.Drives.Count==0)lines.Add(L("Chưa có dữ liệu ổ vật lý.","Physical drive inventory unavailable."));
        if(snap.Drives.Count>16)lines.Add(L("… danh sách giới hạn 16 ổ; xem tab Ổ lưu trữ.","… list limited to 16 drives; see Storage tab."));
        lines.Add(L("Dung lượng ổ đang lắp không phải dung lượng tối đa hỗ trợ. Số khe vật lý, kích thước/rãnh khóa M.2, thế hệ/làn PCIe và dung lượng tối đa theo hãng: chưa xác minh.","Installed capacity is not the supported maximum. Physical slots, M.2 size/key, PCIe generation/lanes and OEM capacity limit: unverified."));
        lines.Add(L("SSD PCIe Gen5 có thể chạy ở Gen4 nếu thiết bị và khe tương thích ngược; băng thông theo liên kết được thương lượng. M.2 SATA và M.2 NVMe không tự động thay thế nhau.","A backward-compatible Gen5 SSD can run at Gen4 when the device and slot support it; bandwidth follows the negotiated link. M.2 SATA and M.2 NVMe are not automatically interchangeable."));
        lines.Add(L("Kiểm tra tài liệu hãng theo mã máy/bo mạch, khe và BIOS trước khi mua. Không tự cập nhật phần sụn hoặc thay đổi hệ thống.","Check OEM documentation for the exact system/mainboard, slot and BIOS before purchase. No automatic firmware or system changes."));
        return string.Join(Environment.NewLine,lines);
    }
}
