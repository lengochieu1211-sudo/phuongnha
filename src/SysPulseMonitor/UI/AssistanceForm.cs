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
        Size=new Size(590,390);MinimumSize=new Size(540,390);MinimizeBox=false;MaximizeBox=false;Tag="window";
        var grid=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=7,Padding=new Padding(14),Tag="window"};
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        foreach(var h in new[]{25,70,38,25,70,38,48})grid.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
        AddHeading(grid,L("MẠNG NỘI BỘ · LỜI MỜI WINDOWS","LOCAL NETWORK · WINDOWS INVITATION"),0);
        grid.Controls.Add(Caption(L("Cùng Wi-Fi/LAN tin cậy, dùng file lời mời Windows Remote Assistance. Chuyển file bằng SysPulse LAN; gửi mật khẩu riêng. Chỉ cho phép người hỗ trợ đã xác minh. Chưa nghiệm thu kết nối LAN không Internet.",
            "On a trusted LAN, use a Windows Remote Assistance invitation file. Send it via SysPulse LAN; share the password separately. Approve only a verified helper. Offline LAN connection not yet verified.")),0,1);
        var lan=ButtonFor(L("Mở Remote Assistance","Open Remote Assistance"),true);
        lan.Click+=(_,_)=>Open(AssistanceDestination.LanInvitation);
        AddAction(grid,lan,2);
        AddHeading(grid,L("INTERNET · QUICK ASSIST","INTERNET · QUICK ASSIST"),3);
        grid.Controls.Add(Caption(L("Quick Assist của Microsoft dùng Internet. Trao mã 6 số riêng; người nhận xác nhận xem màn hình và quyền điều khiển. Dừng hoặc thu hồi quyền ngay trong ứng dụng Windows.",
            "Microsoft Quick Assist uses the Internet. Share the 6-digit code privately; the recipient approves viewing and then control. Stop or revoke in the Windows app.")),0,4);
        var quick=ButtonFor(L("Mở Quick Assist","Open Quick Assist"),false);
        quick.Click+=(_,_)=>Open(AssistanceDestination.QuickAssist);
        AddAction(grid,quick,5);
        _status.Text=L("Chưa tạo phiên. Không mở quyền tự động.","No session started. No permissions enabled automatically.");
        grid.Controls.Add(_status,0,6);Controls.Add(grid);
        ThemePalette.RefreshControlTree(this,true);RoundedChrome.AttachTree(this);
    }
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);Win32Api.ApplyTitleBarTheme(Handle,!ThemePalette.IsLightMode,true);}
    private string L(string vi,string en)=>_vi?vi:en;
    private static Label Caption(string text)=>new(){Text=text,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};
    private static void AddHeading(TableLayoutPanel grid,string text,int row){var label=Caption(text);label.Tag="accent";grid.Controls.Add(label,0,row);}
    private static Button ButtonFor(string text,bool primary){var b=new Button{Text=text,AutoSize=true,Height=30,Margin=new Padding(0,3,6,3)};if(primary)ThemePalette.StylePrimaryButton(b);else ThemePalette.StyleNeutralButton(b);return b;}
    private static void AddAction(TableLayoutPanel grid,Button button,int row){var flow=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty,Tag="window"};flow.Controls.Add(button);grid.Controls.Add(flow,0,row);}
    private void Open(AssistanceDestination destination)
    {
        bool requested=TryLaunch(destination,_testLauncher);
        _status.Text=requested
          ?L("Đã yêu cầu mở công cụ Windows; chưa xác nhận có phiên.","Requested Windows tool; no session confirmed.")
          :destination==AssistanceDestination.QuickAssist
            ?L("Không mở được. Nhấn Ctrl + Win + Q hoặc tìm Quick Assist.","Unable to open. Press Ctrl + Win + Q or search Quick Assist.")
            :L("Không mở được. Tìm Remote Assistance trong Start.","Unable to open. Search Remote Assistance in Start.");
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
