using System.Text;
using SysPulseMonitor.Models;
namespace SysPulseMonitor.Services;

/// <summary>Conservative offline advice. Not an official compatibility certification or production date lookup.</summary>
public static class WorkloadAdviceService
{
    public static string Describe(HardwareSnapshot snap,bool vi,string profile="general")
    {
        var b=new StringBuilder();
        string model=string.Join(" ",new[]{snap.Motherboard.SystemManufacturer,snap.Motherboard.SystemModel}.Where(s=>!string.IsNullOrWhiteSpace(s))).Trim();
        b.AppendLine((vi?"Máy: ":"PC: ")+(model.Length>0?model:(!string.IsNullOrWhiteSpace(snap.Motherboard.Manufacturer+" "+snap.Motherboard.Product)?(snap.Motherboard.Manufacturer+" "+snap.Motherboard.Product).Trim():(vi?"Chưa xác minh":"Unverified"))));
        b.AppendLine("CPU: "+snap.Cpu.Name);
        var generation=System.Text.RegularExpressions.Regex.Match(snap.Cpu.Name,@"\b(\d{1,2})(?:st|nd|rd|th)\s+Gen\s+Intel",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        b.AppendLine(generation.Success?(vi?$"Đời CPU: Intel Gen {generation.Groups[1].Value} (theo tên CPU).":$"CPU generation: Intel Gen {generation.Groups[1].Value} (from CPU name)."):(vi?"Đời/ năm phát hành CPU chưa xác minh từ danh mục hãng.":"CPU generation/release year not verified from vendor catalog."));
        b.AppendLine(vi?$"Dữ liệu phần cứng lúc {snap.Timestamp:dd/MM HH:mm:ss}; chỉ số cũ không xác nhận trạng thái hiện tại.":$"Hardware data at {snap.Timestamp:yyyy-MM-dd HH:mm:ss}; historical readings do not establish current state.");
        if(snap.Cpu.PhysicalCores>0&&snap.Cpu.LogicalProcessors>0)
            b.AppendLine(vi?$"Nhân/luồng: {snap.Cpu.PhysicalCores}/{snap.Cpu.LogicalProcessors}":$"Cores/threads: {snap.Cpu.PhysicalCores}/{snap.Cpu.LogicalProcessors}");
        // Explicit generation only; BIOS date is firmware date, not PC manufacture.
        b.AppendLine(vi?$"BIOS: {snap.Motherboard.BiosVersion} | ngày phát hành BIOS: {(string.IsNullOrWhiteSpace(snap.Motherboard.BiosDate)?"chưa rõ":snap.Motherboard.BiosDate)}. Chưa xác minh ngày sản xuất máy."
            :$"BIOS: {snap.Motherboard.BiosVersion} | firmware release: {snap.Motherboard.BiosDate}. PC manufacture date unverified.");
        b.AppendLine(snap.Memory.TotalGb>0? $"RAM: {snap.Memory.TotalGb:0.#} GB, {(vi?"đang dùng":"used")} {snap.Memory.LoadPercent:0.#}%":(vi?"RAM: chưa đọc được":"RAM: unavailable"));
        foreach(var g in snap.Gpus) b.AppendLine($"GPU: {g.Name} — {(g.VramTotalMb.HasValue?$"{g.VramTotalMb/1024f:0.#} GB VRAM":"VRAM —")}");
        foreach(var d in snap.Drives) b.AppendLine($"{d.Name} [{d.MediaType}] — {(vi?"tuổi thọ ước tính":"estimated life")}: {FormattingHelper.FormatPercent(d.RemainingLifePercent)}, {d.HealthStatus}");
        if(snap.Battery.Present) b.AppendLine((vi?"Pin, hao mòn: ":"Battery wear: ")+FormattingHelper.FormatPercent(snap.Battery.WearLevelPercent));
        b.AppendLine((vi?"Windows hiện tại: ":"Current Windows: ")+(string.IsNullOrWhiteSpace(snap.Motherboard.OsName+" "+snap.Motherboard.OsVersion)?(vi?"Chưa xác minh":"Unverified"):snap.Motherboard.OsName+" "+snap.Motherboard.OsVersion));
        if(snap.Memory.TotalGb>0&&snap.Memory.TotalGb<4)
            b.AppendLine(vi?"RAM dưới 4 GB: chưa đáp ứng mức tối thiểu Windows 11.":"RAM below 4 GB: Windows 11 minimum not met.");
        if(snap.Cpu.PhysicalCores>0&&snap.Cpu.PhysicalCores<2)
            b.AppendLine(vi?"CPU dưới 2 nhân: chưa đáp ứng mức tối thiểu Windows 11.":"CPU below two cores: Windows 11 minimum not met.");
        b.AppendLine(vi?"Tương thích Windows 11: chưa xác nhận danh sách CPU, TPM 2.0, UEFI/Secure Boot và yêu cầu phiên bản; dùng PC Health Check của Microsoft để xác minh."
            :"Windows 11 compatibility: supported CPU list, TPM 2.0, UEFI/Secure Boot and edition requirements unverified; use Microsoft PC Health Check.");
        b.AppendLine();
        b.AppendLine(profile switch
        {
            "cad"=>vi?"CAD: kiểm tra tốc độ một nhân, RAM, GPU và bản vẽ 2D/3D cụ thể; không chỉ dựa số nhân. Đối chiếu AutoCAD theo phiên bản.":"CAD: check single-core performance, RAM, GPU and the drawing workload; compare the exact AutoCAD version.",
            "excel"=>vi?"Excel: file lớn cần RAM sẵn có, bộ Office 64-bit và kiểm tra thời gian tính công thức trước khi đề xuất nâng cấp.":"Excel: large files benefit from available RAM, suitable 64-bit Office and measured calculation time before upgrading.",
            "ai"=>vi?"AI offline: phụ thuộc model, lượng RAM/VRAM, CPU/GPU và thời gian xử lý; chưa đo tốc độ thì không xếp hạng.":"Offline AI depends on model, RAM/VRAM, CPU/GPU and measured runtime; no benchmark means no ranking.",
            _=>vi?"Chọn CAD, Excel hoặc AI offline để tư vấn theo mục đích sử dụng.":"Choose CAD, Excel or offline AI for workload-specific guidance."
        });
        if(snap.Memory.TotalGb>0 && snap.Memory.LoadPercent>=90)
            b.AppendLine(vi?"RAM hiện cao; cần kiểm tra paging và mức kéo dài, chưa đủ để kết luận cần nâng RAM.":"Memory use is high; verify paging and persistence before recommending more RAM.");
        if(snap.CpuThermal is {Valid:true,Level:>=2})
            b.AppendLine(vi?"Nhiệt CPU đang cần theo dõi; kiểm tra tải và tản nhiệt trước khi mua linh kiện.":"CPU thermal advisory: investigate workload and cooling before purchasing hardware.");
        b.AppendLine(vi?"Chưa xác minh khe RAM/SSD trống, giới hạn máy, tương thích BIOS/nguồn và yêu cầu chính xác từng phần mềm.":"Free RAM/SSD slots, platform limits, BIOS/power and exact application requirements are unverified.");
        b.AppendLine(DescribeUptime(snap,vi));
        return b.ToString().TrimEnd();
    }

    public static int PollInterval(int preferred,bool eco,bool foreground,bool liveWidgets)
    {
        int regular=Math.Clamp(preferred,500,10000);
        return !eco||foreground?regular:Math.Max(regular,liveWidgets?2000:5000);
    }

    public static string DescribeUptime(HardwareSnapshot snap,bool vi)
    {
        var uptime=snap.Motherboard.Uptime;
        string text=uptime>TimeSpan.Zero?(vi?$"Thời gian hệ thống kể từ lần khởi động: {(int)uptime.TotalDays} ngày {uptime.Hours} giờ; có thể gồm thời gian ngủ."
            :$"System uptime: {(int)uptime.TotalDays} days {uptime.Hours} hours; may include sleep."):(vi?"Chưa đọc được thời gian hệ thống.":"System uptime unavailable.");
        if(uptime>=TimeSpan.FromDays(3))
            text+=snap.CpuThermal is {Valid:true,Level:>=2}
                ? (vi?" Máy đã chạy lâu và đang có cảnh báo nhiệt; lưu công việc, giảm tải và cân nhắc khởi động lại nếu tình trạng kéo dài.":"Long uptime with thermal advisory: save work, reduce load and consider restart only if symptoms persist.")
                : (vi?" Chạy lâu tự nó không phải lỗi; chưa cần tắt máy nếu ổn định.":"Long uptime alone is not a fault; no restart needed solely for uptime.");
        return text;
    }
}
