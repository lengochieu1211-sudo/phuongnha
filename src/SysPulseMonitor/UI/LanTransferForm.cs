using System.Net;
using SysPulseMonitor.Native;
using SysPulseMonitor.Services;

namespace SysPulseMonitor.UI;

internal sealed class LanTransferForm : Form
{
    private readonly bool _vi;
    private readonly ComboBox _ip=new(){DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,Dock=DockStyle.Fill};
    private readonly TextBox _shortCode=new(){ReadOnly=true,BorderStyle=BorderStyle.FixedSingle,Dock=DockStyle.Fill};
    private readonly TextBox _receiveCode=new(){ReadOnly=true,Multiline=true,WordWrap=true,BorderStyle=BorderStyle.FixedSingle,Dock=DockStyle.Fill};
    private readonly TextBox _sendCode=new(){Multiline=true,WordWrap=true,MaxLength=1024,BorderStyle=BorderStyle.FixedSingle,Dock=DockStyle.Fill};
    private readonly TextBox _file=new(){ReadOnly=true,BorderStyle=BorderStyle.FixedSingle,Dock=DockStyle.Fill};
    private readonly Button _receive=new(),_copy=new(),_browse=new(),_send=new(),_stop=new(),_refresh=new(),_qr=new(),_find=new(),_projection=new(),_assistance=new();
    private Form? _qrWindow;
    private LanPeer? _selectedPeer;
    private readonly Label _status=new(){Dock=DockStyle.Fill,AutoEllipsis=false,TextAlign=ContentAlignment.MiddleLeft};
    private readonly ConnectProgress _progress=new(){Dock=DockStyle.Fill};
    private CancellationTokenSource? _busy;
    private bool _closing;
    private long _total;
    private string? _path;
    internal LanTransferForm(bool vi)
    {
        _vi=vi;Text=L("SysPulse Connect · Kết nối LAN","SysPulse Connect · LAN connection");
        Font=new Font("Segoe UI",9.5f);Icon=ThemePalette.LoadAppIcon();StartPosition=FormStartPosition.CenterParent;
        Size=new Size(660,580);MinimumSize=new Size(560,575);Tag="window";
        var grid=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=13,Padding=new Padding(14),Tag="window"};
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,122));grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        foreach(int height in new[]{35,26,34,55,34,37,26,55,34,37,20,52,37})grid.RowStyles.Add(new RowStyle(SizeType.Absolute,height));
        Controls.Add(grid);
        Span(grid,Caption(L("Truyền file LAN · ghép một lần · mã hóa · không ghi đè","LAN file transfer · one-time pairing · encrypted · no overwrite")),0);
        var recvHeader=Caption(L("NHẬN FILE","RECEIVE FILE"));recvHeader.Tag="primary";recvHeader.Font=new Font(Font,FontStyle.Bold);Span(grid,recvHeader,1);
        grid.Controls.Add(Caption(L("Địa chỉ LAN","LAN address")),0,2);grid.Controls.Add(_ip,1,2);
        grid.Controls.Add(Caption(L("Mã ghép phiên","Pairing code")),0,3);grid.Controls.Add(_receiveCode,1,3);
        grid.Controls.Add(Caption(L("Mã ngắn PC","PC short code")),0,4);grid.Controls.Add(_shortCode,1,4);
        var receiveActions=Flow();ButtonStyle(_receive,L("Bắt đầu nhận","Start receiving"),true);ButtonStyle(_copy,L("Sao chép mã","Copy code"));ButtonStyle(_refresh,L("Làm mới mạng","Refresh network"));
        ButtonStyle(_qr,L("Mã QR","QR code"));
        receiveActions.Controls.AddRange(new Control[]{_receive,_copy,_qr,_refresh});Span(grid,receiveActions,5);
        var sendHeader=Caption(L("GỬI FILE","SEND FILE"));sendHeader.Tag="primary";sendHeader.Font=new Font(Font,FontStyle.Bold);Span(grid,sendHeader,6);
        grid.Controls.Add(Caption(L("Mã bên nhận","Receiver code")),0,7);grid.Controls.Add(_sendCode,1,7);
        grid.Controls.Add(Caption(L("Tệp đã chọn","Selected file")),0,8);grid.Controls.Add(_file,1,8);
        var sendActions=Flow();ButtonStyle(_browse,L("Chọn file","Choose file"));ButtonStyle(_send,L("Gửi file","Send file"),true);ButtonStyle(_stop,L("Dừng","Stop"));
        ButtonStyle(_find,L("Tìm thiết bị","Find devices"));
        sendActions.Controls.AddRange(new Control[]{_browse,_send,_stop,_find});Span(grid,sendActions,9);
        Span(grid,_progress,10);Span(grid,ConnectDialogLayout.Footer(_status),11);
        var projectionActions=Flow();ButtonStyle(_projection,L("Chiếu màn hình / TV","Project screen / TV"));
        ButtonStyle(_assistance,L("Hỗ trợ từ xa","Remote assistance"));
        projectionActions.Controls.AddRange(new Control[]{_projection,_assistance});Span(grid,projectionActions,12);
        _ip.DrawMode=DrawMode.OwnerDrawFixed;
        _ip.DrawItem+=(_,e)=>{using var bg=new SolidBrush((e.State&DrawItemState.Selected)!=0?ThemePalette.BgCardHover:ThemePalette.BgInput);e.Graphics.FillRectangle(bg,e.Bounds);if(e.Index>=0)TextRenderer.DrawText(e.Graphics,_ip.GetItemText(_ip.Items[e.Index]),_ip.Font,e.Bounds,ThemePalette.TextPrimary,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);};
        _receive.Click+=async(_,_)=>await Receive();
        _send.Click+=async(_,_)=>await Send();
        _refresh.Click+=(_,_)=>RefreshAdresses();
        _qr.Click+=(_,_)=>ShowPairingQr();
        _find.Click+=async(_,_)=>await FindDevices();
        _projection.Click+=(_,_)=>{if(_busy!=null)return;using var dlg=new ProjectionForm(_vi);dlg.ShowDialog(this);};
        _assistance.Click+=(_,_)=>{if(_busy!=null)return;using var dlg=new AssistanceForm(_vi);dlg.ShowDialog(this);};
        _copy.Click+=(_,_)=>{if(_receiveCode.TextLength!=0)try{Clipboard.SetText(_receiveCode.Text);_status.Text=L("Đã sao chép; chỉ gửi mã cho người tin cậy","Copied; share only with trusted person");}catch{_status.Text=L("Không sao chép được","Clipboard unavailable");}};
        _browse.Click+=(_,_)=>{using var dlg=new OpenFileDialog{CheckFileExists=true,Multiselect=false};if(dlg.ShowDialog(this)==DialogResult.OK){_path=dlg.FileName;_file.Text=Path.GetFileName(_path);}};
        _stop.Click+=(_,_)=>_busy?.Cancel();
        FormClosing+=(_,e)=>{if(_busy!=null){e.Cancel=true;_closing=true;_busy.Cancel();}};
        ThemePalette.RefreshControlTree(this,true);RoundedChrome.AttachTree(this);
        RefreshAdresses();SetBusy(false);
    }
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);Win32Api.ApplyTitleBarTheme(Handle,!ThemePalette.IsLightMode,true);}
    private string L(string vi,string en)=>_vi?vi:en;
    private static Label Caption(string s)=>new(){Text=s,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};
    private static void Span(TableLayoutPanel p,Control c,int row){p.Controls.Add(c,0,row);p.SetColumnSpan(c,2);}
    private static FlowLayoutPanel Flow()=>new(){Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty,Tag="window"};
    private static void ButtonStyle(Button b,string title,bool primary=false){b.Text=title;b.AutoSize=true;b.Height=30;b.Margin=new Padding(0,3,6,3);if(primary)ThemePalette.StylePrimaryButton(b);else ThemePalette.StyleNeutralButton(b);}
    private void RefreshAdresses()
    {
        _ip.Items.Clear();
        try{_ip.Items.AddRange(LanFileTransfer.LocalAddresses().Cast<object>().ToArray());if(_ip.Items.Count>0)_ip.SelectedIndex=0;}
        catch{}
        _status.Text=_ip.Items.Count>0?L("Sẵn sàng · chưa mở phiên nhận","Ready · no receiver running"):L("Chưa có địa chỉ IPv4 LAN riêng","No private LAN IPv4 address");
    }
    private bool Confirm(string message)=>MessageBox.Show(this,message,Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
    private void SetBusy(bool busy)
    {
        _ip.Enabled=_receive.Enabled=_refresh.Enabled=_browse.Enabled=_send.Enabled=!busy;
        _sendCode.ReadOnly=busy;_copy.Enabled=_qr.Enabled=busy&&_receiveCode.TextLength>0;_stop.Enabled=busy;_find.Enabled=_projection.Enabled=_assistance.Enabled=!busy;
    }
    private async Task Run(Func<CancellationToken,Task> op)
    {
        if(_busy!=null)return;
        using var cts=new CancellationTokenSource();_busy=cts;_progress.Value=0;SetBusy(true);
        try{await op(cts.Token);}
        catch(OperationCanceledException){_status.Text=L("Đã dừng hoặc hết thời gian; chưa xác nhận hoàn tất","Stopped or timed out; completion not confirmed");}
        catch{_status.Text=L("Không hoàn tất. Kiểm tra mã, Wi-Fi, quyền mạng, dung lượng và file.","Not completed. Check pairing, Wi-Fi, network permissions, free space and file.");}
        finally{_busy=null;_qrWindow?.Close();_receiveCode.Clear();_shortCode.Clear();SetBusy(false);if(_closing)Close();}
    }
    private IProgress<long> TransferProgress()=>new System.Progress<long>(n=>{if(!IsDisposed&&_busy!=null)_progress.Value=_total>0?(int)Math.Clamp(n*100.0/_total,0,100):0;});
    private async Task Send()
    {
        string? path=_path;string code=_sendCode.Text.Trim();
        if(path==null||!File.Exists(path)||string.IsNullOrWhiteSpace(code)){_status.Text=L("Chọn file và nhập mã bên nhận","Choose file and enter receiver code");return;}
        bool shortMode=!code.StartsWith("SP1:",StringComparison.Ordinal);
        var peer=_selectedPeer;
        try
        {
            if(shortMode)
            {
                if(peer==null){_status.Text=L("Mã ngắn: tìm và chọn thiết bị trước","Short code: find and select a device first");return;}
                LanFileTransfer.FromShortCode(peer,code);
            }
            else
            {
                var ticket=LanFileTransfer.DecodeTicket(code);
                if(peer!=null&&!peer.Matches(ticket)){_status.Text=L("Mã không khớp thiết bị đã chọn; tìm lại hoặc bỏ chọn.","Code does not match selected device; search or clear selection.");return;}
            }
            _total=new FileInfo(path).Length;
        }
        catch{_status.Text=L("Mã hoặc file không hợp lệ","Invalid pairing or file");return;}
        if(_total>LanFileTransfer.MaxFileBytes){_status.Text=L("File vượt 2 GiB","File exceeds 2 GiB");return;}
        if(!Confirm(L($"Gửi {Path.GetFileName(path)} ({_total:N0} byte) đến thiết bị có mã này? Chỉ tiếp tục nếu mã do bên nhận tin cậy cung cấp.",$"Send {Path.GetFileName(path)} ({_total:N0} bytes) to this paired device? Continue only if the code came from the intended recipient.")))return;
        await Run(async ct=>{_status.Text=L("Đang chuẩn bị và gửi; chờ bên nhận xác nhận…","Preparing and sending; waiting for receiver…");if(shortMode)await LanFileTransfer.SendShortAsync(peer!,code,path,TransferProgress(),ct);else await LanFileTransfer.SendAsync(code,path,TransferProgress(),ct);_progress.Value=100;_status.Text=L("Đã gửi; bên nhận xác minh SHA-256","Sent; receiver verified SHA-256");_sendCode.Clear();});
    }
    private async Task Receive()
    {
        if(_ip.SelectedItem is not IPAddress address){_status.Text=L("Chọn địa chỉ LAN riêng","Select private LAN address");return;}
        if(!Confirm(L("Mở phiên nhận một file trong tối đa 5 phút chờ ghép? Chỉ gửi mã cho thiết bị bạn muốn nhận. Có thể cần cho phép mạng riêng trong Windows.","Open one-file receiving session with a 5-minute pairing window? Share code only with intended device. Windows may require private network permission.")))return;
        await Run(async ct=>{
            using var session=new LanReceiveSession(address);
            _receiveCode.Text=LanFileTransfer.EncodeTicket(session.Ticket);
            _shortCode.Text=session.PairingShortCode;
            _copy.Enabled=_qr.Enabled=true;
            _status.Text=L("Đang chờ · SysPulse-","Waiting · SysPulse-")+session.Ticket.CertificateSha256[..8];
            // Optional multicast discovery is best-effort; manual ticket remains available.
            using var advert=CancellationTokenSource.CreateLinkedTokenSource(ct);
            var announcing=Task.Run(async()=>{try{await LanDiscovery.AdvertiseAsync(session.Ticket,advert.Token);}catch{}});
            string? saved;
            try{saved=await session.ReceiveAsync(ApproveOffer,TransferProgress(),ct);}
            finally{advert.Cancel();await announcing;}
            if(saved!=null){_progress.Value=100;_status.Text=L("Đã nhận, xác minh và lưu file","Received, verified and saved");}
            else _status.Text=L("Đã từ chối nhận file","File declined");
        });
    }
    private void ShowPairingQr()
    {
        if(_receiveCode.TextLength==0||_busy==null||_qrWindow!=null)return;
        try
        {
            using var generator=new QRCoder.QRCodeGenerator();
            using var data=generator.CreateQrCode(_receiveCode.Text,QRCoder.QRCodeGenerator.ECCLevel.M);
            using var renderer=new QRCoder.QRCode(data);
            using var bitmap=renderer.GetGraphic(6);
            using var dlg=new Form{Text=L("Mã ghép một lần · chỉ chia sẻ với người tin cậy","One-time pairing · trusted recipient only"),Size=new Size(430,465),StartPosition=FormStartPosition.CenterParent,MinimizeBox=false,MaximizeBox=false,Tag="window"};
            var tip=new Label{Dock=DockStyle.Bottom,Height=44,Text=L("Quét bằng SysPulse Connect hoặc sao chép mã. Không đăng mã công khai.","Scan in SysPulse Connect or copy code. Never publish this code."),TextAlign=ContentAlignment.MiddleCenter};
            var view=new PictureBox{Dock=DockStyle.Fill,Image=bitmap,SizeMode=PictureBoxSizeMode.Zoom,BackColor=Color.White};
            dlg.Controls.Add(view);dlg.Controls.Add(tip);ThemePalette.RefreshControlTree(dlg,true);
            _qrWindow=dlg;dlg.ShowDialog(this);
        }
        catch{_status.Text=L("Không tạo được QR, dùng sao chép mã.","QR unavailable; copy code instead.");}
        finally{_qrWindow=null;}
    }
    private async Task FindDevices()
    {
        if(_ip.SelectedItem is not IPAddress local){_status.Text=L("Chọn địa chỉ LAN riêng","Select private LAN address");return;}
        _selectedPeer=null;
        await Run(async ct=>{
            _status.Text=L("Đang tìm phiên nhận cùng mạng…","Searching active receivers…");
            var peers=await LanDiscovery.FindAsync(local,ct);
            if(_closing)return;
            using var dlg=new Form{Text=L("Thiết bị tìm thấy (chưa xác minh)","Discovered devices (unverified)"),StartPosition=FormStartPosition.CenterParent,Size=new Size(510,300),Tag="window"};
            var list=new ListBox{Dock=DockStyle.Fill,BackColor=ThemePalette.BgInput,ForeColor=ThemePalette.TextPrimary,IntegralHeight=false};
            foreach(var peer in peers)list.Items.Add(peer);
            list.DisplayMember=nameof(LanPeer.Display);
            var hint=new Label{Dock=DockStyle.Top,Height=48,Text=L("Chọn thiết bị, sau đó nhập mã ngắn trên màn hình nhận hoặc mã SP1. Tìm thấy chưa xác minh.","Select a device, then enter the short code shown on its screen or SP1. Discovery is unverified.")};
            var buttons=Flow();buttons.Dock=DockStyle.Bottom;buttons.Height=36;
            var select=new Button();var manual=new Button();ButtonStyle(select,L("Chọn thiết bị","Select peer"),true);ButtonStyle(manual,L("Dùng mã trực tiếp","Use code directly"));
            select.Enabled=false;list.SelectedIndexChanged+=(_,_)=>select.Enabled=list.SelectedItem is LanPeer;
            select.Click+=(_,_)=>{_selectedPeer=list.SelectedItem as LanPeer;dlg.DialogResult=DialogResult.OK;};
            manual.Click+=(_,_)=>{_selectedPeer=null;dlg.Close();};buttons.Controls.AddRange(new Control[]{select,manual});
            dlg.Controls.Add(list);dlg.Controls.Add(hint);dlg.Controls.Add(buttons);ThemePalette.RefreshControlTree(dlg,true);RoundedChrome.AttachTree(dlg);
            dlg.ShowDialog(this);
            _status.Text=_selectedPeer==null?L($"{peers.Count} thiết bị tìm thấy; có thể dùng mã trực tiếp.",$"{peers.Count} devices found; direct code remains available."):_selectedPeer.Display+L(" · nhập mã trên máy nhận"," · enter receiver code");
        });
    }
    private sealed class ConnectProgress:Control
    {
        private int _value;
        public int Value{get=>_value;set{int v=Math.Clamp(value,0,100);if(v==_value)return;_value=v;Invalidate();}}
        public ConnectProgress(){SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint|ControlStyles.UserPaint,true);}
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);var rect=new Rectangle(0,0,Math.Max(1,Width-1),Math.Max(1,Height-1));
            using var bg=new SolidBrush(ThemePalette.BgInput);using var border=new Pen(ThemePalette.BorderSubtle);using var fill=new SolidBrush(ThemePalette.AccentPrimaryBg);
            e.Graphics.FillRectangle(bg,rect);int w=(int)(rect.Width*_value/100.0);if(w>0)e.Graphics.FillRectangle(fill,1,1,Math.Max(0,w-1),Math.Max(0,rect.Height-1));e.Graphics.DrawRectangle(border,rect);
        }
    }
    private Task<string?> ApproveOffer(LanOffer offer,CancellationToken ct)
    {
        var tcs=new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        // UI consent only; sender cannot supply destination path.
        try{BeginInvoke(new Action(()=>{
            if(ct.IsCancellationRequested||_closing||IsDisposed){tcs.TrySetResult(null);return;}
            if(!Confirm(L($"Nhận file {offer.Name} ({offer.Size:N0} byte)?",$"Receive file {offer.Name} ({offer.Size:N0} bytes)?"))){tcs.TrySetResult(null);return;}
            if(ct.IsCancellationRequested){tcs.TrySetResult(null);return;}
            using var dlg=new SaveFileDialog{FileName=offer.Name,OverwritePrompt=false,CheckPathExists=true,AddExtension=false};
            if(dlg.ShowDialog(this)!=DialogResult.OK||ct.IsCancellationRequested){tcs.TrySetResult(null);return;}
            if(File.Exists(dlg.FileName)){_status.Text=L("Không ghi đè file đã có","Existing file not overwritten");tcs.TrySetResult(null);return;}
            _total=offer.Size;_status.Text=L("Đang nhận dữ liệu mã hóa…","Receiving encrypted data…");tcs.TrySetResult(dlg.FileName);
        }));}
        catch{tcs.TrySetResult(null);}
        return tcs.Task;
    }
}
