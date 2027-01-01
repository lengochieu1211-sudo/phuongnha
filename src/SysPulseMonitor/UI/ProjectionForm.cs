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
        Size=new Size(560,345);MinimumSize=new Size(520,345);MaximizeBox=false;MinimizeBox=false;Tag="window";
        var grid=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=4,Padding=new Padding(14),Tag="window"};
        foreach(var h in new[]{48,106,42,48})grid.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
        grid.Controls.Add(Caption(L("Chiếu lên TV, máy chiếu hoặc PC hỗ trợ Miracast.","Project to a TV, projector or PC that supports Miracast.")),0,0);
        grid.Controls.Add(Caption(L("• Bật chế độ nhận màn hình trên TV.\n• Nhấn Win + K và chọn đúng thiết bị; Win + P chọn kiểu hiển thị.\n• Để ngắt, nhấn Win + K → Ngắt kết nối.\n• Không bật quyền chuột/phím nếu chỉ cần xem.",
          "• Enable screen mirroring on the TV.\n• Press Win + K and choose the device; Win + P sets display mode.\n• To stop, press Win + K → Disconnect.\n• Leave mouse/keyboard permission off for view-only.")),0,1);
        var actions=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty,Tag="window"};
        var display=ButtonFor(L("Cài đặt màn hình","Display settings"),true);
        var receive=ButtonFor(L("Nhận chiếu trên PC","Project to this PC"),false);
        display.Click+=(_,_)=>Open(ProjectionDestination.Display);
        receive.Click+=(_,_)=>Open(ProjectionDestination.Receive);
        actions.Controls.AddRange(new Control[]{display,receive});grid.Controls.Add(actions,0,2);
        _status.Text=L("Chưa kết nối. Windows quản lý lựa chọn thiết bị.","No connection started. Windows manages device selection.");
        grid.Controls.Add(_status,0,3);Controls.Add(grid);
        ThemePalette.RefreshControlTree(this,true);RoundedChrome.AttachTree(this);
    }
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);Win32Api.ApplyTitleBarTheme(Handle,!ThemePalette.IsLightMode,true);}
    private string L(string vi,string en)=>_vi?vi:en;
    private static Label Caption(string s)=>new(){Text=s,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};
    private static Button ButtonFor(string text,bool primary){var b=new Button{Text=text,AutoSize=true,Height=30,Margin=new Padding(0,3,6,3)};if(primary)ThemePalette.StylePrimaryButton(b);else ThemePalette.StyleNeutralButton(b);return b;}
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
