using System.Diagnostics;
using SysPulseMonitor.Native;

namespace SysPulseMonitor.UI;

internal enum AssistanceDestination { LanInvitation, QuickAssist }

// Native Windows tools own the actual remote session and consent.
// SysPulse never creates a remote-control listener, handles invitation secrets,
// enables Remote Assistance, injects input, or launches a received invitation.
internal sealed class AssistanceForm : Form
{
    private readonly bool _vi;
    private readonly Func<AssistanceDestination,bool>? _testLauncher;
    private readonly Label _status=new(){Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};
    internal AssistanceForm(bool vi,Func<AssistanceDestination,bool>? testLauncher=null)
    {
        _vi=vi;_testLauncher=testLauncher;
        Text=L("SysPulse Connect · Hỗ trợ từ xa","SysPulse Connect · Remote assistance");
        Font=new Font("Segoe UI",9.5f);Icon=ThemePalette.LoadAppIcon();StartPosition=FormStartPosition.CenterParent;
        Size=new Size(600,492);MinimumSize=new Size(540,492);MinimizeBox=false;MaximizeBox=false;Tag="window";
        var grid=ConnectDialogLayout.Root(2);
        grid.Controls.Add(ConnectDialogLayout.Header(L("Chọn cách hỗ trợ từ xa","Choose remote assistance")),0,0);
        var lan=ConnectDialogLayout.Action(L("Mở hỗ trợ từ xa","Open Remote Assistance"),true);
        lan.Click+=(_,_)=>Open(AssistanceDestination.LanInvitation);
        grid.Controls.Add(ConnectDialogLayout.Section(
            L("Mạng nội bộ · Windows Remote Assistance","Local network · Windows Remote Assistance"),
            L("Cùng Wi-Fi/LAN tin cậy. Gửi tệp lời mời qua SysPulse LAN, mật khẩu gửi riêng. Chỉ duyệt người hỗ trợ đã xác minh. Chưa nghiệm thu LAN không Internet.",
              "Use a trusted LAN. Send the invitation via SysPulse LAN and password separately. Approve only a verified helper. Offline LAN not yet verified."),lan),0,1);
        var quick=ConnectDialogLayout.Action(L("Mở hỗ trợ nhanh","Open Quick Assist"),false);
        quick.Click+=(_,_)=>Open(AssistanceDestination.QuickAssist);
        grid.Controls.Add(ConnectDialogLayout.Section(
            L("Internet · Microsoft Quick Assist","Internet · Microsoft Quick Assist"),
            L("Trao mã 6 số riêng. Người nhận duyệt xem màn hình rồi quyền điều khiển. Dừng hoặc thu hồi quyền trong ứng dụng Windows.",
              "Share the 6-digit code privately. The receiver approves viewing, then control. Stop or revoke access in the Windows app."),quick),0,2);
        _status.Text=L("Chưa tạo phiên. Không mở quyền tự động.","No session started. No permissions enabled automatically.");
        grid.Controls.Add(ConnectDialogLayout.Footer(_status),0,3);Controls.Add(grid);
        ThemePalette.RefreshControlTree(this,true);RoundedChrome.AttachTree(this);
    }
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);Win32Api.ApplyTitleBarTheme(Handle,!ThemePalette.IsLightMode,true);}
    private string L(string vi,string en)=>_vi?vi:en;
    private void Open(AssistanceDestination destination)
    {
        bool requested=TryLaunch(destination,_testLauncher);
        _status.Text=requested
          ?L("Đã yêu cầu mở công cụ Windows; chưa xác nhận có phiên.","Requested Windows tool; no session confirmed.")
          :destination==AssistanceDestination.QuickAssist
            ?L("Không mở được. Nhấn Ctrl + Win + Q hoặc tìm Quick Assist.","Unable to open. Press Ctrl + Win + Q or search Quick Assist.")
            :L("Không mở được. Tìm công cụ Hỗ trợ từ xa trong menu Bắt đầu.","Unable to open. Search Remote Assistance in Start.");
    }
    internal static bool TryLaunch(AssistanceDestination destination,Func<AssistanceDestination,bool>? launch=null)
    {
        if(destination!=AssistanceDestination.LanInvitation&&destination!=AssistanceDestination.QuickAssist)return false;
        try
        {
            if(launch!=null)return launch(destination);
            if(destination==AssistanceDestination.LanInvitation)
            {
                string executable=Path.Combine(Environment.SystemDirectory,"msra.exe");
                if(!File.Exists(executable))return false;
                using var process=Process.Start(new ProcessStartInfo(executable){UseShellExecute=false});
                return process!=null;
            }
            // Windows registered app protocol, no arguments or role selection.
            // The OS app may be missing; the UI offers documented keyboard fallback.
            using var quick=Process.Start(new ProcessStartInfo("ms-quick-assist:"){UseShellExecute=true});
            return true;
        }
        catch{return false;}
    }
}
