using System.Runtime.InteropServices;
using System.Speech.Synthesis;
using System.Windows;
using System.Windows.Threading;
using MeetingAI.Core.Services;
using Forms = System.Windows.Forms;

namespace MeetingAI.Native;

// Uses only an installed Vietnamese Windows desktop voice; no cloud fallback.
internal sealed class DesktopVoice : IDisposable
{
    SpeechSynthesizer? _synth;
    bool _unavailable;
    internal static bool CanSpeak(bool enabled,bool busy,bool recording,bool pending,bool closing)
        => enabled&&!busy&&!recording&&!pending&&!closing;
    internal bool TrySpeak(string text)
    {
        if(_unavailable||string.IsNullOrWhiteSpace(text))return false;
        try
        {
            if(_synth==null)
            {
                _synth=new SpeechSynthesizer();
                var vi=_synth.GetInstalledVoices().FirstOrDefault(x=>x.Enabled&&x.VoiceInfo.Culture.TwoLetterISOLanguageName=="vi");
                if(vi==null){Dispose();_unavailable=true;return false;}
                _synth.SelectVoice(vi.VoiceInfo.Name);
            }
            if(_synth.State!=SynthesizerState.Ready)return false;
            _synth.SpeakAsync(text);return true;
        }
        catch(Exception ex){AppLogger.Error("Native local voice unavailable",ex);Dispose();_unavailable=true;return false;}
    }
    internal async Task<bool> StopBeforeCaptureAsync()
    {
        if(_synth==null)return true;
        try
        {
            if(_synth.State==SynthesizerState.Ready)return true;
            _synth.SpeakAsyncCancelAll();
            for(int i=0;i<15;i++){await Task.Delay(100);if(_synth==null||_synth.State==SynthesizerState.Ready){await Task.Delay(200);return true;}}
        }
        catch(Exception ex){AppLogger.Error("Could not stop local voice before capture",ex);}
        return false;
    }
    public void Dispose(){var synth=_synth;_synth=null;if(synth==null)return;try{synth.SpeakAsyncCancelAll();synth.Dispose();}catch(Exception ex){AppLogger.Error("Native voice cleanup error",ex);}}
}

// A close-to-tray option is only allowed when a Windows notification area exists.
// Never hide the window if the shell/tray is unavailable.
internal sealed class NativeTray : IDisposable
{
    readonly Window _window;
    readonly Forms.NotifyIcon _icon;
    readonly Forms.ContextMenuStrip _menu;
    readonly System.Drawing.Icon _image;
    WindowState _previousState=WindowState.Normal;
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=false)]
    static extern IntPtr FindWindow(string lpClassName,string? lpWindowName);
    internal static bool ShellAvailable=>FindWindow("Shell_TrayWnd",null)!=IntPtr.Zero;
    internal NativeTray(Window window,Action exit)
    {
        _window=window;_image=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)??(System.Drawing.Icon)System.Drawing.SystemIcons.Application.Clone();
        _menu=new Forms.ContextMenuStrip();
        _menu.Items.Add("Mở MeetingAI",null,(_,_)=>_window.Dispatcher.BeginInvoke(new Action(Restore)));
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add("Thoát hoàn toàn",null,(_,_)=>_window.Dispatcher.BeginInvoke(new Action(()=>{Restore();exit();})));
        _icon=new Forms.NotifyIcon{Icon=_image,Text="MeetingAI - Trợ lý cuộc họp AI",ContextMenuStrip=_menu,Visible=true};
        _icon.DoubleClick+=(_,_)=>_window.Dispatcher.BeginInvoke(new Action(Restore));
    }
    internal bool TryHide(bool recording)
    {
        if(!ShellAvailable||!_icon.Visible)return false;
        try
        {
            _icon.ShowBalloonTip(2500,"MeetingAI đang chạy nền",recording?"Vẫn đang ghi âm. Nhấn đúp biểu tượng MeetingAI để mở lại.":"Nhấn đúp biểu tượng MeetingAI để mở lại hoặc chọn Thoát hoàn toàn.",Forms.ToolTipIcon.Info);
            _previousState=_window.WindowState==WindowState.Minimized?WindowState.Normal:_window.WindowState;_window.Hide();return true;
        }
        catch(Exception ex){AppLogger.Error("Native tray unavailable",ex);return false;}
    }
    internal void Restore(){_window.Show();_window.WindowState=_previousState;_window.Activate();}
    internal void Update(bool recording,string time){var label=recording?"MeetingAI - Đang ghi âm "+time:"MeetingAI - Sẵn sàng";if(_icon.Text!=label)_icon.Text=label.Length>63?label[..63]:label;}
    public void Dispose(){_icon.Visible=false;_icon.Dispose();_menu.Dispose();_image.Dispose();}
}
