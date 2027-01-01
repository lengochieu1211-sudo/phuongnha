using SysPulseMonitor.Native;
using SysPulseMonitor.Services;

namespace SysPulseMonitor.UI;

// User-selected native tools own the actual remote session and consent.
internal sealed class AssistanceForm : Form
{
    private readonly bool _vi;
    private readonly Func<AssistanceDestination,AssistanceLaunchResult>? _testLauncher;
    private readonly Label _status=new(){Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};
    private readonly Label _lanInfo,_quickInfo;
    private readonly Button[] _actions;
    private bool _launching;
    internal AssistanceForm(bool vi,Func<AssistanceDestination,AssistanceLaunchResult>? testLauncher=null,AssistanceReadiness? fixture=null)
    {
        _vi=vi;_testLauncher=testLauncher;
        Text=L("SysPulse Connect · Hỗ trợ từ xa","SysPulse Connect · Remote assistance");
        Font=new Font("Segoe UI",9.5f);Icon=ThemePalette.LoadAppIcon();StartPosition=FormStartPosition.CenterParent;
        Size=new Size(670,590);MinimumSize=new Size(570,590);MinimizeBox=false;MaximizeBox=false;Tag="window";
        var grid=ConnectDialogLayout.Root(2);
        grid.Controls.Add(ConnectDialogLayout.Header(L("Nhận hỗ trợ hoặc hỗ trợ người khác","Get help or help someone")),0,0);
        var lan=ConnectDialogLayout.Action(L("Mở hỗ trợ từ xa","Open Remote Assistance"),true);
        var settings=ConnectDialogLayout.Action(L("Cài đặt quyền Windows","Windows access settings"),false);
        var lanSection=ConnectDialogLayout.Section(L("Mạng nội bộ · Windows Remote Assistance","Local network · Windows Remote Assistance"),"",lan,settings);
        _lanInfo=lanSection.Controls.OfType<Label>().Last();
        grid.Controls.Add(lanSection,0,1);
        var quick=ConnectDialogLayout.Action(L("Mở hỗ trợ nhanh","Open Quick Assist"),true);
        var help=ConnectDialogLayout.Action(L("Cài đặt / khắc phục lỗi","Install / troubleshoot"),false);
        var quickSection=ConnectDialogLayout.Section(L("Internet · Microsoft Quick Assist","Internet · Microsoft Quick Assist"),"",quick,help);
        _quickInfo=quickSection.Controls.OfType<Label>().Last();
        grid.Controls.Add(quickSection,0,2);
        _actions=new[]{lan,settings,quick,help};
        lan.Click+=async (_,_)=>await Open(AssistanceDestination.LanInvitation);
        settings.Click+=async (_,_)=>await Open(AssistanceDestination.RemoteSettings);
        quick.Click+=async (_,_)=>await Open(AssistanceDestination.QuickAssist);
        help.Click+=async (_,_)=>await Open(AssistanceDestination.QuickAssistHelp);
        _status.Text=L("Chưa tạo phiên. Không tự mở quyền hoặc kết nối thiết bị.","No session started. No automatic permissions or device connections.");
        grid.Controls.Add(ConnectDialogLayout.Footer(_status),0,3);Controls.Add(grid);
        RefreshReadiness(fixture??AssistanceLauncher.Probe());
        ThemePalette.RefreshControlTree(this,true);RoundedChrome.AttachTree(this);
        Activated+=(_,_)=>{if(_testLauncher==null&&!_launching)RefreshReadiness(AssistanceLauncher.Probe());};
    }
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);Win32Api.ApplyTitleBarTheme(Handle,!ThemePalette.IsLightMode,true);}
    private string L(string vi,string en)=>_vi?vi:en;
    private void RefreshReadiness(AssistanceReadiness data)
    {
        string receive=data.Receiving switch
        {
            AssistanceReceivePolicy.Allowed=>L("đã cho phép nhận","receiving allowed"),
            AssistanceReceivePolicy.Disabled=>L("chưa bật quyền nhận","receiving disabled"),
            AssistanceReceivePolicy.OrganizationBlocked=>L("quyền nhận bị chính sách chặn","receiving blocked by policy"),
            _=>L("chưa xác minh quyền nhận","receiving permission unverified")
        };
        _lanInfo.Text=(data.MsraPresent?L("Có công cụ Windows; ","Windows tool found; "):L("Không tìm thấy công cụ Windows; ","Windows tool not found; "))+receive+".\n"+
            L("Nhận: tạo tệp lời mời trong Windows, gửi riêng mật khẩu. Hỗ trợ: mở tệp đã xác minh. Cùng LAN tin cậy; kết nối không Internet chưa nghiệm thu.",
              "Receive: create an invitation in Windows; share its password separately. Help: open the verified invitation. Trusted LAN; offline operation unverified.");
        _quickInfo.Text=(data.QuickProtocol==true?L("Tìm thấy liên kết mở ứng dụng; chưa xác minh hoạt động.","App launch registration found; operation unverified."):
            L("Chưa xác minh ứng dụng đã cài; có thể cần Microsoft Store.","Installation unverified; Microsoft Store may be needed."))+"\n"+
            L("Cả hai máy cần Internet. Người hỗ trợ lấy mã 6 số; người nhận nhập mã, duyệt xem rồi duyệt điều khiển nếu muốn. Dừng phiên trong ứng dụng.",
              "Both PCs need Internet. Helper gets a six-digit code; receiver enters it and approves viewing, then control if desired. End the session in the app.");
    }
    private async Task Open(AssistanceDestination destination)
    {
        if(_launching)return;
        _launching=true;foreach(var b in _actions)b.Enabled=false;
        _status.Text=L("Đang yêu cầu Windows mở công cụ…","Requesting Windows to open the tool…");
        AssistanceLaunchResult result;
        try{result=_testLauncher!=null?_testLauncher(destination):await AssistanceLauncher.OpenAsync(destination,_vi);}
        catch(Exception ex){result=AssistanceLauncher.FromException(ex);}
        if(IsDisposed)return;
        _launching=false;foreach(var b in _actions)b.Enabled=true;
        _status.Text=result.State switch
        {
            AssistanceLaunchState.Requested=>destination==AssistanceDestination.QuickAssistHelp
                ?L("Đã yêu cầu mở hướng dẫn Microsoft; hãy xem trình duyệt.","Requested Microsoft guidance; check your browser.")
                :destination==AssistanceDestination.RemoteSettings
                    ?L("Đã yêu cầu mở cài đặt Windows. SysPulse chưa thay đổi quyền.","Requested Windows settings. SysPulse has not changed permissions.")
                    :L("Windows đã nhận yêu cầu mở; chưa xác minh cửa sổ hoặc phiên.","Windows accepted the open request; no window or session verified."),
            AssistanceLaunchState.Cancelled=>L("Đã hủy mở công cụ; không tạo phiên.","Opening cancelled; no session started."),
            _=>FailureText(destination,result)
        };
    }
    private string FailureText(AssistanceDestination destination,AssistanceLaunchResult result)
    {
        string reason=result.State switch
        {
            AssistanceLaunchState.Missing=>L("Không tìm thấy công cụ hoặc liên kết ứng dụng.","Tool or app link not found."),
            AssistanceLaunchState.Blocked=>L("Windows hoặc chính sách chặn mở.","Windows or policy blocked opening."),
            _=>L("Không mở được công cụ.","Unable to open the tool.")
        };
        string action=destination switch
        {
            AssistanceDestination.QuickAssist=>L("Nhấn Ctrl + Win + Q; nếu vẫn lỗi, chọn Cài đặt / khắc phục lỗi.","Press Ctrl + Win + Q; if it still fails, select Install / troubleshoot."),
            AssistanceDestination.LanInvitation=>L("Tìm Remote Assistance trong Bắt đầu; kiểm tra quyền nhận trong Windows.","Find Remote Assistance in Start; check receiving permissions in Windows."),
            AssistanceDestination.RemoteSettings=>L("Tìm cho phép lời mời hỗ trợ từ xa trong Bắt đầu.","Search for Allow Remote Assistance invitations in Start."),
            _=>L("Tìm hướng dẫn Quick Assist trên trang hỗ trợ Microsoft.","Find Quick Assist troubleshooting on Microsoft Support.")
        };
        return reason+(result.Code.HasValue?$" ({result.Code})":"")+" "+action;
    }
}
