using SysPulseMonitor.Models;
namespace SysPulseMonitor.Services;

/// <summary>Describe measured evidence and next steps without estimating service life or asserting a hardware failure.</summary>
public static class ThermalAdviser
{
    public static bool CanConnect(ThermalMinutePoint older,ThermalMinutePoint newer)=>
        older.Samples>0&&newer.Samples>0&&newer.AtUtc-older.AtUtc==TimeSpan.FromMinutes(1)&&
        older.Gaps==0&&newer.Gaps==0&&older.CoveredSeconds>=30&&newer.CoveredSeconds>=30;

    public static string Status(ThermalObservation? trend,bool vi,bool fresh=true)
    {
        if(!fresh||trend?.Valid!=true)return vi?"Chưa có số đo hiện tại":"Current reading unavailable";
        if(trend.Level>=3)return vi?"Nhiệt cao nghiêm trọng · giảm tải ngay":"Critical heat · reduce workload now";
        if(trend.Level>=2)return trend.LowLoadWarmSeconds>=60||trend.LowLoadEpisodes>=3
            ? (vi?"Nóng khi tải thấp · kiểm tra tản nhiệt":"Heat under low load · inspect cooling")
            : (vi?"Nóng kéo dài/lặp lại · cần kiểm tra":"Sustained/recurring heat · inspect");
        if(trend.Level==1)return vi?"Đang theo dõi · chưa đủ căn cứ kết luận":"Monitoring · insufficient evidence for diagnosis";
        if(trend.RecoverySeconds>=30)return vi?"Đã hạ nhiệt qua các mẫu liên tục":"Recovered across consecutive samples";
        return vi?"Trong ngưỡng tại lần đo":"Within threshold at latest reading";
    }

    public static string Recommendation(ThermalObservation? trend,bool vi,string component,bool fresh=true)
    {
        if(!fresh||trend?.Valid!=true)return vi
            ?"Chưa đủ dữ liệu: xem lại quyền cảm biến, nguồn đo và ghi nhận thêm. Không kết luận máy tốt hoặc hỏng."
            :"Insufficient data: verify sensor access/source and observe more. No healthy or failed verdict.";
        if(component.Equals("drive",StringComparison.OrdinalIgnoreCase)&&trend.Level>=2)
            return vi?"Sao lưu dữ liệu quan trọng, giảm tác vụ đọc/ghi nặng; kiểm tra thông gió và SMART. Nếu nhiệt không hạ, ngừng tải nặng và kiểm tra ổ theo hướng dẫn hãng.":"Back up important data, reduce heavy disk I/O, check ventilation and SMART. If heat persists, stop heavy workloads and follow vendor diagnostics.";
        if(trend.Level>=3)return vi
            ?"Lưu công việc, giảm tải, để máy thông thoáng. Nếu nhiệt không hạ, ngừng tác vụ nặng và kiểm tra tản nhiệt theo hướng dẫn hãng."
            :"Save work, reduce load, improve ventilation. If heat persists, stop heavy tasks and inspect cooling per vendor guidance.";
        if(trend.Level>=2&&(trend.LowLoadWarmSeconds>=60||trend.LowLoadEpisodes>=3))return vi
            ?"Nhiệt cao cả khi tải thấp: kiểm tra tiến trình nền, khe gió, quạt thực tế và bụi. Nếu tái diễn, bảo dưỡng theo hướng dẫn hãng; đo lại sau bảo dưỡng."
            :"Heat despite low load: check background tasks, vents, actual fan operation and dust. If recurring, service per vendor guidance and retest.";
        if(trend.Level>=2)return vi
            ?"Đối chiếu tải đang chạy với nhiệt độ; làm thoáng khe gió. Nếu vẫn nóng sau giảm tải hoặc tình trạng tái diễn, kiểm tra bảo dưỡng."
            :"Compare heat with workload and clear ventilation. If heat persists after load reduction or recurs, arrange cooling maintenance.";
        if(trend.Level==1)return vi
            ?"Chưa cảnh báo chỉ vì một đỉnh nhiệt ngắn; theo dõi quá trình hạ nhiệt sau tác vụ nặng."
            :"A brief peak alone is not a maintenance finding; monitor cooling after heavy work.";
        return vi?"Theo dõi định kỳ. Chưa có căn cứ yêu cầu bảo dưỡng từ số đo nhiệt hiện tại.":"Monitor periodically. Current thermal evidence does not warrant a maintenance finding.";
    }

    public static string WindowMetrics(ThermalObservation? trend,int minutes,bool vi,bool fahrenheit)
    {
        var h=trend?.Windows.FirstOrDefault(w=>w.Minutes==minutes);
        if(h==null||h.Samples==0)return vi?"Chưa có mẫu đo hợp lệ":"No valid observations";
        string L(string v,string e)=>vi?v:e;
        string Dur(double seconds)=>seconds<60?$"{seconds:0} s":$"{seconds/60:0.#} {L("phút","min")}";
        return $"{L("Đã quan sát","Observed")} {Dur(h.CoveredSeconds)} / {minutes} {L("phút","min")} · {h.Samples:N0} {L("mẫu","samples")} · {L("Gián đoạn","Gaps")}: {h.Gaps}\n"+
            $"{L("Thấp / TB / cao","Min / mean / max")}: {FormattingHelper.FormatTemp(h.MinC,fahrenheit)} / {FormattingHelper.FormatTemp(h.AverageC,fahrenheit)} / {FormattingHelper.FormatTemp(h.MaxC,fahrenheit)} · {L("Nóng","Warm")}: {Dur(h.WarmSeconds)} · {L("Tải thấp/cao khi nóng","Warm at low/high load")}: {Dur(h.LowLoadWarmSeconds)} / {Dur(h.HighLoadWarmSeconds)} · {L("Có số liệu tải","Load observed")}: {Dur(h.LoadKnownSeconds)}";
    }

    public static string AlertDetail(ThermalObservation trend,bool vi,string component,bool fahrenheit)
    {
        string label=component.Equals("drive",StringComparison.OrdinalIgnoreCase)?(vi?"Ổ cứng":"Storage"):component;
        string summary=vi?$"{label}: {trend.Episodes} đợt nhiệt cao, {trend.LowLoadEpisodes} đợt có tải thấp đã quan sát trong tối đa 15 phút; liên tục vượt ngưỡng {trend.HotSeconds:0} giây."
            :$"{label}: {trend.Episodes} high-temperature episodes, {trend.LowLoadEpisodes} observed at low load in up to 15 min; {trend.HotSeconds:0}s continuously over the critical threshold.";
        return summary+" "+Recommendation(trend,vi,component);
    }
}
