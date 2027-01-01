using SysPulseMonitor.Services;

namespace SysPulseMonitor.UI;

internal sealed class SystemInventoryPanel : Panel
{
    private static readonly SemaphoreSlim LocalGate=new(1,1),UpdateGate=new(1,1);
    private CancellationTokenSource? _waitCts;
    private readonly Button _cancel;
    private readonly bool _vi;
    private readonly DataGridView _grid;
    private readonly Label _status;
    private readonly Button[] _buttons;
    private bool _busy;
    public SystemInventoryPanel(bool vi)
    {
        _vi=vi; Dock=DockStyle.Fill; BackColor=ThemePalette.BgCard; Tag="card"; Padding=new Padding(10);
        var header=new FlowLayoutPanel{Name="InventoryActions",Dock=DockStyle.Top,AutoSize=true,WrapContents=true,BackColor=Color.Transparent};
        Button Make(string text,Func<bool,InventoryResult> scan,bool update=false) {
            var b=new Button{Text=text,AutoSize=true,Height=32,MinimumSize=new Size(125,32),Margin=new Padding(0,0,6,4)};
            ThemePalette.StyleNeutralButton(b);
            b.Click+=async (_,_)=>await Scan(scan,update?UpdateGate:LocalGate);
            header.Controls.Add(b); return b;
        }
        _buttons=new[]{Make(vi?"Quét trình điều khiển":"Scan drivers",SystemInventoryService.Drivers),Make(vi?"Kiểm tra cập nhật":"Check updates",SystemInventoryService.DriverUpdates,true),Make(vi?"Windows & Office":"Windows & Office",SystemInventoryService.Licenses)};
        _cancel=new Button{Text=vi?"Dừng chờ":"Stop waiting",AutoSize=true,Height=32,Enabled=false,Margin=new Padding(0,0,6,4)};
        ThemePalette.StyleNeutralButton(_cancel);
        _cancel.Click+=(_,_)=>_waitCts?.Cancel();
        header.Controls.Add(_cancel);
        ActionRowLayout.Apply(header,32);
        _status=new Label{Dock=DockStyle.Top,Height=68,Text=vi?"Quét khi cần. Không tự cài hay sửa trình điều khiển hoặc thay đổi kích hoạt.":"Scan on demand. No driver installation or activation changes.",ForeColor=ThemePalette.TextSecondary,TextAlign=ContentAlignment.MiddleLeft};
        _grid=new DataGridView{Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,SelectionMode=DataGridViewSelectionMode.FullRowSelect};
        _grid.Columns.Add("name",vi?"Thiết bị / Sản phẩm":"Device / Product");
        _grid.Columns.Add("kind",vi?"Nguồn / Kênh":"Source / Channel");
        _grid.Columns.Add("version",vi?"Đang cài":"Installed version");
        _grid.Columns.Add("offer",vi?"Gói / chữ ký":"Offered package / signature");
        _grid.Columns.Add("status",vi?"Trạng thái":"Status");
        _grid.Columns[0].FillWeight=145; _grid.Columns[1].FillWeight=110;
        _grid.BackgroundColor=ThemePalette.BgCard; _grid.ForeColor=ThemePalette.TextPrimary;
        ThemePalette.StyleDataGridView(_grid);
        _grid.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        _grid.ColumnHeadersDefaultCellStyle.WrapMode=DataGridViewTriState.True;
        _grid.ColumnHeadersDefaultCellStyle.Padding=new Padding(5,0,5,0);
        Controls.Add(_grid);Controls.Add(_status);Controls.Add(header);
    }
    private async Task Scan(Func<bool,InventoryResult> scan,SemaphoreSlim gate)
    {
        if(_busy||IsDisposed)return;
        if(!await gate.WaitAsync(0)){_status.Text=_vi?"Một lần quét khác vẫn đang chạy.":"Another scan is still running.";return;}
        _busy=true; foreach(var b in _buttons)b.Enabled=false; _cancel.Enabled=true; _grid.Rows.Clear();
        using var wait=new CancellationTokenSource();_waitCts=wait;
        _status.Text=_vi?"Đang kiểm tra...":"Checking...";
        var work=Task.Run(()=>{try{return scan(_vi);}finally{gate.Release();}});
        // Cancellation stops UI waiting only. Privileged OS request is not killed
        // and its gate is held until it returns. Local scans use a separate gate.
        _=work.ContinueWith(t=>{_ = t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
        try {
            var data=await work.WaitAsync(TimeSpan.FromMinutes(3),wait.Token);
            if(IsDisposed)return;
            foreach(var row in data.Rows)_grid.Rows.Add(row.Name,row.Kind,row.Version,row.Offer,row.Status);
            _status.Text=data.Summary;
        }catch(OperationCanceledException){
            if(!IsDisposed)_status.Text=_vi?"Đã dừng chờ. Yêu cầu hệ thống có thể còn chạy nền; chưa xác minh kết quả.":"Stopped waiting; OS request may still finish in background, result unverified.";
        }catch(Exception ex){
            if(!IsDisposed)_status.Text=(_vi?"Chưa xác minh được: ":"Unable to verify: ")+(ex is TimeoutException?(_vi?"Hết thời gian, lần quét nền vẫn đang kết thúc.":"Timed out; background scan is finishing."):FormattingHelper.OperationErrorLabel(ex,_vi));
        }finally { _waitCts=null; _busy=false; if(!IsDisposed){_cancel.Enabled=false;foreach(var b in _buttons)b.Enabled=true;} }
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing)_waitCts?.Cancel();
        base.Dispose(disposing);
    }
}
