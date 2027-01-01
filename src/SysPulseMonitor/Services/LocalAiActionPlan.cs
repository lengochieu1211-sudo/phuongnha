using System.Globalization;
using SysPulseMonitor.Models;

namespace SysPulseMonitor.Services;

/// <summary>Deterministic exact user-input aliases, never interprets API replies or arbitrary commands.</summary>
public sealed record LocalAiActionPlan(JarvisActionType Action,int TabIndex,string TitleVi,string TitleEn)
{
    private static readonly LocalAiActionPlan Cpu=new(JarvisActionType.OpenTab,1,"Mở trang CPU","Open CPU page");
    private static readonly LocalAiActionPlan Sensors=new(JarvisActionType.OpenTab,5,"Mở trang Cảm biến","Open Sensors page");
    private static readonly LocalAiActionPlan Diagnostics=new(JarvisActionType.OpenTab,6,"Mở trang Kiểm tra máy","Open Diagnostics page");
    private static readonly LocalAiActionPlan Settings=new(JarvisActionType.OpenTab,9,"Mở Tùy chọn","Open Settings");
    private static readonly LocalAiActionPlan Processes=new(JarvisActionType.OpenProcessTools,-1,"Mở bảng ứng dụng và tác vụ","Open process review");
    private static readonly LocalAiActionPlan Workload=new(JarvisActionType.OpenWorkloadTools,-1,"Mở tư vấn cấu hình","Open workload advice");
    private static readonly LocalAiActionPlan Power=new(JarvisActionType.OpenPowerTools,0,"Mở hẹn giờ nguồn điện","Open power timer");
    private static readonly LocalAiActionPlan[] Plans={Cpu,Sensors,Diagnostics,Settings,Processes,Workload,Power};
    public static IReadOnlyList<LocalAiActionPlan> Available=>Array.AsReadOnly(Plans);
    public static bool IsAllowed(LocalAiActionPlan? plan)=>plan!=null&&Plans.Contains(plan);

    public static LocalAiActionPlan? FromUserInput(string? input)
    {
        if(string.IsNullOrWhiteSpace(input)||input.Length>100||input.Contains('\r')||input.Contains('\n'))return null;
        string q=JarvisAssistantService.NormalizeText(input);
        return q switch {
            "mo cpu" or "open cpu"=>Cpu,
            "mo cam bien" or "open sensors"=>Sensors,
            "mo kiem tra may" or "open diagnostics"=>Diagnostics,
            "mo tuy chon" or "mo cai dat" or "open settings"=>Settings,
            "mo tac vu" or "mo ung dung" or "open processes" or "open apps"=>Processes,
            "mo tu van cau hinh" or "open workload advice"=>Workload,
            "mo hen gio" or "open power timer"=>Power,
            _=>null
        };
    }
}

/// <summary>Only numeric readings from a fresh snapshot. No names, paths, IDs, IPs, process list or logs.</summary>
public static class LocalAiSnapshotPreview
{
    public static string? Build(HardwareSnapshot snapshot,DateTime now,bool vi)
    {
        var age=now.ToUniversalTime()-snapshot.Timestamp.ToUniversalTime();
        if(age.TotalSeconds is <0 or >30)return null;
        var c=CultureInfo.InvariantCulture;
        string? Value(double? v,double min,double max,string unit)
            =>v.HasValue&&double.IsFinite(v.Value)&&v.Value>=min&&v.Value<=max?v.Value.ToString("0.##",c)+unit:null;
        string Unknown()=>vi?"chưa có dữ liệu":"unavailable";
        string F(double? v,double min,double max,string unit)=>Value(v,min,max,unit)??Unknown();
        var cpu=snapshot.Cpu;
        var mem=snapshot.Memory;
        bool hasRam=double.IsFinite(mem.TotalGb)&&mem.TotalGb>0&&mem.TotalGb<100000;
        var fan=snapshot.PrimarySystemFanRpm;
        var gpu=snapshot.PrimaryGpu;
        var drive=snapshot.HottestDriveTempC;
        if(!hasRam&&Value(cpu.PackageTempC,-30,150,"") is null&&Value(cpu.TotalLoadPercent,0,100,"") is null&&
           Value(fan,0,100000,"") is null&&Value(gpu?.CoreTempC,-30,150,"") is null&&Value(drive,-30,150,"") is null&&
           (!snapshot.Battery.Present||Value(snapshot.Battery.ChargePercent,0,100,"") is null))
            return null;
        var lines=new List<string>{
            vi?"Thông số SysPulse do người dùng chọn (mẫu đo gần nhất; không phải chẩn đoán):":"User-selected SysPulse readings (recent sample; not a diagnosis):",
            $"CPU: {F(cpu.TotalLoadPercent,0,100,"%")} · {F(cpu.PackageTempC,-30,150," °C")} · {F(cpu.CurrentClockMhz,1,15000," MHz")}",
            $"{(vi?"Quạt hệ thống":"System fan")}: {F(fan,0,100000," RPM")}",
            $"RAM: {(hasRam?F(mem.TotalGb,0.01,100000," GB")+" · "+F(mem.LoadPercent,0,100,"%"):Unknown())}",
            $"GPU: {F(gpu?.CoreLoadPercent,0,100,"%")} · {F(gpu?.CoreTempC,-30,150," °C")}",
            $"{(vi?"Ổ đĩa nóng nhất":"Hottest disk")}: {F(drive,-30,150," °C")}"
        };
        if(snapshot.Battery.Present)lines.Add($"{(vi?"Pin":"Battery")}: {F(snapshot.Battery.ChargePercent,0,100,"%")} · {(vi?"chai":"wear")} {F(snapshot.Battery.WearLevelPercent,0,100,"%")} · {snapshot.Battery.DescribePowerState(vi)}");
        if(snapshot.Motherboard.Uptime>TimeSpan.Zero&&snapshot.Motherboard.Uptime.TotalDays<3650)
            lines.Add($"{(vi?"Thời gian hoạt động (có thể gồm ngủ)":"Uptime (may include sleep)")}: {F(snapshot.Motherboard.Uptime.TotalHours,0,87600," h")}");
        return string.Join(Environment.NewLine,lines);
    }
}
