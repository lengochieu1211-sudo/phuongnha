using SysPulseMonitor.Services;

namespace SysPulseMonitor.UI;

internal sealed class SystemInventoryPanel : Panel
{
    private static readonly SemaphoreSlim ScanGate=new(1,1);
    private readonly bool _vi;
    private readonly DataGridView _grid;
    private readonly Label _status;
    private readonly Button[] _buttons;
    private bool _busy;
    public SystemInventoryPanel(bool vi)
    {
        _vi=vi; Dock=DockStyle.Fill; BackColor=ThemePalette.BgCard; Tag="card"; Padding=new Padding(10);
        var header=new FlowLayoutPanel{Dock=DockStyle.Top,Height=41,WrapContents=true,BackColor=Color.Transparent};
        Button Make(string text,Func<bool,InventoryResult> scan) {
            var b=new Button{Text=text,AutoSize=true,Height=32,MinimumSize=new Size(125,32),Margin=new Padding(0,0,6,4)};
            ThemePalette.StyleNeutralButton(b);
            b.Click+=async (_,_)=>await Scan(scan);
            header.Controls.Add(b); return b;
        }
        _buttons=new[]{Make(vi?"Quét driver":"Scan drivers",SystemInventoryService.Drivers),Make(vi?"Kiểm tra cập nhật":"Check updates",SystemInventoryService.DriverUpdates),Make(vi?"Windows & Office":"Windows & Office",SystemInventoryService.Licenses)};
        _status=new Label{Dock=DockStyle.Top,Height=68,Text=vi?"Quét khi cần. Không tự cài hoặc sửa driver; không thay đổi kích hoạt.":"Scan on demand. No driver installation or activation changes.",ForeColor=ThemePalette.TextSecondary,TextAlign=ContentAlignment.MiddleLeft};
        _grid=new DataGridView{Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,SelectionMode=DataGridViewSelectionMode.FullRowSelect};
        _grid.Columns.Add("name",vi?"Thiết bị / Sản phẩm":"Device / Product");
        _grid.Columns.Add("kind",vi?"Nhà cung cấp / Kênh":"Provider / Channel");
        _grid.Columns.Add("version",vi?"Phiên bản":"Version");
        _grid.Columns.Add("status",vi?"Trạng thái":"Status");
        _grid.Columns[0].FillWeight=145; _grid.Columns[1].FillWeight=110;
        _grid.BackgroundColor=ThemePalette.BgCard; _grid.ForeColor=ThemePalette.TextPrimary;
        ThemePalette.StyleDataGridView(_grid);
        Controls.Add(_grid);Controls.Add(_status);Controls.Add(header);
    }
    private async Task Scan(Func<bool,InventoryResult> scan)
    {
        if(_busy||IsDisposed)return;
        if(!await ScanGate.WaitAsync(0)){_status.Text=_vi?"Một lần quét khác vẫn đang chạy.":"Another scan is still running.";return;}
        _busy=true; foreach(var b in _buttons)b.Enabled=false; _grid.Rows.Clear();
        _status.Text=_vi?"Đang kiểm tra...":"Checking...";
        var work=Task.Run(()=>{try{return scan(_vi);}finally{ScanGate.Release();}});
        try {
            var data=await work.WaitAsync(TimeSpan.FromMinutes(3));
            if(IsDisposed)return;
            foreach(var row in data.Rows)_grid.Rows.Add(row.Name,row.Kind,row.Version,row.Status);
            _status.Text=data.Summary;
        }catch(Exception ex){
            if(!IsDisposed)_status.Text=(_vi?"Chưa xác minh được: ":"Unable to verify: ")+(ex is TimeoutException?(_vi?"Hết thời gian, lần quét nền vẫn đang kết thúc.":"Timed out; background scan is finishing."):ex.Message);
        }finally { _busy=false; if(!IsDisposed)foreach(var b in _buttons)b.Enabled=true; }
    }
}
