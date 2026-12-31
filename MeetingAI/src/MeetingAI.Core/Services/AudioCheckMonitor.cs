using MeetingAI.Core.Interfaces;
using MeetingAI.Core.Models;

namespace MeetingAI.Core.Services;

public sealed record AudioCheckView(string Phase,string Instruction,string SystemStatus,string MicStatus,bool Complete);

/// <summary>Local observation of the original two-step audio source check; signal does not establish speaker identity.</summary>
public sealed class AudioCheckMonitor
{
    private string? _path;
    private bool _systemSeen,_micSeen;
    private double _lastElapsed;
    public static string SourceState(RecordingStatusSnapshot s,bool system)
    {
        if(!s.IsRecording)return "Chưa thu";
        if(system?s.Mode==RecordingMode.MicOnly:s.Mode==RecordingMode.SystemOnly)return "Không chọn";
        if(s.IsPaused)return "Tạm dừng";
        if(s.HasRecordingFault||(system?s.SystemSourceActive:s.MicSourceActive)==false)return "Không hoạt động";
        return (system?s.SystemLevel:s.MicLevel)>=.01f?"Có tín hiệu":"Chưa thấy tín hiệu";
    }
    public AudioCheckView Observe(RecordingStatusSnapshot s)
    {
        if(!s.IsRecording||!s.IsAudioCheck){Reset();return new("","",SourceState(s,true),SourceState(s,false),false);}
        var elapsed=double.IsFinite(s.ElapsedSeconds)?Math.Max(0,s.ElapsedSeconds):0;
        if(_path!=s.ActiveFilePath||elapsed<_lastElapsed){Reset();_path=s.ActiveFilePath;}
        _lastElapsed=elapsed;
        string phase=s.Mode==RecordingMode.Both?(elapsed<10?"system":elapsed<20?"mic":"complete"):(elapsed<10?(s.Mode==RecordingMode.SystemOnly?"system":"mic"):"complete");
        var sys=SourceState(s,true);var mic=SourceState(s,false);
        if(!s.IsPaused&&!s.HasRecordingFault)
        {
            if(phase=="system"&&sys=="Có tín hiệu")_systemSeen=true;
            if(phase=="mic"&&mic=="Có tín hiệu")_micSeen=true;
        }
        string instruction=s.HasRecordingFault?"Nguồn thu bị gián đoạn. Bấm Dừng & Lưu.":s.IsPaused?"Tạm dừng kiểm tra.":phase=="system"?"Bước Loa: phát âm thử từ Teams/Zoom, giữ im lặng.":phase=="mic"?"Bước Micro: tắt tiếng loa, nói một câu ngắn.":"Đã đủ thời gian kiểm tra; lưu và nghe lại bản ghi.";
        string Detail(string state,bool seen,string? name)=>state is "Không chọn" or "Không hoạt động" or "Tạm dừng"?state:(string.IsNullOrWhiteSpace(name)?"Thiết bị chưa xác định":name)+" · "+(seen?"Đã thấy tín hiệu":state);
        return new(phase,instruction,Detail(sys,_systemSeen,s.SystemDeviceName),Detail(mic,_micSeen,s.MicDeviceName),phase=="complete"&&!s.IsPaused&&!s.HasRecordingFault);
    }
    public void Reset(){_path=null;_systemSeen=_micSeen=false;_lastElapsed=0;}
}
