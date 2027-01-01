using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using SysPulseMonitor.Native;
using SysPulseMonitor.Services;

namespace SysPulseMonitor.UI;

// Screen-only. No remote input, background capture, saved image or unattended session.
internal sealed class LanScreenShareForm : Form
{
    private sealed record ScreenChoice(string Device,Rectangle Bounds)
    {
        public override string ToString()=>$"{Device.Replace(@"\\.\DISPLAY","")} · {Bounds.Width} × {Bounds.Height}";
    }
    private readonly bool _vi,_fixture;
    private readonly ComboBox _address=new(){Dock=DockStyle.Fill,DropDownStyle=ComboBoxStyle.DropDownList};
    private readonly ComboBox _display=new(){Dock=DockStyle.Fill,DropDownStyle=ComboBoxStyle.DropDownList};
    private readonly TextBox _shareCode=new(){Dock=DockStyle.Fill,ReadOnly=true,Multiline=true,WordWrap=true};
    private readonly TextBox _viewCode=new(){Dock=DockStyle.Fill,Multiline=true,WordWrap=true,MaxLength=1024};
    private readonly Button _share=new(),_copy=new(),_view=new(),_stop=new(),_approve=new(),_deny=new(),_fallback=new();
    private readonly Label _status=new(){Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};
    private readonly PictureBox _picture=new(){Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,BackColor=Color.Black};
    private CancellationTokenSource? _session;
    private TaskCompletionSource<bool>? _approval;
    private bool _closing,_sharing,_systemEventsAvailable;
    internal LanScreenShareForm(bool vi,bool projection,bool fixture=false)
    {
        _vi=vi;_fixture=fixture; Text=L(projection?"SysPulse Connect · Chiếu màn hình":"SysPulse Connect · Hỗ trợ từ xa",
            projection?"SysPulse Connect · Screen projection":"SysPulse Connect · Remote assistance");
        Font=new Font("Segoe UI",9.5f);Icon=ThemePalette.LoadAppIcon();StartPosition=FormStartPosition.CenterParent;
        Size=new Size(790,700);MinimumSize=new Size(640,620);MinimizeBox=false;Tag="window";
        var grid=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=9,Padding=new Padding(14),Tag="window"};
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,132));grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        foreach(var height in new[]{38,32,32,62,38,62,38})grid.RowStyles.Add(new RowStyle(SizeType.Absolute,height));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));grid.RowStyles.Add(new RowStyle(SizeType.Absolute,60));
        Span(grid,ConnectDialogLayout.Header(L("Chia sẻ màn hình PC qua LAN / Wi-Fi","Share PC screen over LAN / Wi-Fi")),0);
        grid.Controls.Add(Caption(L("Địa chỉ mạng","LAN address")),0,1);grid.Controls.Add(_address,1,1);
        grid.Controls.Add(Caption(L("Chọn màn hình","Choose display")),0,2);grid.Controls.Add(_display,1,2);
        grid.Controls.Add(Caption(L("Mã chia sẻ","Share code")),0,3);grid.Controls.Add(_shareCode,1,3);
        var shareRow=Row("ScreenShareActions");
        Style(_share,L("Tạo mã chia sẻ","Create share code"),true);Style(_copy,L("Sao chép mã","Copy code"));
        Style(_approve,L("Cho phép xem","Allow viewing"),true);Style(_deny,L("Từ chối","Decline"));
        shareRow.Controls.AddRange(new Control[]{_share,_copy,_approve,_deny});
        Span(grid,shareRow,4);
        grid.Controls.Add(Caption(L("Mã máy chia sẻ","Sharer's code")),0,5);grid.Controls.Add(_viewCode,1,5);
        var viewer=Row("ScreenViewActions");Style(_view,L("Yêu cầu xem","Request viewing"),true);Style(_stop,L("Dừng","Stop"));
        Style(_fallback,L("Công cụ Windows","Windows tools"));
        viewer.Controls.AddRange(new Control[]{_view,_stop,_fallback});Span(grid,viewer,6);
        Span(grid,_picture,7);
        Span(grid,ConnectDialogLayout.Footer(_status),8);Controls.Add(grid);
        ThemePalette.StyleComboBox(_address);ThemePalette.StyleComboBox(_display);
        ActionRowLayout.Apply(shareRow,30);ActionRowLayout.Apply(viewer,30);
        _share.Click+=async (_,_)=>await Share();
        _view.Click+=async (_,_)=>await View();
        _copy.Click+=(_,_)=>{try{if(_shareCode.TextLength>0)Clipboard.SetText(_shareCode.Text);}catch{Status(L("Không sao chép được mã.","Unable to copy code."));}};
        _approve.Click+=(_,_)=>_approval?.TrySetResult(true);
        _deny.Click+=(_,_)=>_approval?.TrySetResult(false);
        _stop.Click+=(_,_)=>Cancel();
        _fallback.Click+=(_,_)=>{if(_session!=null)return;if(projection){using var d=new ProjectionForm(_vi);d.ShowDialog(this);}else{using var d=new AssistanceForm(_vi);d.ShowDialog(this);}};
        FormClosing+=(_,e)=>{if(_session!=null){e.Cancel=true;_closing=true;Cancel();}};
        FormClosed+=(_,_)=>{if(_systemEventsAvailable){SystemEvents.SessionSwitch-=OnSessionSwitch;SystemEvents.SessionEnding-=OnSessionEnding;}ClearPicture();};
        try{SystemEvents.SessionSwitch+=OnSessionSwitch;SystemEvents.SessionEnding+=OnSessionEnding;_systemEventsAvailable=true;}catch{try{SystemEvents.SessionSwitch-=OnSessionSwitch;SystemEvents.SessionEnding-=OnSessionEnding;}catch{}_systemEventsAvailable=false;}
        if(fixture)
        {
            _address.Items.Add(IPAddress.Parse("192.168.1.20"));
            _display.Items.Add(new ScreenChoice("Fixture",new Rectangle(0,0,1280,720)));
        }
        else
        {
            try{_address.Items.AddRange(LanFileTransfer.LocalAddresses().Cast<object>().ToArray());}catch{}
            try{_display.Items.AddRange(Screen.AllScreens.Select(x=>new ScreenChoice(x.DeviceName,x.Bounds)).Cast<object>().ToArray());}catch{}
        }
        if(_address.Items.Count>0)_address.SelectedIndex=0;if(_display.Items.Count>0)_display.SelectedIndex=0;
        ThemePalette.RefreshControlTree(this,true);RoundedChrome.AttachTree(this);
        Status(L("Trên PC chia sẻ: tạo mã, gửi riêng cho PC xem. Chỉ xem; chưa có điều khiển chuột/phím hoặc TV. Cả hai PC có thể dừng.",
                 "On sharing PC: create a code and share it privately with viewing PC. View only; no mouse/keyboard control or TV support. Either PC can stop."));
        SetBusy(false);
        if(!_systemEventsAvailable)Status(L("Không xác minh được giám sát phiên Windows; tính năng chia sẻ bị tạm khóa.","Windows session monitoring unavailable; sharing is disabled."));
        else if(_address.Items.Count==0)Status(L("Chưa có IPv4 mạng riêng; kiểm tra Wi-Fi/LAN. Vẫn có thể nhập mã máy chia sẻ.","No private LAN IPv4 found; check Wi-Fi/LAN. You may still enter a sharer code."));
    }
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);Win32Api.ApplyTitleBarTheme(Handle,!ThemePalette.IsLightMode,true);}
    private string L(string vi,string en)=>_vi?vi:en;
    private static Label Caption(string text)=>new(){Text=text,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};
    private static void Span(TableLayoutPanel p,Control c,int row){p.Controls.Add(c,0,row);p.SetColumnSpan(c,2);}
    private static FlowLayoutPanel Row(string name)=>new(){Name=name,Dock=DockStyle.Fill,WrapContents=true,Margin=Padding.Empty};
    private static void Style(Button b,string text,bool primary=false){b.Text=text;b.AutoSize=true;b.Height=30;b.Margin=new Padding(0,3,8,3);if(primary)ThemePalette.StylePrimaryButton(b);else ThemePalette.StyleNeutralButton(b);}
    private void Status(string value){if(!IsDisposed)_status.Text=value;}
    private void SetBusy(bool active)
    {
        _address.Enabled=_display.Enabled=_share.Enabled=_view.Enabled=_fallback.Enabled=!active;
        _share.Enabled=!active&&_systemEventsAvailable&&_address.Items.Count>0&&_display.Items.Count>0;
        _view.Enabled=!active&&_systemEventsAvailable;
        _viewCode.ReadOnly=active;_copy.Enabled=active&&_sharing&&_shareCode.TextLength>0;
        _approve.Enabled=_deny.Enabled=false;_stop.Enabled=active;
    }
    private void OnSessionSwitch(object? sender,SessionSwitchEventArgs args)
    {
        if(args.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionLogoff or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)Cancel();
    }
    private void OnSessionEnding(object? sender,SessionEndingEventArgs args)=>Cancel();
    private void Cancel(){try{_session?.Cancel();}catch(ObjectDisposedException){}}
    private void ClearPicture(){var old=_picture.Image;_picture.Image=null;old?.Dispose();}
    private Task OnUi(Action action,CancellationToken ct)
    {
        var completion=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if(IsDisposed||ct.IsCancellationRequested)return Task.FromCanceled(ct.IsCancellationRequested?ct:new CancellationToken(true));
        if(!InvokeRequired){try{action();return Task.CompletedTask;}catch(Exception ex){return Task.FromException(ex);}}
        try{BeginInvoke(new Action(()=>{try{ct.ThrowIfCancellationRequested();if(IsDisposed)throw new OperationCanceledException();action();completion.TrySetResult(true);}catch(Exception ex){completion.TrySetException(ex);}}));}
        catch(InvalidOperationException ex){completion.TrySetException(ex);}
        return completion.Task.WaitAsync(ct);
    }
    private async Task<bool> Approve(IPAddress peer,CancellationToken ct)
    {
        var decision=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await OnUi(()=>{_approval=decision;RenderApproval(peer);},ct);
        try{return await decision.Task.WaitAsync(ct);}
        finally{try{await OnUi(()=>{_approval=null;_approve.Enabled=_deny.Enabled=false;},CancellationToken.None);}catch{}}
    }
    private void RenderApproval(IPAddress peer)
    {
        _shareCode.Clear();_copy.Enabled=false;_approve.Enabled=_deny.Enabled=true;
        Status(L($"Máy {peer} yêu cầu xem. Xác minh người xem, đóng nội dung riêng tư trước khi cho phép. Không cho điều khiển.",
            $"PC {peer} requests viewing. Verify the person and close private content before allowing. No remote control."));
    }
    internal void ShowFixtureApproval()
    {
        if(!_fixture)throw new InvalidOperationException("Fixture only");
        SetBusy(true);RenderApproval(IPAddress.Parse("192.168.1.21"));
    }
    private async Task Share()
    {
        if(_fixture||_session!=null||!_systemEventsAvailable||_address.SelectedItem is not IPAddress ip||_display.SelectedItem is not ScreenChoice screen)return;
        if(!NormalDesktop()){Status(L("Không xác minh được màn hình tương tác; chưa chia sẻ.","Interactive desktop unverified; no sharing started."));return;}
        if(screen.Bounds.Width<1||screen.Bounds.Height<1||(long)screen.Bounds.Width*screen.Bounds.Height>16_000_000)
        {Status(L("Màn hình vượt giới hạn xử lý; chọn màn hình nhỏ hơn.","Display exceeds capture bounds; choose a smaller display."));return;}
        await Run(true,async ct=>
        {
            using var host=new LanScreenShare(ip);
            _shareCode.Text=host.Code;_copy.Enabled=true;
            Status(L("Chờ yêu cầu (3 phút). Gửi mã riêng cho máy xem; chưa ghi hình.","Waiting for request (3 minutes). Share code privately; no screen capture yet."));
            await host.ShareAsync(Approve,token=>Task.Run(()=>Capture(screen,token),token),
                ()=>OnUi(()=>{TopMost=true;Text=L("ĐANG CHIA SẺ · SysPulse Connect","SHARING · SysPulse Connect");Status(L("ĐANG CHIA SẺ MÀN HÌNH · chỉ xem · tự dừng sau 15 phút. Bấm Dừng để ngắt ngay.","SHARING SCREEN · view only · ends after 15 minutes. Press Stop to disconnect."));},ct).GetAwaiter().GetResult(),ct);
        });
    }
    private async Task View()
    {
        if(_fixture||_session!=null||!_systemEventsAvailable)return;
        string code=_viewCode.Text.Trim();
        try{LanScreenShare.Decode(code);}catch{Status(L("Mã chia sẻ không hợp lệ; nhập mã SPS1 từ PC chia sẻ.","Invalid share code; enter SPS1 code from sharing PC."));return;}
        await Run(false,async ct=>
        {
            _viewCode.Clear();
            Status(L("Chờ PC chia sẻ xác nhận; chưa nhận hình ảnh.","Awaiting sharing PC approval; no screen received."));
            await LanScreenShare.ViewAsync(code,(bytes,token)=>OnUi(()=>{
                using var stream=new MemoryStream(bytes,false);
                using var decoded=Image.FromStream(stream,false,true);
                if(decoded.Width>LanScreenShare.MaxWidth||decoded.Height>LanScreenShare.MaxHeight)throw new InvalidDataException();
                var image=new Bitmap(decoded);var old=_picture.Image;_picture.Image=image;old?.Dispose();
            },token),()=>OnUi(()=>Status(L("ĐANG XEM · chỉ xem màn hình, không điều khiển · Bấm Dừng để ngắt.","VIEWING · screen only, no control · press Stop to disconnect.")),ct).GetAwaiter().GetResult(),ct);
        });
    }
    private async Task Run(bool share,Func<CancellationToken,Task> action)
    {
        using var cts=new CancellationTokenSource();_session=cts;_sharing=share;SetBusy(true);
        try{await action(cts.Token);Status(L("Phiên đã kết thúc; không lưu hình ảnh.","Session ended; no images saved."));}
        catch(OperationCanceledException){Status(L("Đã dừng hoặc hết thời gian. Không còn chia sẻ.","Stopped or timed out. No active screen sharing."));}
        catch{Status(L("Không kết nối hoặc đã ngắt. Kiểm tra LAN, mã, quyền mạng và xác nhận trên PC chia sẻ.","Connection failed or ended. Check LAN, code, network access and sharer approval."));}
        finally{_session=null;_approval=null;_sharing=false;_shareCode.Clear();_viewCode.Clear();ClearPicture();TopMost=false;Text=L("SysPulse Connect · Chia sẻ màn hình","SysPulse Connect · Screen sharing");SetBusy(false);if(_closing)Close();}
    }

    private static byte[] Capture(ScreenChoice screen,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(!NormalDesktop()||!Screen.AllScreens.Any(x=>x.DeviceName==screen.Device&&x.Bounds==screen.Bounds))throw new IOException("Display/session changed.");
        int w=screen.Bounds.Width,h=screen.Bounds.Height;
        double scale=Math.Min(1,Math.Min(LanScreenShare.MaxWidth/(double)w,LanScreenShare.MaxHeight/(double)h));
        using var original=new Bitmap(w,h,PixelFormat.Format24bppRgb);
        using(var g=Graphics.FromImage(original))g.CopyFromScreen(screen.Bounds.Location,Point.Empty,screen.Bounds.Size,CopyPixelOperation.SourceCopy);
        ct.ThrowIfCancellationRequested();
        using var resized=new Bitmap(Math.Max(1,(int)(w*scale)),Math.Max(1,(int)(h*scale)),PixelFormat.Format24bppRgb);
        using(var g=Graphics.FromImage(resized)){g.InterpolationMode=InterpolationMode.Bilinear;g.DrawImage(original,0,0,resized.Width,resized.Height);}
        using var ms=new MemoryStream();resized.Save(ms,ImageFormat.Jpeg);return ms.ToArray();
    }
    private static bool NormalDesktop()
    {
        if(!OperatingSystem.IsWindows())return false;
        IntPtr desktop=OpenInputDesktop(0,false,1);
        if(desktop==IntPtr.Zero)return false;
        try
        {
            var name=new StringBuilder(256);
            return GetUserObjectInformation(desktop,2,name,name.Capacity*2,out _)&&name.ToString().Equals("Default",StringComparison.OrdinalIgnoreCase);
        }
        finally{CloseDesktop(desktop);}
    }
    [DllImport("user32.dll",SetLastError=true)] private static extern IntPtr OpenInputDesktop(uint flags,bool inherit,uint access);
    [DllImport("user32.dll",SetLastError=true,CharSet=CharSet.Unicode)] private static extern bool GetUserObjectInformation(IntPtr handle,int index,StringBuilder buffer,int bytes,out int needed);
    [DllImport("user32.dll",SetLastError=true)] private static extern bool CloseDesktop(IntPtr desktop);
}
