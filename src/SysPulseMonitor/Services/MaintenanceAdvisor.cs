using SysPulseMonitor.Models;
namespace SysPulseMonitor.Services;

public enum MaintenanceLevel { Unverified, Observed, Monitor, Warning, Critical }
public sealed record MaintenanceFinding(string Key,string Component,MaintenanceLevel Level,string Evidence,string NextStep);

// Current readings are symptoms, not proof of a physical failure. No automated actions.
public static class MaintenanceAdvisor
{
    public static bool ValidMemory(MemoryInfo memory) =>
        double.IsFinite(memory.TotalGb)&&memory.TotalGb>0&&double.IsFinite(memory.UsedGb)&&memory.UsedGb>=0&&memory.UsedGb<=memory.TotalGb+0.1&&
        float.IsFinite(memory.LoadPercent)&&memory.LoadPercent>=0&&memory.LoadPercent<=100;
    public static bool ValidPercent(float? value)=>value is float v&&float.IsFinite(v)&&v>=0&&v<=100;
    public static bool ValidTemperature(float? value)=>value is float t&&float.IsFinite(t)&&t>0&&t<=150;
    public static MaintenanceLevel StorageLevel(StorageDriveInfo drive)
    {
        string state=drive.HealthStatus.Trim().ToUpperInvariant();
        if(state is "UNHEALTHY" or "ERROR" or "PRED FAIL" or "NONRECOVER" or "FAILED")return MaintenanceLevel.Critical;
        if(ValidPercent(drive.RemainingLifePercent)&&drive.RemainingLifePercent<=10)return MaintenanceLevel.Critical;
        if(state is "WARNING" or "DEGRADED" or "STRESSED" ||
           (ValidPercent(drive.RemainingLifePercent)&&drive.RemainingLifePercent<=20))return MaintenanceLevel.Warning;
        if(state is "OK" or "HEALTHY")return MaintenanceLevel.Observed;
        return MaintenanceLevel.Unverified;
    }

    public static List<MaintenanceFinding> Assess(HardwareSnapshot snap,bool vi,bool fahrenheit,DateTime nowUtc)
    {
        string L(string v,string e)=>vi?v:e;
        var rows=new List<MaintenanceFinding>();
        bool fresh=SensorBridgeProtocol.IsFreshSample(snap.Timestamp,nowUtc);
        if(!fresh)
        {
            rows.Add(new("stale",L("Dữ liệu máy","System data"),MaintenanceLevel.Unverified,L("Chưa có mẫu đo hiện tại.","No current sample."),
                L("Chờ đọc lại cảm biến; không suy ra tình trạng phần cứng từ mẫu cũ.","Wait for new readings; do not diagnose hardware from stale samples.")));
            return rows;
        }
        var mem=snap.Memory;
        if(!ValidMemory(mem))rows.Add(new("ram","RAM",MaintenanceLevel.Unverified,L("Thiếu thông số RAM hợp lệ.","Valid RAM data unavailable."),L("Kiểm tra lại dữ liệu hệ thống.","Verify system readings.")));
        else
        {
            double high=snap.MemoryPressure?.ContinuousHighSeconds??0;
            var level=high>=120?MaintenanceLevel.Warning:mem.LoadPercent>=90?MaintenanceLevel.Monitor:MaintenanceLevel.Observed;
            string evidence=$"{mem.LoadPercent:0.#}% · {mem.UsedGb:0.#}/{mem.TotalGb:0.#} GB";
            if(snap.MemoryPressure?.Valid==true)evidence+=L($" · Tải cao liên tục {high:0}s · 15 phút: đã đo {snap.MemoryPressure.ObservedSeconds:0}s, cao {snap.MemoryPressure.HighSeconds:0}s",
                $" · High usage continuously {high:0}s · 15 min: observed {snap.MemoryPressure.ObservedSeconds:0}s, high {snap.MemoryPressure.HighSeconds:0}s");
            string action=level>=MaintenanceLevel.Monitor?L("Xem tiến trình dùng nhiều RAM, giảm tác vụ không cần; kiểm tra paging trước khi nâng RAM. Không kết luận thanh RAM hỏng.","Review top memory consumers, close unused tasks; verify paging before upgrading RAM. No physical RAM fault established."):
                L("Mức sử dụng tại lần đo trong ngưỡng; muốn kiểm tra lỗi vật lý cần chạy chẩn đoán bộ nhớ.","Usage is within threshold at this sample; physical faults require a memory diagnostic.");
            rows.Add(new("ram","RAM",level,evidence,action));
        }
        var boardTemp=snap.Motherboard.BoardSensors.Where(s=>s.SensorType.Equals("Temperature",StringComparison.OrdinalIgnoreCase)&&ValidTemperature(s.Value)).OrderByDescending(s=>s.Value).FirstOrDefault();
        var voltage=snap.Motherboard.BoardSensors.Where(s=>s.SensorType.Equals("Voltage",StringComparison.OrdinalIgnoreCase)&&s.Value is float v&&float.IsFinite(v)&&v>=0).Take(3).ToList();
        string boardEvidence=boardTemp==null?L("Chưa đọc được nhiệt độ bo mạch.","Board temperature unavailable."):$"{boardTemp.Name}: {FormattingHelper.FormatTemp(boardTemp.Value,fahrenheit)}";
        boardEvidence+=" · "+(voltage.Count==0?L("Chưa đọc được điện áp.","Voltage unavailable."):string.Join(", ",voltage.Select(s=>$"{s.Name}: {s.Value:0.###} V")));
        rows.Add(new("board",L("Bo mạch","Motherboard"),boardTemp!=null||voltage.Count>0?MaintenanceLevel.Monitor:MaintenanceLevel.Unverified,boardEvidence,
            L("Đối chiếu giới hạn theo đúng mẫu máy của hãng; không dùng ngưỡng CPU cho bo mạch hoặc kết luận nguồn lỗi từ điện áp không rõ đường cấp.","Compare the exact model's OEM limits; do not apply CPU thresholds to boards or diagnose PSU faults from unknown rails.")));
        if(snap.Drives.Count==0)rows.Add(new("storage",L("Ổ cứng","Storage"),MaintenanceLevel.Unverified,L("Chưa phát hiện ổ đĩa.","No drives detected."),L("Kiểm tra lại quyền đọc và thiết bị.","Recheck read access and drives.")));
        foreach(var drive in snap.Drives)
        {
            var level=StorageLevel(drive);
            string raw=FormattingHelper.DriveHealthLabel(drive.HealthStatus,vi);
            string evidence=$"{drive.Name} · {raw} · {L("Chỉ số còn lại","Remaining indicator")}: {(ValidPercent(drive.RemainingLifePercent)?FormattingHelper.FormatPercent(drive.RemainingLifePercent):"--")} · {L("Nhiệt độ","Temperature")}: {FormattingHelper.FormatTemp(drive.TempC,fahrenheit)}";
            if(drive.HealthStatusObservedUtc.HasValue)evidence+=$" · {drive.HealthStatusSource} {drive.HealthStatusObservedUtc.Value.ToLocalTime():HH:mm:ss}";
            string action=level>=MaintenanceLevel.Warning?L("Sao lưu dữ liệu quan trọng ngay; chạy chẩn đoán SMART theo hãng và kiểm tra khả năng thay ổ. Chỉ số hao mòn không phải dự đoán tuổi thọ.","Back up important data now; run vendor SMART diagnostics and consider replacement. Wear indicator is not a lifespan forecast."):
                level==MaintenanceLevel.Unverified?L("Thiếu trạng thái SMART đáng tin cậy; thử công cụ hãng. Không kết luận ổ tốt.","Reliable SMART status missing; use vendor diagnostics. No healthy verdict."):
                L("Trạng thái đã đọc không báo lỗi; không loại trừ hỏng đột ngột. Duy trì sao lưu.","Reported status has no warning; sudden failure is still possible. Maintain backups.");
            rows.Add(new("storage:"+drive.Name,L("Ổ cứng","Storage"),level,evidence,action));
        }
        if(snap.Battery.Present)
        {
            double? wear=snap.Battery.WearLevelPercent;
            bool measured=wear is double w&&double.IsFinite(w)&&w>=0&&w<=100;
            var level=!measured?MaintenanceLevel.Unverified:wear>=40?MaintenanceLevel.Warning:wear>=20?MaintenanceLevel.Monitor:MaintenanceLevel.Observed;
            rows.Add(new("battery",L("Pin","Battery"),level,$"{L("Độ chai","Wear")}: {FormattingHelper.FormatPercent(wear)} · {snap.Battery.DescribePowerState(vi)}",
                L("Theo dõi thời lượng sử dụng và báo cáo pin Windows; kiểm tra pin nếu thời lượng giảm hoặc có dấu hiệu bất thường. Chỉ hãng hỗ trợ giới hạn sạc.","Track runtime and Windows battery report; inspect if runtime drops or abnormalities appear. Charge limits require OEM support.")));
        }
        var systemRpm=snap.PrimarySystemFanRpm;
        bool hot=snap.CpuThermal is {Valid:true,Level:>=2};
        rows.Add(new("fan",L("Quạt","Fan"),hot&&systemRpm==0?MaintenanceLevel.Warning:systemRpm.HasValue?MaintenanceLevel.Observed:MaintenanceLevel.Unverified,
            snap.DescribeFanTelemetry(vi),hot?L("Đang có cảnh báo nhiệt: kiểm tra khe gió, bụi và quạt thực tế. RPM 0 có thể là chế độ dừng quạt; không khẳng định hỏng.","Thermal warning active: inspect vents, dust and actual fan operation. Zero RPM may be fan-stop mode; no failure verdict."):
            L("Không suy ra tốc độ quạt khi thiếu RPM. Kiểm tra công cụ OEM nếu cần.","Do not infer fan speed when RPM is unavailable. Use OEM tools if needed.")));
        return rows;
    }

    public static string LevelLabel(MaintenanceLevel level,bool vi)=>level switch
    {
        MaintenanceLevel.Critical=>vi?"Nghiêm trọng":"Critical",
        MaintenanceLevel.Warning=>vi?"Cần kiểm tra":"Inspect",
        MaintenanceLevel.Monitor=>vi?"Theo dõi":"Monitor",
        MaintenanceLevel.Observed=>vi?"Đã quan sát":"Observed",
        _=>vi?"Chưa xác minh":"Unverified"
    };
    public static string Describe(HardwareSnapshot snap,bool vi,bool fahrenheit,DateTime nowUtc)
        =>string.Join("\n\n",Assess(snap,vi,fahrenheit,nowUtc).Select(r=>$"{r.Component} · {LevelLabel(r.Level,vi)}\n{r.Evidence}\n{r.NextStep}"));
}

public sealed class MemoryPressureTracker
{
    private readonly Queue<(DateTime At,float Load,double Seconds,double HighSeconds)> _samples=new();
    private DateTime? _last,_highStart;
    private float _lastLoad;
    private bool _warned;
    public MemoryPressureObservation Observe(DateTime sampleUtc,DateTime nowUtc,MemoryInfo? memory,int intervalMs)
    {
        double gap=Math.Clamp(intervalMs/1000d*4,6,60);
        bool valid=memory!=null&&MaintenanceAdvisor.ValidMemory(memory)&&sampleUtc<=nowUtc.AddSeconds(2)&&nowUtc-sampleUtc<=TimeSpan.FromSeconds(gap);
        while(_samples.Count>0&&(nowUtc-_samples.Peek().At>TimeSpan.FromMinutes(15)||_samples.Count>=2000))_samples.Dequeue();
        if(!valid||(_last.HasValue&&sampleUtc<_last.Value))
        { _last=_highStart=null;return Summarize(false,0,false); }
        if(_last==sampleUtc)return Summarize(true,_highStart.HasValue?(sampleUtc-_highStart.Value).TotalSeconds:0,false);
        double dt=_last.HasValue?(sampleUtc-_last.Value).TotalSeconds:0;
        if(dt>gap){_highStart=null;dt=0;}
        float load=memory!.LoadPercent;
        if(load>=90)_highStart??=sampleUtc;else {_highStart=null;if(load<85)_warned=false;}
        _samples.Enqueue((sampleUtc,load,dt,_last.HasValue&&_lastLoad>=90&&load>=90?dt:0));_last=sampleUtc;_lastLoad=load;
        double high=_highStart.HasValue?(sampleUtc-_highStart.Value).TotalSeconds:0;
        bool notify=high>=120&&!_warned;if(notify)_warned=true;
        return Summarize(true,high,notify);
    }
    private MemoryPressureObservation Summarize(bool valid,double high,bool notify)=>new(){Valid=valid,ContinuousHighSeconds=high,Samples=_samples.Count,
        ObservedSeconds=_samples.Sum(x=>x.Seconds),HighSeconds=_samples.Sum(x=>x.HighSeconds),
        PeakPercent=_samples.Count==0?null:_samples.Max(x=>x.Load),NewWarning=notify};
}
