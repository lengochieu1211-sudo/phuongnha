using System.Diagnostics;
using SysPulseMonitor.Native;

namespace SysPulseMonitor.UI;

internal enum ProjectionDestination { Display, Receive }

// Explicit, fixed Windows Settings destinations. No casting, input injection,
// device discovery, receiver permission changes, or background activity.
internal sealed class ProjectionForm : Form
{
    private readonly bool _vi;
    private readonly Func<string,bool>? _testLauncher;
    private readonly Label _status=new(){Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};
    internal ProjectionForm(bool vi,Func<string,bool>? testLauncher=null)
    {
        _vi=vi;_testLauncher=testLauncher;
        Text=L("SysPulse Connect · Chiếu màn hình","SysPulse Connect · Wireless projection");
        Font=new Font("Segoe UI",9.5f);Icon=ThemePalette.LoadAppIcon();StartPosition=FormStartPosition.CenterParent;
        Size=new Size(570,404);MinimumSize=new Size(520,404);MaximizeBox=false;MinimizeBox=false;Tag="window";
        var grid=ConnectDialogLayout.Root(1);
        grid.Controls.Add(ConnectDialogLayout.Header(L("Chiếu màn hình","Wireless projection")),0,0);
        var display=ConnectDialogLayout.Action(L("Cài đặt màn hình","Display settings"),true);
        var receive=ConnectDialogLayout.Action(L("Nhận chiếu trên PC","Project to this PC"),false);
        display.Click+=(_,_)=>Open(ProjectionDestination.Display);
        receive.Click+=(_,_)=>Open(ProjectionDestination.Receive);
        grid.Controls.Add(ConnectDialogLayout.Section(
            L("TV, máy chiếu hoặc PC hỗ trợ Miracast","TV, projector or PC with Miracast"),
            L("1. Bật nhận màn hình trên TV.\n2. Nhấn Win + K, chọn thiết bị; Win + P chọn kiểu hiển thị.\n3. Ngắt kết nối bằng Win + K.\nTắt quyền chuột/phím nếu chỉ cần xem.",
              "1. Enable screen mirroring on the TV.\n2. Press Win + K, choose device; Win + P sets display mode.\n3. Disconnect with Win + K.\nLeave mouse/keyboard permission off for view-only."),display,receive),0,1);
        _status.Text=L("Chưa kết nối. Windows quản lý lựa chọn thiết bị.","No connection started. Windows manages device selection.");
        grid.Controls.Add(ConnectDialogLayout.Footer(_status),0,2);Controls.Add(grid);
        ThemePalette.RefreshControlTree(this,true);RoundedChrome.AttachTree(this);
    }
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);Win32Api.ApplyTitleBarTheme(Handle,!ThemePalette.IsLightMode,true);}
    private string L(string vi,string en)=>_vi?vi:en;
    private void Open(ProjectionDestination target)
    {
        bool opened=OpenSettings(target,_testLauncher);
        _status.Text=opened
          ?L("Đã yêu cầu mở Cài đặt Windows; chưa xác nhận kết nối.","Requested Windows Settings; connection not confirmed.")
          :L("Không mở được Cài đặt. Nhấn Win + K hoặc mở Cài đặt Windows.","Unable to open Settings. Press Win + K or open Windows Settings.");
    }
    internal static bool OpenSettings(ProjectionDestination target,Func<string,bool>? launch=null)
    {
        string? uri=target switch {ProjectionDestination.Display=>"ms-settings:display",ProjectionDestination.Receive=>"ms-settings:project",_=>null};
        if(uri==null)return false;
        try
        {
            if(launch!=null)return launch(uri);
            using var process=Process.Start(new ProcessStartInfo(uri){UseShellExecute=true});
            // Shell launch can return null when Windows routes an existing settings window.
            return true;
        }
        catch{return false;}
    }
}
