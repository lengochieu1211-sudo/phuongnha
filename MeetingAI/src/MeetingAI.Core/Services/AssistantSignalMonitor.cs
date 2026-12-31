using MeetingAI.Core.Interfaces;
using MeetingAI.Core.Models;

namespace MeetingAI.Core.Services;

/// <summary>Advisory, local-only observation; no inference of failure from brief/natural silence.</summary>
public sealed class AssistantSignalMonitor
{
    private double? _silentSince;
    private sealed class Channel { public double Since; public int OtherSeconds; public long LastSecond=-1; }
    private Channel? _systemQuiet,_micQuiet;
    public string? Observe(RecordingStatusSnapshot status)
    {
        if(!status.IsRecording||status.IsPaused||!double.IsFinite(status.ElapsedSeconds)||status.ElapsedSeconds<0)
        {Reset();return null;}
        if(status.HasRecordingFault){Reset();return "Thu âm bị gián đoạn. Bấm Dừng & Lưu để giữ phần đã ghi; kiểm tra thiết bị và dung lượng.";}
        if(status.LiveCaption?.State=="error"){Reset();return "Phụ đề tạm dừng. Bản ghi chính vẫn tiếp tục nếu không có lỗi thu âm; nhận diện đầy đủ sau cuộc họp.";}
        var now=status.ElapsedSeconds;
        bool system=status.SystemLevel>=.01f,mic=status.MicLevel>=.01f;
        bool active=status.Mode==RecordingMode.MicOnly?mic:status.Mode==RecordingMode.SystemOnly?system:system||mic;
        if(active)_silentSince=null;
        else if(_silentSince==null||_silentSince>now)_silentSince=now;
        if(status.IsAudioCheck||status.Mode!=RecordingMode.Both||status.SystemSourceActive!=true||status.MicSourceActive!=true)
        {_systemQuiet=_micQuiet=null;}
        else
        {
            _systemQuiet=Track(!system,mic,_systemQuiet,now);_micQuiet=Track(!mic,system,_micQuiet,now);
            if(_systemQuiet!=null&&now-_systemQuiet.Since>=45&&_systemQuiet.OtherSeconds>=3&&mic)
                return "Micro có tín hiệu nhưng loa chưa có. Nếu người bên kia đang nói, kiểm tra đúng loa/tai nghe của Teams hoặc Zoom.";
            if(_micQuiet!=null&&now-_micQuiet.Since>=45&&_micQuiet.OtherSeconds>=3&&system)
                return "Loa có tín hiệu nhưng micro chưa có. Nếu anh đang nói, kiểm tra micro và quyền Windows.";
        }
        if(_silentSince.HasValue&&now-_silentSince.Value>=20)
            return "Hơn 20 giây chưa thấy tín hiệu đáng kể. Có thể cuộc họp đang im lặng; kiểm tra âm lượng và thiết bị nếu cần.";
        return null;
    }
    private static Channel? Track(bool quiet,bool other,Channel? prev,double now)
    {
        if(!quiet)return null;
        var p=prev!=null&&prev.Since<=now?prev:new Channel{Since=now};
        var second=(long)Math.Floor(now);
        if(other&&p.LastSecond!=second){p.LastSecond=second;p.OtherSeconds++;}
        return p;
    }
    public void Reset(){_silentSince=null;_systemQuiet=_micQuiet=null;}
}
