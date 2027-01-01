using System.Text;
using SysPulseMonitor.Models;
using SysPulseMonitor.Services;

namespace SysPulseMonitor.UI;

internal sealed class DiagnosticsPanel : Panel
{
    private readonly AppSettings _settings;
    private readonly Func<HardwareSnapshot> _getSnapshot;
    private readonly HardwareBaselineMonitor? _baseline;
    private Label? _baselineStatus;
    private DataGridView? _baselineGrid;
    private TextBox? _baselineDetail;
    private Button? _baselineSave,_baselineScan,_baselineAck;
    private FlowLayoutPanel? _flow;
    private CancellationTokenSource? _cpuCts;
    private CancellationTokenSource? _benchCts;
    private bool _disposed;
    private bool _errorsVerified;
    private bool _performanceBusy;

    // Live UI references updated during runs
    private Label _lblHealthGrade = null!;
    private Label _lblHealthSummary = null!;
    private DataGridView _dgvHealth = null!;
    private ComboBox _thermalWindow = null!, _thermalComponent=null!;
    private ThermalHistoryGraph _thermalGraph=null!;
    private Label _thermalMetrics=null!;
    private int _thermalComponentIndex;
    private DateTime _lastThermalUi=DateTime.MinValue;
    private Label _thermalCpu = null!, _thermalGpu = null!, _thermalDrive = null!, _thermalGuidance = null!;
    private int _thermalWindowIndex;
    private DataGridView? _maintenanceGrid;
    private TextBox? _maintenanceDetail;
    private string _maintenanceKey="";
    private DateTime _lastMaintenanceRefresh=DateTime.MinValue;
    private DateTime _lastUpgradeUi=DateTime.MinValue;
    private TextBox? _upgradeDetail;
    private string _lastThermalText = "";
    private Button _btnRunHealth = null!;
    private Button _btnExportDiag = null!;

    private ComboBox _cmbCpuThreads = null!;
    private ComboBox _cmbCpuDuration = null!;
    private NumericUpDown _numCutoffTemp = null!;
    private Button _btnCpuStart = null!;
    private Button _btnCpuStop = null!;
    private ProgressBar _pbCpu = null!;
    private Label _lblCpuResult = null!;

    private ComboBox _cmbDiskDrive = null!;
    private ComboBox _cmbDiskSize = null!;
    private Button _btnRunDisk = null!;
    private Button _btnStopDisk = null!;
    private Label _lblDiskResult = null!;

    private ComboBox _cmbRamSize = null!;
    private Button _btnRunRam = null!;
    private Button _btnStopRam = null!;
    private Label _lblRamResult = null!;

    private Button _btnRunNet = null!;
    private DataGridView _dgvNet = null!;
    private Button _btnScanErrors = null!;
    private DataGridView _dgvErrors = null!;

    private SystemHealthReport? _lastHealthReport;
    private List<SystemErrorEntry> _lastErrors = new();
    private CpuStressProgress? _lastCpuResult;
    private DiskBenchResult? _lastDiskResult;
    private RamTestResult? _lastRamResult;
    private List<NetworkPingTargetResult> _lastNetResults = new();

    public DiagnosticsPanel(AppSettings settings, Func<HardwareSnapshot> getSnapshot,HardwareBaselineMonitor? baseline=null)
    {
        _settings = settings;
        _getSnapshot = getSnapshot;
        _baseline=baseline;
        if(_baseline!=null)_baseline.StateChanged+=RefreshBaselineCard;

        Dock = DockStyle.Fill;
        AutoScroll = true;
        BackColor = ThemePalette.BgWindow;
        Tag = "window";
        Padding = Padding.Empty;

        Resize += (_, _) => AdjustCardWidths();
        VisibleChanged += (_, _) =>
        {
            if (Visible)
            {
                AdjustCardWidths();
                _lastThermalUi=DateTime.MinValue;
                UpdateThermalHistory(_getSnapshot());
                Invalidate();
            }
        };
        RebuildUi();
    }

    private int _lastCardWidth = -1;

    private void AdjustCardWidths()
    {
        if (_flow == null || _flow.IsDisposed) return;
        int avail = ClientSize.Width > 0 ? ClientSize.Width : 900;
        int w = Math.Max(600, avail - SystemInformation.VerticalScrollBarWidth - 36);
        if (w == _lastCardWidth) return;
        _lastCardWidth = w;
        _flow.SuspendLayout();
        foreach (Control c in _flow.Controls)
        {
            c.MinimumSize = new Size(w, 60);
            c.MaximumSize = new Size(w, 0);
            c.Width = w;
            if (c.Controls["cardTitle"] is Control hdr)
                hdr.SendToBack();
            if (c is Panel card && card.Name == "hardwareTestCard")
                LayoutHardwareButtons(card);
        }
        _flow.ResumeLayout(true);
        PerformLayout();
    }

    public void RebuildUi()
    {
        _cpuCts?.Cancel(); _benchCts?.Cancel();
        SuspendLayout();
        BackColor = ThemePalette.BgWindow;
        var oldControls = Controls.Cast<Control>().ToList();
        Controls.Clear();
        _flow = null;
        _lastCardWidth = -1;
        foreach (var c in oldControls)
            c.Dispose();

        bool vi = _settings.IsVietnamese;

        var flow = new FlowLayoutPanel
        {
            Location = new Point(16, 16),
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = ThemePalette.BgWindow,
            Tag = "window",
            Padding = new Padding(0, 0, 0, 24)
        };

        flow.Controls.Add(BuildHealthCard(vi));
        flow.Controls.Add(BuildThermalHistoryCard(vi));
        flow.Controls.Add(BuildMaintenanceCard(vi));
        if(_baseline!=null)flow.Controls.Add(BuildBaselineCard(vi));
        flow.Controls.Add(BuildUpgradeCard(vi));
        flow.Controls.Add(BuildLaptopHardwareCard(vi));
        flow.Controls.Add(BuildCpuStressCard(vi));
        flow.Controls.Add(BuildDiskAndRamCard(vi));
        flow.Controls.Add(BuildNetAndEventLogCard(vi));

        _flow = flow;
        Controls.Add(flow);
        if(_lastNetResults.Count>0)PopulateNetworkGrid();
        PopulateErrorGrid();
        AdjustCardWidths();

        // Populate initial Health summary from current snapshot without blocking UI
        RenderHealthReport(DiagnosticsService.EvaluateSystemHealth(_getSnapshot(), _lastErrors, vi, _settings.UseFahrenheit,errorsVerified:_errorsVerified));
        SetPerformanceButtons();
        _lastThermalText="";_maintenanceKey="";_lastMaintenanceRefresh=DateTime.MinValue;_lastThermalUi=DateTime.MinValue;_lastUpgradeUi=DateTime.MinValue;
        UpdateThermalHistory(_getSnapshot());

        ResumeLayout(true);
    }

    private Panel BuildHealthCard(bool vi)
    {
        var card = CreateCard(vi ? "1. Kiểm tra sức khỏe tổng thể" : "1. Overall system health check");

        var top = new Panel { Dock = DockStyle.Top, Height = 56, BackColor = Color.Transparent };

        _lblHealthGrade = new Label
        {
            Text = "A+",
            Width = 74,
            Dock = DockStyle.Left,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 20f, FontStyle.Bold),
            ForeColor = ThemePalette.AccentEmerald,
            BackColor = ThemePalette.BgButton,
            Tag = "badge-box"
        };

        _lblHealthSummary = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(14, 0, 10, 0),
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            ForeColor = ThemePalette.TextPrimary,
            BackColor = Color.Transparent,
            Tag = "primary",
            Text = vi ? "Nhấn 'Quét sức khỏe toàn diện' để chấm điểm phần cứng & lỗi Windows 30 ngày qua."
                      : "Click 'Run Full Health Check' to evaluate thermals, storage, battery & 30-day Windows errors."
        };

        var btnPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Padding = new Padding(0, 10, 0, 0),
            BackColor = Color.Transparent
        };

        _btnExportDiag = MakeButton(vi ? "Xuất báo cáo TXT" : "Export Report", 128, accent: false);
        _btnExportDiag.Click += (_, _) => ExportDiagnosticsReport();

        _btnRunHealth = MakeButton(vi ? "Quét sức khỏe toàn diện" : "Run Full Health Check", 176, accent: true);
        _btnRunHealth.Click += async (_, _) => await RunFullHealthCheckAsync();

        btnPanel.Controls.Add(_btnExportDiag);
        btnPanel.Controls.Add(_btnRunHealth);
        ActionRowLayout.Apply(btnPanel,32);

        top.Controls.Add(_lblHealthSummary);
        top.Controls.Add(btnPanel);
        top.Controls.Add(_lblHealthGrade);

        _dgvHealth = new DataGridView { Dock = DockStyle.Top, Height = 162 };
        ThemePalette.StyleDataGridView(_dgvHealth);
        _dgvHealth.Columns.Add("Comp", vi ? "Thành phần" : "Component");
        _dgvHealth.Columns.Add("Status", vi ? "Đánh giá" : "Status");
        _dgvHealth.Columns.Add("Detail", vi ? "Chi tiết chẩn đoán" : "Diagnostic Details");
        _dgvHealth.Columns[0].FillWeight = 22;
        _dgvHealth.Columns[1].FillWeight = 14;
        _dgvHealth.Columns[2].FillWeight = 64;

        card.Controls.Add(_dgvHealth);
        card.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8, BackColor = Color.Transparent });
        card.Controls.Add(top);
        return card;
    }

    private Panel BuildThermalHistoryCard(bool vi)
    {
        var card=CreateCard(vi?"Xu hướng nhiệt và bảo trì":"Thermal trends and maintenance");
        card.Name="thermalHistoryCard";
        var select=new FlowLayoutPanel{Name="ThermalSelectors",Dock=DockStyle.Top,AutoSize=true,WrapContents=true,BackColor=Color.Transparent};
        select.Controls.Add(MakeCaption(vi?"Khoảng:":"Window:"));
        _thermalWindow=MakeCombo(vi?new[]{"15 phút","1 giờ","24 giờ"}:new[]{"15 min","1 hour","24 hours"},Math.Clamp(_thermalWindowIndex,0,2),106);
        _thermalWindow.Name="ThermalHistoryWindow";
        select.Controls.Add(_thermalWindow);
        select.Controls.Add(MakeCaption(vi?"Thành phần:":"Component:"));
        _thermalComponent=MakeCombo(vi?new[]{"CPU","GPU","Ổ nóng nhất"}:new[]{"CPU","GPU","Hottest drive"},Math.Clamp(_thermalComponentIndex,0,2),118);
        _thermalComponent.Name="ThermalHistoryComponent";
        select.Controls.Add(_thermalComponent);
        ActionRowLayout.Apply(select,30);
        _thermalWindow.SelectedIndexChanged+=(_,_)=>{_thermalWindowIndex=_thermalWindow.SelectedIndex;_lastThermalUi=DateTime.MinValue;UpdateThermalHistory(_getSnapshot());};
        _thermalComponent.SelectedIndexChanged+=(_,_)=>{_thermalComponentIndex=_thermalComponent.SelectedIndex;_lastThermalUi=DateTime.MinValue;UpdateThermalHistory(_getSnapshot());};
        var note=new Label{Text=vi?"Số đo theo phút trong phiên; đường ngắt tại khoảng thiếu mẫu. Vạch vàng/đỏ: ngưỡng cài đặt.":"Minute samples from this session; gaps break lines. Yellow/red: configured thresholds.",
            Dock=DockStyle.Top,Height=30,ForeColor=ThemePalette.TextSecondary,Tag="secondary"};
        Label Row(string name,int height)=>new(){Name=name,Dock=DockStyle.Top,Height=height,Padding=new Padding(0,2,0,2),BackColor=Color.Transparent,ForeColor=ThemePalette.TextPrimary,Tag="primary"};
        _thermalCpu=Row("ThermalHistoryCPU",23);_thermalGpu=Row("ThermalHistoryGPU",23);_thermalDrive=Row("ThermalHistoryDrive",23);
        _thermalGraph=new ThermalHistoryGraph{Name="ThermalHistoryGraph",Dock=DockStyle.Top,Height=145};
        _thermalMetrics=Row("ThermalHistoryMetrics",73);
        _thermalGuidance=Row("ThermalMaintenanceAdvice",62);_thermalGuidance.Tag="secondary";_thermalGuidance.ForeColor=ThemePalette.TextSecondary;
        card.Controls.Add(_thermalGuidance);card.Controls.Add(_thermalMetrics);card.Controls.Add(_thermalGraph);
        card.Controls.Add(_thermalDrive);card.Controls.Add(_thermalGpu);card.Controls.Add(_thermalCpu);
        card.Controls.Add(note);card.Controls.Add(select);
        return card;
    }

    internal void UpdateThermalHistory(HardwareSnapshot snap)
    {
        if(!Visible)return;
        UpdateMaintenance(snap);
        if(_upgradeDetail!=null&&!_upgradeDetail.IsDisposed&&DateTime.UtcNow-_lastUpgradeUi>=TimeSpan.FromSeconds(30))
        {
            _lastUpgradeUi=DateTime.UtcNow;
            string info=UpgradeAdvisor.Describe(snap,_settings.IsVietnamese);
            if(_upgradeDetail.Text!=info)_upgradeDetail.Text=info;
        }
        if(_thermalWindow is null||_thermalWindow.IsDisposed||_thermalCpu is null)return;
        var now=DateTime.UtcNow;
        if(now-_lastThermalUi<TimeSpan.FromSeconds(3))return;
        _lastThermalUi=now;
        bool vi=_settings.IsVietnamese;
        bool f=_settings.UseFahrenheit;
        bool fresh=SensorBridgeProtocol.IsFreshSample(snap.Timestamp,now);
        int minutes=new[]{15,60,1440}[Math.Clamp(_thermalWindowIndex,0,2)];
        string Row(string name,ThermalObservation? trend)=>$"{name} · {ThermalAdviser.Status(trend,vi,fresh)}";
        string cpu=Row("CPU",snap.CpuThermal),gpu=Row("GPU",snap.GpuThermal),drive=Row(vi?"Ổ nóng nhất":"Hottest drive",snap.DriveThermal);
        var selected=new[]{snap.CpuThermal,snap.GpuThermal,snap.DriveThermal}[Math.Clamp(_thermalComponentIndex,0,2)];
        string component=new[]{"CPU","GPU","drive"}[Math.Clamp(_thermalComponentIndex,0,2)];
        string metrics=ThermalAdviser.WindowMetrics(selected,minutes,vi,f);
        if(selected?.WarningThresholdC>0)metrics+="\n"+(vi?"Ngưỡng vàng / đỏ: ":"Yellow / red thresholds: ")+FormattingHelper.FormatTemp(selected.WarningThresholdC,f)+" / "+FormattingHelper.FormatTemp(selected.CriticalThresholdC,f);
        if(component=="drive"&&!string.IsNullOrWhiteSpace(snap.DriveThermalName))metrics=snap.DriveThermalName+" · "+metrics;
        string advice=(vi?"Khuyến nghị: ":"Recommendation: ")+ThermalAdviser.Recommendation(selected,vi,component,fresh);
        string key=cpu+"\n"+gpu+"\n"+drive+"\n"+metrics+"\n"+advice;
        if(key!=_lastThermalText){_lastThermalText=key;_thermalCpu.Text=cpu;_thermalGpu.Text=gpu;_thermalDrive.Text=drive;_thermalMetrics.Text=metrics;_thermalGuidance.Text=advice;}
        _thermalGraph.SetData(selected,minutes,vi,f,now);
    }

    private Panel BuildMaintenanceCard(bool vi)
    {
        var card=CreateCard(vi?"Đánh giá bảo trì phần cứng":"Hardware maintenance assessment");
        card.Name="maintenanceEvidenceCard";
        _maintenanceGrid=new DataGridView {Dock=DockStyle.Top,Height=218,Name="MaintenanceEvidenceGrid",SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false};
        ThemePalette.StyleDataGridView(_maintenanceGrid);
        _maintenanceGrid.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCells;
        _maintenanceGrid.DefaultCellStyle.WrapMode=DataGridViewTriState.True;
        _maintenanceGrid.Columns.Add("Component",vi?"Thành phần":"Component");
        _maintenanceGrid.Columns.Add("Level",vi?"Đánh giá":"Assessment");
        _maintenanceGrid.Columns.Add("Evidence",vi?"Dữ liệu đo được":"Measured evidence");
        _maintenanceGrid.Columns.Add("Action",vi?"Khuyến nghị":"Recommendation");
        _maintenanceGrid.Columns[0].FillWeight=14;_maintenanceGrid.Columns[1].FillWeight=16;
        _maintenanceGrid.Columns[2].FillWeight=33;_maintenanceGrid.Columns[3].FillWeight=37;
        _maintenanceDetail=new TextBox{Name="MaintenanceEvidenceDetail",Dock=DockStyle.Top,Height=112,Multiline=true,ReadOnly=true,WordWrap=true,ScrollBars=ScrollBars.Vertical,
            BackColor=ThemePalette.BgInput,ForeColor=ThemePalette.TextPrimary,AccessibleName=vi?"Chi tiết dữ liệu và hướng dẫn bảo trì":"Full maintenance evidence and guidance"};
        _maintenanceGrid.SelectionChanged+=(_,_)=>ShowMaintenanceDetail();
        _maintenanceGrid.CurrentCellChanged+=(_,_)=>ShowMaintenanceDetail();
        card.Controls.Add(_maintenanceDetail);card.Controls.Add(_maintenanceGrid);return card;
    }
    private void ShowMaintenanceDetail()
    {
        if(_maintenanceDetail==null||_maintenanceDetail.IsDisposed||_maintenanceGrid==null)return;
        bool vi=_settings.IsVietnamese;
        var row=_maintenanceGrid.CurrentRow?.Tag as MaintenanceFinding;
        string text=row==null?(vi?"Chọn một dòng để xem đầy đủ dữ liệu và khuyến nghị.":"Select a row for full evidence and guidance."):
            $"{row.Component} · {MaintenanceAdvisor.LevelLabel(row.Level,vi)}\r\n{(vi?"Dữ liệu đo được":"Evidence")}: {row.Evidence}\r\n{(vi?"Khuyến nghị":"Recommendation")}: {row.NextStep}";
        if(_maintenanceDetail.Text!=text){_maintenanceDetail.Text=text;_maintenanceDetail.SelectionStart=0;_maintenanceDetail.ScrollToCaret();}
    }

    private void UpdateMaintenance(HardwareSnapshot snap)
    {
        if(_maintenanceGrid==null||_maintenanceGrid.IsDisposed||!Visible)return;
        var now=DateTime.UtcNow;
        if(now-_lastMaintenanceRefresh<TimeSpan.FromSeconds(5))return;
        _lastMaintenanceRefresh=now;
        bool vi=_settings.IsVietnamese;
        var findings=MaintenanceAdvisor.Assess(snap,vi,_settings.UseFahrenheit,DateTime.UtcNow);
        string key=string.Join("\n",findings.Select(x=>$"{x.Key}|{x.Level}|{x.Evidence}|{x.NextStep}"));
        if(_maintenanceKey==key)return;
        _maintenanceKey=key;
        string? selection=(_maintenanceGrid.CurrentRow?.Tag as MaintenanceFinding)?.Key;
        int firstVisible=_maintenanceGrid.FirstDisplayedScrollingRowIndex;
        _maintenanceGrid.SuspendLayout();
        try
        {
            _maintenanceGrid.Rows.Clear();
            foreach(var r in findings)
            {
                int i=_maintenanceGrid.Rows.Add(r.Component,MaintenanceAdvisor.LevelLabel(r.Level,vi),r.Evidence,r.NextStep);
                var line=_maintenanceGrid.Rows[i];line.Tag=r;
                line.Cells[2].ToolTipText=r.Evidence;line.Cells[3].ToolTipText=r.NextStep;
                _maintenanceGrid.Rows[i].Cells[1].Style.ForeColor=r.Level>=MaintenanceLevel.Warning?ThemePalette.AccentRose:r.Level==MaintenanceLevel.Unverified||r.Level==MaintenanceLevel.Monitor?ThemePalette.AccentAmber:ThemePalette.AccentEmerald;
            }
            if(_maintenanceGrid.Rows.Count>0)
            {
                var selected=_maintenanceGrid.Rows.Cast<DataGridViewRow>().FirstOrDefault(x=>(x.Tag as MaintenanceFinding)?.Key==selection)??_maintenanceGrid.Rows[0];
                _maintenanceGrid.CurrentCell=selected.Cells[0];
                if(firstVisible>=0&&firstVisible<_maintenanceGrid.Rows.Count)_maintenanceGrid.FirstDisplayedScrollingRowIndex=firstVisible;
            }
        }
        finally{_maintenanceGrid.ResumeLayout();}
        ShowMaintenanceDetail();
    }

    private Panel BuildUpgradeCard(bool vi)
    {
        var card=CreateCard(vi?"Tư vấn nâng cấp phần cứng":"Hardware upgrade advice");card.Name="HardwareUpgradeCard";
        _upgradeDetail=new TextBox{Name="UpgradeEvidenceDetail",Dock=DockStyle.Top,Multiline=true,ReadOnly=true,WordWrap=true,ScrollBars=ScrollBars.Vertical,Height=270,
            BackColor=ThemePalette.BgInput,ForeColor=ThemePalette.TextPrimary,AccessibleName=vi?"Dữ liệu và tư vấn nâng cấp":"Upgrade evidence and advice",Text=UpgradeAdvisor.Describe(_getSnapshot(),vi)};
        card.Controls.Add(_upgradeDetail);return card;
    }
    private Panel BuildBaselineCard(bool vi)
    {
        var card=CreateCard(vi?"Theo dõi thay đổi phần cứng":"Hardware change watch");
        card.Name="HardwareBaselineCard";
        var buttons=new FlowLayoutPanel{Name="HardwareBaselineActions",Dock=DockStyle.Top,AutoSize=true,WrapContents=true,BackColor=Color.Transparent};
        _baselineScan=MakeButton(vi?"Quét thiết bị":"Scan devices",122,true);
        _baselineSave=MakeButton(vi?"Lưu / cập nhật mốc":"Save / update baseline",162,false);
        _baselineAck=MakeButton(vi?"Đánh dấu đã xem":"Acknowledge",132,false);
        _baselineScan.Name="BaselineScan";_baselineSave.Name="BaselineSave";_baselineAck.Name="BaselineAcknowledge";
        _baselineScan.Click+=(_,_)=>{_baseline!.RequestScan();_baseline.Tick(DateTime.UtcNow);};
        _baselineSave.Click+=(_,_)=>{
            if(!_baseline!.CanSave){_baseline.RequestScan();_baseline.Tick(DateTime.UtcNow);return;}
            if(MessageBox.Show(this,vi?"Lưu cấu hình đã xác minh làm mốc mới? Các nhóm chưa xác minh vẫn giữ mốc cũ; thao tác này không thay đổi phần cứng.": "Save the verified inventory as the new baseline? Unverified categories retain the previous baseline; no hardware changes.",
                "SysPulse",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)_baseline!.SaveCurrentBaseline();};
        _baselineAck.Click+=(_,_)=>_baseline!.Acknowledge();
        buttons.Controls.AddRange(new Control[]{_baselineScan,_baselineSave,_baselineAck});
        ActionRowLayout.Apply(buttons,32);
        var note=new Label{Dock=DockStyle.Top,Height=40,ForeColor=ThemePalette.TextSecondary,Tag="secondary",
            Text=vi?"Lưu mốc một lần để tự kiểm tra khi mở máy. Chỉ cảnh báo thay đổi được xác minh qua hai lần quét; không theo dõi USB mặc định, không kết luận mất cắp.":"Save a baseline once for automatic checks at startup. Changes require two scans; USB excluded by default, no theft verdict."};
        _baselineStatus=new Label{Name="BaselineStatus",Dock=DockStyle.Top,Height=62,ForeColor=ThemePalette.TextPrimary,Tag="primary"};
        _baselineGrid=new DataGridView{Name="BaselineChanges",Dock=DockStyle.Top,Height=96,ReadOnly=true};
        ThemePalette.StyleDataGridView(_baselineGrid);_baselineGrid.DefaultCellStyle.WrapMode=DataGridViewTriState.True;
        _baselineGrid.Columns.Add("Kind",vi?"Thành phần":"Component");_baselineGrid.Columns.Add("Change",vi?"Thay đổi":"Change");
        _baselineGrid.Columns.Add("Before",vi?"Mốc cũ":"Previous");_baselineGrid.Columns.Add("After",vi?"Hiện tại":"Current");
        _baselineGrid.Columns[0].FillWeight=16;_baselineGrid.Columns[1].FillWeight=16;_baselineGrid.Columns[2].FillWeight=34;_baselineGrid.Columns[3].FillWeight=34;
        _baselineDetail=new TextBox{Name="BaselineChangeDetail",Dock=DockStyle.Top,Height=86,Multiline=true,ReadOnly=true,WordWrap=true,ScrollBars=ScrollBars.Vertical,
            BackColor=ThemePalette.BgInput,ForeColor=ThemePalette.TextPrimary,AccessibleName=vi?"Chi tiết phần cứng trước và sau":"Full old and new hardware details"};
        _baselineGrid.SelectionChanged+=(_,_)=>ShowBaselineDetail();
        _baselineGrid.CurrentCellChanged+=(_,_)=>ShowBaselineDetail();
        card.Controls.Add(_baselineDetail);card.Controls.Add(_baselineGrid);card.Controls.Add(_baselineStatus);card.Controls.Add(note);card.Controls.Add(buttons);
        RefreshBaselineCard();return card;
    }
    private string KindLabel(string kind,bool vi)=>HardwareBaselineComparer.KindLabel(kind,vi);
    private void RefreshBaselineCard()
    {
        if(_baseline==null||_baselineGrid==null||_baselineGrid.IsDisposed||_baselineStatus==null)return;
        bool vi=_settings.IsVietnamese;
        var baseline=_baseline.Baseline;var scan=_baseline.Current;
        bool fresh=HardwareBaselineComparer.IsFreshScan(scan?.ScannedUtc,_baseline.Error!=null,DateTime.UtcNow);
        _baselineGrid.Columns[3].HeaderText=fresh?(vi?"Hiện tại":"Current"):(vi?"Lần quét trước":"Last scan");
        string status=baseline==null?(vi?"Chưa lưu mốc phần cứng.":"No hardware baseline saved."):
            (vi?$"Mốc: {baseline.SavedUtc.ToLocalTime():dd/MM/yyyy HH:mm}":$"Baseline: {baseline.SavedUtc.ToLocalTime():yyyy-MM-dd HH:mm}");
        if(_baseline.Busy)status+=vi?" · Đang quét…":" · Scanning…";
        if(scan!=null)
        {
            string missing=string.Join(", ",HardwareBaselineComparer.RequiredKinds.Where(k=>!scan.CompleteKinds.Contains(k)).Select(k=>KindLabel(k,vi)));
            status+=(vi?$" · Quét {scan.ScannedUtc.ToLocalTime():HH:mm}; {(fresh?"đã xác minh":"đã đọc trước đó")} {scan.CompleteKinds.Count}/5 nhóm.":$" · Scan {scan.ScannedUtc.ToLocalTime():HH:mm}; {scan.CompleteKinds.Count}/5 categories {(fresh?"verified":"previously read")}.");
            if(!fresh)status+=vi?"\nCấu hình hiện tại chưa xác minh; quét lại.":"\nCurrent inventory unverified; scan again.";
            if(missing.Length>0)status+=(vi?"\nChưa xác minh: ":"\nUnverified: ")+missing;
            if(_baseline.ConfirmedChanges.Count>0)status+=vi?$"\n{(fresh?"Thay đổi đã đối chiếu":"Thay đổi trước đây")}: {_baseline.ConfirmedChanges.Count}":$"\n{(fresh?"Confirmed inventory differences":"Previously recorded differences")}: {_baseline.ConfirmedChanges.Count}";
        }
        if(_baseline.Error!=null)status+=vi?"\nKhông đọc/lưu được mốc hoặc lần quét.":"\nBaseline or scan unavailable.";
        _baselineStatus.Text=status;
        _baselineStatus.Height=Math.Clamp(20*(status.Count(c=>c=='\n')+2)+8,62,128);
        _baselineScan!.Enabled=!_baseline.Busy;
        _baselineSave!.Enabled=_baseline.CanSave;
        _baselineAck!.Enabled=_baseline.ConfirmedChanges.Count>0;
        _baselineGrid.Rows.Clear();
        foreach(var change in _baseline.ConfirmedChanges)
        {
            string label=change.Change switch{"Changed"=>vi?"Khác mốc":"Changed","Added"=>vi?"Thêm":"Added",_=>vi?"Thiếu":"Missing"};
            int i=_baselineGrid.Rows.Add(KindLabel(change.Kind,vi),label,change.Before?.Display??"--",change.After?.Display??"--");
            _baselineGrid.Rows[i].Cells[2].ToolTipText=change.Before?.Display??"--";_baselineGrid.Rows[i].Cells[3].ToolTipText=change.After?.Display??"--";
        }
        _baselineGrid.Height=Math.Clamp(_baselineGrid.ColumnHeadersHeight+Math.Max(1,_baselineGrid.Rows.Count)*_baselineGrid.RowTemplate.Height+8,68,158);
        ShowBaselineDetail();
    }
    private void ShowBaselineDetail()
    {
        if(_baselineDetail==null||_baselineDetail.IsDisposed||_baselineGrid==null)return;
        bool vi=_settings.IsVietnamese;var row=_baselineGrid.CurrentRow;
        _baselineDetail.Visible=row!=null;
        if(row==null)return;
        string text=$"{row.Cells[0].Value} · {row.Cells[1].Value}\r\n{(vi?"Mốc cũ":"Previous")}: {row.Cells[2].Value}\r\n{_baselineGrid.Columns[3].HeaderText}: {row.Cells[3].Value}";
        if(_baselineDetail.Text!=text){_baselineDetail.Text=text;_baselineDetail.SelectionStart=0;_baselineDetail.ScrollToCaret();}
    }

    private Panel BuildLaptopHardwareCard(bool vi)
    {
        var card = CreateCard(vi ? "2. Kiểm tra màn hình, bàn phím, chuột và loa" : "2. Interactive hardware tests (display, keyboard, mouse, audio)");

        card.Name = "hardwareTestCard";
        card.AutoSize = false;
        var flow = new FlowLayoutPanel
        {
            Name = "hardwareTestButtons",
            Dock = DockStyle.Top,
            AutoSize = false,
            WrapContents = true,
            BackColor = Color.Transparent
        };

        var btnPixel = MakeButton(vi ? "Kiểm tra màn hình" : "Display Dead-Pixel Test", 232, accent: true);
        btnPixel.Click += (_, _) =>
        {
            using var dlg = new DeadPixelTestForm(_settings.IsVietnamese);
            dlg.ShowDialog(FindForm());
        };

        var btnKb = MakeButton(vi ? "Kiểm tra bàn phím" : "Keyboard & Chatter Test", 214, accent: true);
        btnKb.Click += (_, _) =>
        {
            using var dlg = new KeyboardTestForm(_settings.IsVietnamese);
            dlg.ShowDialog(FindForm());
        };

        var btnMouse = MakeButton(vi ? "Kiểm tra chuột (Hz)" : "Mouse & Polling Rate (Hz)", 208, accent: true);
        btnMouse.Click += (_, _) =>
        {
            using var dlg = new MouseTestForm(_settings.IsVietnamese);
            dlg.ShowDialog(FindForm());
        };

        var btnLeft = MakeButton(vi ? "Kiểm tra loa trái (L)" : "Speaker Left (L)", 132, accent: false);
        btnLeft.Click += async (_, _) =>
        {
            btnLeft.Enabled = false;
            await AudioTestHelper.PlayChannelAsync(left: true, right: false);
            if (!btnLeft.IsDisposed) btnLeft.Enabled = true;
        };

        var btnRight = MakeButton(vi ? "Kiểm tra loa phải (R)" : "Speaker Right (R)", 136, accent: false);
        btnRight.Click += async (_, _) =>
        {
            btnRight.Enabled = false;
            await AudioTestHelper.PlayChannelAsync(left: false, right: true);
            if (!btnRight.IsDisposed) btnRight.Enabled = true;
        };

        var btnSweep = MakeButton(vi ? "Kiểm tra loa stereo" : "Stereo Audio Sweep", 164, accent: false);
        btnSweep.Click += async (_, _) =>
        {
            btnSweep.Enabled = false;
            await AudioTestHelper.PlayChannelAsync(left: true, right: true, sweep: true);
            if (!btnSweep.IsDisposed) btnSweep.Enabled = true;
        };

        var btnBatReport = MakeButton(vi ? "Báo cáo pin Windows (HTML)" : "Windows Battery Report (HTML)", 198, accent: false);
        btnBatReport.Click += async (_, _) =>
        {
            btnBatReport.Enabled = false;
            string outPath = Path.Combine(Path.GetTempPath(), $"SysPulse-BatteryReport-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.html");
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var (ok, msg) = await DiagnosticsService.GenerateWindowsBatteryReportAsync(outPath, cts.Token);
            if (!btnBatReport.IsDisposed) btnBatReport.Enabled = true;
            if (ok)
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(outPath) { UseShellExecute = true }); } catch { }
            }
            else
            {
                MessageBox.Show(
                    vi ? $"Không thể tạo Battery Report (máy bàn không có pin hoặc thiếu quyền):\n{msg}" : $"Could not generate Battery Report:\n{msg}",
                    "SysPulse Monitor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };

        var btnSmartDeep = MakeButton(vi ? "Quét S.M.A.R.T. Sâu (Giờ chạy/Lỗi)" : "Deep S.M.A.R.T. (Hours/Errors)", 224, accent: false);
        btnSmartDeep.Click += async (_, _) =>
        {
            btnSmartDeep.Enabled = false;
            var details = await Task.Run(HardwareMonitorService.ReadDeepSmartDetails);
            if (!btnSmartDeep.IsDisposed) btnSmartDeep.Enabled = true;
            if (details.Count == 0)
            {
                MessageBox.Show(
                    vi ? "Không đọc được bộ đếm S.M.A.R.T. sâu (hãy chạy với quyền quản trị để đọc đầy đủ)." : "No deep S.M.A.R.T. counters available (elevate to Administrator for full access).",
                    "SysPulse Monitor", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var sb = new StringBuilder();
            foreach (var d in details)
            {
                sb.AppendLine($"• {d.DriveName}");
                sb.AppendLine(vi
                    ? $"  Giờ hoạt động: {(d.PowerOnHours.HasValue ? $"{d.PowerOnHours:N0} giờ (~{d.PowerOnHours.Value / 24.0:0.#} ngày)" : "--")}  |  Nhiệt: {(d.TemperatureC.HasValue ? $"{d.TemperatureC}°C" : "--")}  |  Hao mòn: {(d.WearPercent.HasValue ? $"{d.WearPercent}%" : "--")}"
                    : $"  Power-On Hours: {(d.PowerOnHours.HasValue ? $"{d.PowerOnHours:N0} h (~{d.PowerOnHours.Value / 24.0:0.#} d)" : "--")}  |  Temp: {(d.TemperatureC.HasValue ? $"{d.TemperatureC}°C" : "--")}  |  Wear: {(d.WearPercent.HasValue ? $"{d.WearPercent}%" : "--")}");
                sb.AppendLine(vi
                    ? $"  Lỗi đọc: {d.ReadErrorsTotal?.ToString("N0") ?? "--"}  |  Lỗi ghi: {d.WriteErrorsTotal?.ToString("N0") ?? "--"}  |  Lỗi không sửa được: {d.ReadErrorsUncorrected?.ToString("N0") ?? "--"}"
                    : $"  Read Errors: {d.ReadErrorsTotal?.ToString("N0") ?? "--"}  |  Write Errors: {d.WriteErrorsTotal?.ToString("N0") ?? "--"}  |  Uncorrected: {d.ReadErrorsUncorrected?.ToString("N0") ?? "--"}");
                sb.AppendLine();
            }
            MessageBox.Show(sb.ToString().TrimEnd(), vi ? "Chi tiết S.M.A.R.T. Ổ cứng" : "Deep Storage S.M.A.R.T. Reliability", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };

        flow.Controls.AddRange(new Control[] { btnPixel, btnKb, btnMouse, btnLeft, btnRight, btnSweep, btnBatReport, btnSmartDeep });
        card.Controls.Add(flow);
        ActionRowLayout.Apply(flow,32);
        card.Resize += (_, _) => LayoutHardwareButtons(card);
        LayoutHardwareButtons(card);
        return card;
    }

    // A wrapping button group must grow the host, not rely on the preferred
    // size of a docked AutoSize panel measured before its final width.
    private static void LayoutHardwareButtons(Panel card)
    {
        if (card.Controls["hardwareTestButtons"] is not FlowLayoutPanel buttons ||
            card.Controls["cardTitle"] is not Label title || card.Width < 100) return;
        int available = Math.Max(1, card.ClientSize.Width - card.Padding.Horizontal - buttons.Padding.Horizontal);
        int used = 0, row = 0, required = buttons.Padding.Vertical;
        foreach (Control button in buttons.Controls)
        {
            int width = button.Width + button.Margin.Horizontal;
            int height = button.Height + button.Margin.Vertical;
            if (used > 0 && used + width > available)
            {
                required += row;
                used = 0; row = 0;
            }
            used += width;
            row = Math.Max(row, height);
        }
        required += row;
        if (buttons.Height != required) buttons.Height = required;
        int total = card.Padding.Vertical + title.Height + required;
        if (card.Height != total) card.Height = total;
    }

    private Panel BuildCpuStressCard(bool vi)
    {
        var card = CreateCard(vi ? "3. Đo hiệu năng và kiểm tra quá nhiệt CPU" : "3. CPU Stress Test, Quick Benchmark & Thermal Safety Check");

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, BackColor = Color.Transparent };

        int maxThreads = Math.Max(1, Environment.ProcessorCount);
        _cmbCpuThreads = MakeCombo(new[] { $"1 ({(vi ? "Đơn nhân" : "Single")})", $"{Math.Max(1, maxThreads / 2)} {(vi ? "luồng" : "threads")}", $"{maxThreads} ({(vi ? "Toàn bộ luồng" : "All threads")})" }, 2, 165);
        _cmbCpuDuration = MakeCombo(new[] { "15s", "30s", "60s", "180s" }, 1, 80);

        _numCutoffTemp = new NumericUpDown
        {
            Minimum = 75,
            Maximum = 95,
            Value = 92,
            Width = 62,
            BackColor = ThemePalette.BgInput,
            ForeColor = ThemePalette.TextPrimary,
            Font = new Font("Segoe UI", 9f),
            Margin = new Padding(4, 5, 10, 4)
        };

        _btnCpuStart = MakeButton(vi ? "▶ Kiểm tra tải CPU" : "▶ Start CPU Stress", 154, accent: true);
        _btnCpuStart.Click += async (_, _) => await StartCpuStressAsync();

        _btnCpuStop = MakeButton(vi ? "■ Dừng ngay" : "■ Stop", 96, accent: false);
        _btnCpuStop.Enabled = false;
        _btnCpuStop.Click += (_, _) => _cpuCts?.Cancel();

        bar.Controls.Add(MakeCaption(vi ? "Số luồng:" : "Threads:"));
        bar.Controls.Add(_cmbCpuThreads);
        bar.Controls.Add(MakeCaption(vi ? "Thời lượng:" : "Duration:"));
        bar.Controls.Add(_cmbCpuDuration);
        bar.Controls.Add(MakeCaption(vi ? "Tự ngắt nếu ≥ (°C):" : "Cutoff ≥ (°C):"));
        bar.Controls.Add(_numCutoffTemp);
        bar.Controls.Add(_btnCpuStart);
        bar.Controls.Add(_btnCpuStop);
        ActionRowLayout.Apply(bar,32);

        _pbCpu = new ProgressBar { Dock = DockStyle.Top, Height = 10, Maximum = 100, Style = ProgressBarStyle.Continuous };
        _lblCpuResult = new Label
        {
            Dock = DockStyle.Top,
            Height = 36,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold),
            ForeColor = ThemePalette.AccentCyan,
            BackColor = Color.Transparent,
            Tag = "accent",
            Text = vi ? "Sẵn sàng kiểm tra độ ổn định CPU, phát hiện tụt xung (Thermal Throttling) & tự ngắt an toàn nếu quá nhiệt."
                      : "Ready to test CPU stability, Thermal Throttling & cooling performance (automatic overheat cutoff)."
        };

        card.Controls.Add(_lblCpuResult);
        card.Controls.Add(_pbCpu);
        card.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 6, BackColor = Color.Transparent });
        card.Controls.Add(bar);
        return card;
    }

    private Panel BuildDiskAndRamCard(bool vi)
    {
        var card = CreateCard(vi ? "4. Đo tốc độ ổ cứng và kiểm tra RAM" : "4. Storage Speed Benchmark (SSD / NVMe / HDD) & RAM Bandwidth Test");

        var split = new TableLayoutPanel { Dock = DockStyle.Top, Height = 152, ColumnCount = 2, RowCount = 1, BackColor = Color.Transparent };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54f));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46f));

        // Left: Disk Benchmark
        var diskBox = new Panel { Dock = DockStyle.Fill, BackColor = ThemePalette.BgAltRow, Tag = "altrow", Padding = new Padding(12), Margin = new Padding(0, 0, 10, 0) };
        var dBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, BackColor = Color.Transparent };

        var drives = DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable).Select(d => d.Name.TrimEnd('\\')).ToArray();
        if (drives.Length == 0) drives = new[] { "C:" };
        _cmbDiskDrive = MakeCombo(drives, 0, 74);
        _cmbDiskSize = MakeCombo(new[] { "64 MB", "128 MB", "256 MB" }, 1, 86);
        _btnRunDisk = MakeButton(vi ? "Đo tốc độ ổ đĩa" : "Benchmark Drive", 136, accent: true);
        _btnRunDisk.Click += async (_, _) => await RunDiskBenchAsync();

        dBar.Controls.Add(MakeCaption(vi ? "Ổ:" : "Drive:"));
        dBar.Controls.Add(_cmbDiskDrive);
        dBar.Controls.Add(_cmbDiskSize);
        dBar.Controls.Add(_btnRunDisk);
        _btnStopDisk=MakeButton(vi?"Dừng":"Stop",70,accent:false);_btnStopDisk.Enabled=false;
        _btnStopDisk.Click+=(_,_)=>_benchCts?.Cancel();
        dBar.Controls.Add(_btnStopDisk);
        ActionRowLayout.Apply(dBar,32);

        _lblDiskResult = new Label
        {
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold),
            ForeColor = ThemePalette.TextPrimary,
            BackColor = Color.Transparent,
            Tag = "primary",
            Padding = new Padding(0, 6, 0, 0),
            Text = vi ? "Đo đọc/ghi tuần tự (MB/s), truy cập ngẫu nhiên 4K (IOPS) và nhiệt độ đỉnh của SSD/HDD."
                      : "Measures Sequential Read/Write (MB/s), Random 4K (IOPS) & peak SSD/HDD temperature."
        };

        diskBox.Controls.Add(_lblDiskResult);
        diskBox.Controls.Add(dBar);

        // Right: RAM Test
        var ramBox = new Panel { Dock = DockStyle.Fill, BackColor = ThemePalette.BgAltRow, Tag = "altrow", Padding = new Padding(12) };
        var rBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, BackColor = Color.Transparent };

        _cmbRamSize = MakeCombo(new[] { "64 MB", "128 MB", "256 MB" }, 1, 86);
        _btnRunRam = MakeButton(vi ? "Kiểm tra RAM" : "Test RAM", 122, accent: true);
        _btnRunRam.Click += async (_, _) => await RunRamTestAsync();

        rBar.Controls.Add(MakeCaption(vi ? "Khối kiểm tra:" : "Block:"));
        rBar.Controls.Add(_cmbRamSize);
        rBar.Controls.Add(_btnRunRam);
        _btnStopRam=MakeButton(vi?"Dừng":"Stop",70,accent:false);_btnStopRam.Enabled=false;
        _btnStopRam.Click+=(_,_)=>_benchCts?.Cancel();
        rBar.Controls.Add(_btnStopRam);
        ActionRowLayout.Apply(rBar,32);

        _lblRamResult = new Label
        {
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold),
            ForeColor = ThemePalette.TextPrimary,
            BackColor = Color.Transparent,
            Tag = "primary",
            Padding = new Padding(0, 6, 0, 0),
            Text = vi ? "Kiểm tra mẫu bit 0xAA / 0x55 / XOR & đo băng thông Đọc / Ghi / Sao chép RAM (GB/s)."
                      : "Runs 0xAA / 0x55 / XOR bit-integrity check & measures Read / Write / Copy bandwidth (GB/s)."
        };

        ramBox.Controls.Add(_lblRamResult);
        ramBox.Controls.Add(rBar);

        split.Controls.Add(diskBox, 0, 0);
        split.Controls.Add(ramBox, 1, 0);
        card.Controls.Add(split);
        return card;
    }

    private Panel BuildNetAndEventLogCard(bool vi)
    {
        var card = CreateCard(vi ? "5. Kiểm tra mạng và nhật ký lỗi Windows (30 ngày)" : "5. Network Ping / Jitter Test & Windows Crash / Hardware Event Log (30d)");

        var split = new TableLayoutPanel { Dock = DockStyle.Top, Height = 220, ColumnCount = 2, RowCount = 1, BackColor = Color.Transparent };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46f));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54f));

        // Left: Network Ping
        var netPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = new Padding(0, 0, 10, 0) };
        var netHdr = new Panel { Dock = DockStyle.Top, Height = 34, BackColor = Color.Transparent };
        _btnRunNet = MakeButton(vi ? "Đo độ trễ và dao động" : "Run Ping & Jitter Test", 168, accent: true);
        _btnRunNet.Dock = DockStyle.Left;
        _btnRunNet.Click += async (_, _) => await RunNetworkTestAsync();
        netHdr.Controls.Add(_btnRunNet);

        _dgvNet = new DataGridView { Dock = DockStyle.Fill };
        ThemePalette.StyleDataGridView(_dgvNet);
        _dgvNet.Columns.Add("Host", vi ? "Máy chủ" : "Target");
        _dgvNet.Columns.Add("Avg", vi?"Trễ TB":"Mean ping");
        _dgvNet.Columns.Add("Jitter", vi?"Dao động":"Jitter");
        _dgvNet.Columns.Add("Loss", vi?"Mất gói":"Loss");
        _dgvNet.Columns[0].FillWeight = 42;
        _dgvNet.Columns[1].FillWeight = 22;
        _dgvNet.Columns[2].FillWeight = 20;
        _dgvNet.Columns[3].FillWeight = 16;

        netPanel.Controls.Add(_dgvNet);
        netPanel.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 6, BackColor = Color.Transparent });
        netPanel.Controls.Add(netHdr);

        // Right: Windows Event Log Crash / WHEA / Disk Errors
        var errPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
        var errHdr = new Panel { Dock = DockStyle.Top, Height = 34, BackColor = Color.Transparent };
        _btnScanErrors = MakeButton(vi ? "Quét lỗi BSOD / WHEA / Ổ cứng" : "Scan BSOD / WHEA / Disk Logs", 215, accent: true);
        _btnScanErrors.Dock = DockStyle.Left;
        _btnScanErrors.Click += async (_, _) => await RunErrorScanAsync();
        errHdr.Controls.Add(_btnScanErrors);

        _dgvErrors = new DataGridView { Dock = DockStyle.Fill };
        ThemePalette.StyleDataGridView(_dgvErrors);
        _dgvErrors.Columns.Add("Time", vi ? "Thời gian" : "Time");
        _dgvErrors.Columns.Add("Cat", vi ? "Loại lỗi" : "Category");
        _dgvErrors.Columns.Add("Desc", vi ? "Chi tiết" : "Detail");
        _dgvErrors.Columns[0].FillWeight = 24;
        _dgvErrors.Columns[1].FillWeight = 28;
        _dgvErrors.Columns[2].FillWeight = 48;

        errPanel.Controls.Add(_dgvErrors);
        errPanel.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 6, BackColor = Color.Transparent });
        errPanel.Controls.Add(errHdr);

        split.Controls.Add(netPanel, 0, 0);
        split.Controls.Add(errPanel, 1, 0);
        card.Controls.Add(split);
        return card;
    }

    private async Task RunFullHealthCheckAsync()
    {
        bool vi = _settings.IsVietnamese;
        _btnRunHealth.Enabled = false;
        _lblHealthSummary.Text = vi ? "Đang quét cảm biến phần cứng & nhật ký lỗi Windows 30 ngày..." : "Scanning hardware sensors & 30-day Windows logs...";
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            _errorsVerified=false;_lastErrors.Clear();
            _lastErrors = await DiagnosticsService.ScanWindowsHardwareErrorsAsync(cts.Token);
            _errorsVerified=true;
            if (_disposed || _dgvHealth.IsDisposed) return;
            PopulateErrorGrid();
            var report = DiagnosticsService.EvaluateSystemHealth(_getSnapshot(), _lastErrors, _settings.IsVietnamese, _settings.UseFahrenheit,errorsVerified:_errorsVerified);
            RenderHealthReport(report);
        }
        catch (Exception ex)
        {
            if (!_disposed && !_lblHealthSummary.IsDisposed)
                _lblHealthSummary.Text = (vi ? "Lỗi khi quét: " : "Scan error: ") + FormattingHelper.OperationErrorLabel(ex,_settings.IsVietnamese);
        }
        finally
        {
            if (!_disposed && !_btnRunHealth.IsDisposed) _btnRunHealth.Enabled = true;
        }
    }

    private void RenderHealthReport(SystemHealthReport report)
    {
        _lastHealthReport = report;
        bool vi = _settings.IsVietnamese;
        _lblHealthGrade.Text = report.Grade;
        _lblHealthGrade.ForeColor = report.HasCritical ? ThemePalette.AccentRose : !report.IsComplete ? ThemePalette.AccentAmber : report.Score >= 85 ? ThemePalette.AccentEmerald : report.Score >= 70 ? ThemePalette.AccentAmber : ThemePalette.AccentRose;
        _lblHealthSummary.Text = $"{report.DisplayScore}  —  {report.Summary}";

        _dgvHealth.Rows.Clear();
        foreach (var item in report.Items)
        {
            string st = item.Status switch
            {
                "OK" => vi ? "✓ Tốt" : "✓ OK",
                "Warn" => vi ? "⚠ Lưu ý" : "⚠ Warning",
                "Unknown" => vi ? "Chưa xác minh" : "Unverified",
                _ => vi ? "✕ Nghiêm trọng" : "✕ Critical"
            };
            int idx = _dgvHealth.Rows.Add(item.Component, st, item.Detail);
            _dgvHealth.Rows[idx].Cells[1].Style.ForeColor = item.Status == "OK" ? ThemePalette.AccentEmerald
                : item.Status is "Warn" or "Unknown" ? ThemePalette.AccentAmber : ThemePalette.AccentRose;
        }
    }

    private void SetPerformanceButtons()
    {
        if(_disposed)return;
        foreach(var b in new[]{_btnCpuStart,_btnRunDisk,_btnRunRam})if(b!=null&&!b.IsDisposed)b.Enabled=!_performanceBusy;
        if(!_performanceBusy)
            foreach(var b in new[]{_btnCpuStop,_btnStopDisk,_btnStopRam})if(b!=null&&!b.IsDisposed)b.Enabled=false;
    }
    internal bool PerformanceTestRunning=>_performanceBusy;
    private bool BeginPerformance()
    {
        if(_performanceBusy||_disposed)return false;
        _performanceBusy=true;SetPerformanceButtons();return true;
    }
    private void EndPerformance(){_performanceBusy=false;SetPerformanceButtons();}

    private async Task StartCpuStressAsync()
    {
        bool vi = _settings.IsVietnamese;
        if(!BeginPerformance())return;
        _lastCpuResult=null;
        _cpuCts?.Cancel();
        _cpuCts?.Dispose();
        _cpuCts = new CancellationTokenSource();

        int maxT = Math.Max(1, Environment.ProcessorCount);
        int threads = _cmbCpuThreads.SelectedIndex switch { 0 => 1, 1 => Math.Max(1, maxT / 2), _ => maxT };
        int duration = _cmbCpuDuration.SelectedIndex switch { 0 => 15, 1 => 30, 2 => 60, _ => 180 };
        float cutoff = (float)_numCutoffTemp.Value;

        _btnCpuStart.Enabled = false;
        _btnCpuStop.Enabled = true;
        _pbCpu.Value = 0;

        var prog = new Progress<CpuStressProgress>(p =>
        {
            if (_disposed || _pbCpu.IsDisposed) return;
            _pbCpu.Value = Math.Clamp((int)Math.Round(p.ElapsedSeconds * 100.0 / Math.Max(1, p.TargetSeconds)), 0, 100);
            string tempStr = FormattingHelper.FormatTemp(p.CurrentTempC, _settings.UseFahrenheit);
            string peakStr = FormattingHelper.FormatTemp(p.PeakTempC, _settings.UseFahrenheit);
            string clkStr = p.PeakClockMhz.HasValue ? $" • Max {FormattingHelper.FormatClock(p.PeakClockMhz)}" : "";
            string pwrStr = p.PeakPowerW.HasValue ? $" • {p.PeakPowerW:0.#}W" : "";
            string throtStr = p.ThermalThrottlingDetected
                ? (vi ? " • ⚠ TỤT XUNG NHIỆT" : " • ⚠ THROTTLING")
                : "";
            if(p.SensorUnavailable || p.Cancelled)
            {
                _lblCpuResult.ForeColor=ThemePalette.AccentAmber;
                _lblCpuResult.Text=p.SensorUnavailable?(vi?"Đã dừng an toàn: thiếu dữ liệu nhiệt độ CPU.":"Safety stop: CPU temperature unavailable."):(vi?"Đã hủy kiểm tra CPU.":"CPU test cancelled.");
                return;
            }
            _lblCpuResult.ForeColor = (p.OverheatStopped || p.ThermalThrottlingDetected) ? ThemePalette.AccentRose : ThemePalette.AccentCyan;
            _lblCpuResult.Text = p.OverheatStopped
                ? (vi ? $"⚠ ĐÃ TỰ NGẮT AN TOÀN! CPU chạm ngưỡng {tempStr} (Đỉnh: {peakStr}) • Điểm: {p.EstimatedScore:N0}"
                      : $"⚠ THERMAL SAFETY STOP! CPU reached {tempStr} (Peak: {peakStr}) • Score: {p.EstimatedScore:N0}")
                : (vi ? $"{(p.Completed ? "✓ Hoàn tất" : "Đang chạy")} {p.ElapsedSeconds}/{p.TargetSeconds}s ({threads} luồng) • Điểm: {p.EstimatedScore:N0} • Nhiệt: {tempStr} (Đỉnh: {peakStr}){clkStr}{pwrStr}{throtStr}"
                      : $"{(p.Completed ? "✓ Completed" : "Running")} {p.ElapsedSeconds}/{p.TargetSeconds}s ({threads}T) • Score: {p.EstimatedScore:N0} • Temp: {tempStr} (Peak: {peakStr}){clkStr}{pwrStr}{throtStr}");
        });

        try
        {
            _lastCpuResult = await DiagnosticsService.RunCpuStressAsync(
                threads,
                duration,
                () =>
                {
                    var snap=_getSnapshot();var cpu=snap.Cpu;
                    var age=DateTime.Now-snap.Timestamp;
                    // If telemetry has stopped updating, never run a blind stress test.
                    return (age.TotalMilliseconds > Math.Max(3000,_settings.RefreshIntervalMs*2.5) || age.TotalMilliseconds< -1000 ? null : cpu.PackageTempC, cpu.CurrentClockMhz, cpu.PackagePowerW);
                },
                cutoff,
                prog,
                _cpuCts.Token);
        }
        catch(Exception ex)
        {
            if(!_disposed && !_lblCpuResult.IsDisposed)_lblCpuResult.Text=(_settings.IsVietnamese?"Lỗi kiểm tra CPU: ":"CPU test error: ")+FormattingHelper.OperationErrorLabel(ex,_settings.IsVietnamese);
        }
        finally
        {
            if (!_disposed && !_btnCpuStart.IsDisposed)
            {
                _btnCpuStart.Enabled = true;
                _btnCpuStop.Enabled = false;
            }
            EndPerformance();
        }
    }

    private async Task RunDiskBenchAsync()
    {
        bool vi = _settings.IsVietnamese;
        if(!BeginPerformance())return;
        _lastDiskResult=null;
        _benchCts?.Cancel();
        _benchCts?.Dispose();
        _benchCts = new CancellationTokenSource();

        string drive = _cmbDiskDrive.SelectedItem?.ToString() ?? "C:";
        int sizeMb = _cmbDiskSize.SelectedIndex switch { 0 => 64, 1 => 128, _ => 256 };

        _btnRunDisk.Enabled = false; _btnStopDisk.Enabled=true;
        _lblDiskResult.ForeColor = ThemePalette.AccentCyan;
        var prog = new Progress<string>(msg => { if (!_disposed && !_lblDiskResult.IsDisposed) _lblDiskResult.Text = DiagnosticsService.LocalizeProgress(msg,_settings.IsVietnamese); });

        try
        {
            var res = await DiagnosticsService.RunDiskBenchmarkAsync(
                drive, sizeMb, () => _getSnapshot().HottestDriveTempC, prog, _benchCts.Token, _settings.DiskTempAlertC);
            _lastDiskResult = res;
            if (!_disposed && !_lblDiskResult.IsDisposed)
            {
                _lblDiskResult.ForeColor = ThemePalette.AccentEmerald;
                string tempDelta = res.StartTempC.HasValue && res.PeakTempC.HasValue
                    ? $"  •  {(vi?"Nhiệt ổ cao nhất":"Hottest drive")}: {FormattingHelper.FormatTemp(res.StartTempC, _settings.UseFahrenheit)} → {FormattingHelper.FormatTemp(res.PeakTempC, _settings.UseFahrenheit)}"
                    : "";
                _lblDiskResult.Text = vi
                    ? $"Seq Đọc: {res.SeqReadMbPerSec:0.0} MB/s  |  Ghi: {res.SeqWriteMbPerSec:0.0} MB/s\r\n4K Đọc: {res.Rand4KReadMbPerSec:0.0} MB/s ({res.Rand4KReadIops:N0} IOPS)  |  Ghi: {res.Rand4KWriteMbPerSec:0.0} MB/s{tempDelta}"
                    : $"Seq Read: {res.SeqReadMbPerSec:0.0} MB/s  |  Write: {res.SeqWriteMbPerSec:0.0} MB/s\r\n4K Read: {res.Rand4KReadMbPerSec:0.0} MB/s ({res.Rand4KReadIops:N0} IOPS)  |  Write: {res.Rand4KWriteMbPerSec:0.0} MB/s{tempDelta}";
            }
        }
        catch (OperationCanceledException)
        {
            if (!_disposed && !_lblDiskResult.IsDisposed)
            {
                _lblDiskResult.ForeColor = ThemePalette.AccentAmber;
                _lblDiskResult.Text = vi ? "Đã hủy đo tốc độ ổ đĩa." : "Drive benchmark cancelled.";
            }
        }
        catch (Exception ex)
        {
            if (!_disposed && !_lblDiskResult.IsDisposed)
            {
                _lblDiskResult.ForeColor = ThemePalette.AccentRose;
                _lblDiskResult.Text = FormattingHelper.OperationErrorLabel(ex,_settings.IsVietnamese);
            }
        }
        finally
        {
            EndPerformance();
        }
    }

    private async Task RunRamTestAsync()
    {
        bool vi = _settings.IsVietnamese;
        int requestedMb = _cmbRamSize.SelectedIndex switch { 0 => 64, 1 => 128, _ => 256 };
        var mem=_getSnapshot().Memory;
        if(mem.TotalGb<=0 || mem.AvailableGb*1024 < requestedMb*2+512)
        {
            _lblRamResult.Text=vi?"RAM khả dụng chưa đủ cho khối kiểm tra và vùng dự phòng.":"Insufficient verified available RAM for test buffers and reserve.";
            return;
        }
        if(!BeginPerformance())return;
        _lastRamResult=null;
        _benchCts?.Cancel();
        _benchCts?.Dispose();
        _benchCts = new CancellationTokenSource();

        int sizeMb = _cmbRamSize.SelectedIndex switch { 0 => 64, 1 => 128, _ => 256 };
        _btnRunRam.Enabled = false;_btnStopRam.Enabled=true;
        _lblRamResult.ForeColor = ThemePalette.AccentCyan;
        var prog = new Progress<string>(msg => { if (!_disposed && !_lblRamResult.IsDisposed) _lblRamResult.Text = DiagnosticsService.LocalizeProgress(msg,_settings.IsVietnamese); });

        try
        {
            var res = await DiagnosticsService.RunRamTestAsync(sizeMb, prog, _benchCts.Token);
            _lastRamResult = res;
            if (!_disposed && !_lblRamResult.IsDisposed)
            {
                _lblRamResult.ForeColor = res.Passed ? ThemePalette.AccentEmerald : ThemePalette.AccentRose;
                string verdict = res.Passed ? (vi ? "✓ Không thấy lỗi trong khối đã thử" : "✓ No errors in tested block") : (vi?$"✕ {res.ErrorCount} lỗi!":$"✕ {res.ErrorCount} errors!");
                _lblRamResult.Text = vi
                    ? $"{verdict} ({res.TestedMb} MB)\r\nGhi: {res.WriteGbPerSec:0.0} GB/s  |  Đọc: {res.ReadGbPerSec:0.0} GB/s  |  Copy: {res.CopyGbPerSec:0.0} GB/s"
                    : $"{verdict} ({res.TestedMb} MB)\r\nWrite: {res.WriteGbPerSec:0.0} GB/s  |  Read: {res.ReadGbPerSec:0.0} GB/s  |  Copy: {res.CopyGbPerSec:0.0} GB/s";
            }
        }
        catch (OperationCanceledException)
        {
            if (!_disposed && !_lblRamResult.IsDisposed)
            {
                _lblRamResult.ForeColor = ThemePalette.AccentAmber;
                _lblRamResult.Text = vi ? "Đã hủy kiểm tra RAM." : "RAM test cancelled.";
            }
        }
        catch (Exception ex)
        {
            if (!_disposed && !_lblRamResult.IsDisposed)
            {
                _lblRamResult.ForeColor = ThemePalette.AccentRose;
                _lblRamResult.Text = FormattingHelper.OperationErrorLabel(ex,_settings.IsVietnamese);
            }
        }
        finally
        {
            EndPerformance();
        }
    }

    private async Task RunNetworkTestAsync()
    {
        bool vi = _settings.IsVietnamese;
        _btnRunNet.Enabled = false;
        _dgvNet.Rows.Clear();
        _dgvNet.Rows.Add(vi ? "Đang đo độ trễ..." : "Pinging targets...", "...", "...", "...");
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            _lastNetResults = await DiagnosticsService.RunNetworkDiagnosticAsync(null, cts.Token);
            if (_disposed || _dgvNet.IsDisposed) return;
            PopulateNetworkGrid();
        }
        catch (OperationCanceledException)
        {
            if (!_disposed && !_dgvNet.IsDisposed)
            {
                _dgvNet.Rows.Clear();
                _dgvNet.Rows.Add(_settings.IsVietnamese ? "Hết thời gian chờ" : "Timed out", "--", "--", "--");
            }
        }
        catch (Exception ex)
        {
            if (!_disposed && !_dgvNet.IsDisposed)
            {
                _dgvNet.Rows.Clear();
                _dgvNet.Rows.Add(_settings.IsVietnamese?"Không đo được mạng":"Network test unavailable", "--", "--", "--");
            }
        }
        finally
        {
            if (!_disposed && !_btnRunNet.IsDisposed) _btnRunNet.Enabled = true;
        }
    }

    private void PopulateNetworkGrid()
    {
        if(_disposed||_dgvNet.IsDisposed)return;
        bool vi=_settings.IsVietnamese;_dgvNet.Rows.Clear();
        foreach(var r in _lastNetResults)
        {
            int idx=_dgvNet.Rows.Add($"{DiagnosticsService.NetworkTargetLabel(r.Name,vi)} ({r.Host})",r.AvgMs.HasValue?$"{r.AvgMs:0.#} ms":vi?"Hết giờ":"Timeout",r.JitterMs.HasValue?$"{r.JitterMs:0.#} ms":"--",$"{r.LossPercent:0}%");
            _dgvNet.Rows[idx].Cells[3].Style.ForeColor=r.LossPercent==0?ThemePalette.AccentEmerald:ThemePalette.AccentRose;
        }
    }
    private async Task RunErrorScanAsync()
    {
        bool vi = _settings.IsVietnamese;
        _btnScanErrors.Enabled = false;
        _dgvErrors.Rows.Clear();
        _dgvErrors.Rows.Add("...", vi ? "Đang quét..." : "Scanning...", "wevtutil System Event Log");
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            _errorsVerified=false;_lastErrors.Clear();
            _lastErrors = await DiagnosticsService.ScanWindowsHardwareErrorsAsync(cts.Token);
            _errorsVerified=true;
            if (_disposed || _dgvErrors.IsDisposed) return;
            PopulateErrorGrid();
            RenderHealthReport(DiagnosticsService.EvaluateSystemHealth(_getSnapshot(), _lastErrors, _settings.IsVietnamese, _settings.UseFahrenheit,errorsVerified:_errorsVerified));
        }
        catch (Exception ex)
        {
            if (!_disposed && !_dgvErrors.IsDisposed)
            {
                _dgvErrors.Rows.Clear();
                _dgvErrors.Rows.Add("--", _settings.IsVietnamese ? "Chưa xác minh" : "Unverified", _settings.IsVietnamese?"Không đọc được nhật ký Windows.":"Unable to read Windows event log.");
            }
        }
        finally
        {
            if (!_disposed && !_btnScanErrors.IsDisposed) _btnScanErrors.Enabled = true;
        }
    }

    private void PopulateErrorGrid()
    {
        if (_disposed || _dgvErrors.IsDisposed) return;
        bool vi = _settings.IsVietnamese;
        _dgvErrors.Rows.Clear();
        if(!_errorsVerified){_dgvErrors.Rows.Add("--",vi?"Chưa xác minh":"Unverified",vi?"Chưa đọc được nhật ký Windows.":"Windows event log has not been verified.");return;}
        if (_lastErrors.Count == 0)
        {
            int idx = _dgvErrors.Rows.Add("--", vi ? "✓ Sạch lỗi" : "✓ Clean",
                vi ? "Không có lỗi BSOD, sập nguồn 41, WHEA hay lỗi ổ cứng trong 30 ngày qua."
                   : "No BSOD, Kernel-Power 41, WHEA or disk errors in the last 30 days.");
            _dgvErrors.Rows[idx].Cells[1].Style.ForeColor = ThemePalette.AccentEmerald;
            return;
        }

        foreach (var err in _lastErrors)
        {
            var localized=DiagnosticsService.EventLabel(err,vi);
            int idx = _dgvErrors.Rows.Add(err.TimeText, localized.Category, localized.Summary);
            _dgvErrors.Rows[idx].Cells[1].Style.ForeColor = err.Category.Contains("BSOD") ? ThemePalette.AccentRose : ThemePalette.AccentAmber;
        }
    }

    private void ExportDiagnosticsReport()
    {
        bool vi = _settings.IsVietnamese;
        using var sfd = new SaveFileDialog
        {
            Title = vi ? "Xuất báo cáo kiểm tra máy tính" : "Export PC/Laptop Diagnostics Report",
            Filter = (vi ? "Báo cáo TXT (*.txt)|*.txt" : "Text report (*.txt)|*.txt"),
            FileName = $"SysPulse-Diagnostics-{DateTime.Now:yyyyMMdd-HHmm}.txt"
        };
        if (sfd.ShowDialog() != DialogResult.OK) return;

        try{AtomicJsonFile.Write(sfd.FileName,BuildDiagnosticsReportText());}
        catch(Exception ex){MessageBox.Show(this,(vi?"Không xuất được báo cáo: ":"Report export failed: ")+FormattingHelper.OperationErrorLabel(ex,vi),"SysPulse",MessageBoxButtons.OK,MessageBoxIcon.Warning);return;}
        MessageBox.Show(vi ? $"Đã xuất báo cáo chẩn đoán:\n{sfd.FileName}" : $"Diagnostics report exported:\n{sfd.FileName}",
            "SysPulse Monitor", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    internal string BuildDiagnosticsReportText()
    {
        bool vi = _settings.IsVietnamese;
        string L(string v, string e) => vi ? v : e;
        string Y(bool? value) => FormattingHelper.YesNo(value,vi);
        var snap = _getSnapshot();
        var health = DiagnosticsService.EvaluateSystemHealth(snap, _lastErrors, vi, _settings.UseFahrenheit,errorsVerified:_errorsVerified);
        var sb = new StringBuilder();
        sb.AppendLine("============================================================");
        sb.AppendLine("  SysPulse Monitor · " + L("Báo cáo chẩn đoán máy tính", "PC diagnostics report"));
        sb.AppendLine($"  {L("Thời điểm tạo","Generated")}: {DateTime.Now:yyyy-MM-dd HH:mm:ss} | {L("Máy tính","Machine")}: {snap.Motherboard.ComputerName}");
        sb.AppendLine("============================================================");
        sb.AppendLine($"{L("Điểm sức khỏe tổng thể","Overall health score")}: {health.DisplayScore} — {health.Summary}");
        foreach (var it in health.Items)
        {
            string st = it.Status switch { "OK" => L("Tốt","OK"), "Warn" => L("Lưu ý","Warning"), "Unknown" => L("Chưa xác minh","Unverified"), "Critical" => L("Nghiêm trọng","Critical"), _ => it.Status };
            sb.AppendLine($"  [{st}] {it.Component}: {it.Detail}");
        }
        sb.AppendLine();
        if (_lastCpuResult != null)
            sb.AppendLine($"[{L("Kiểm tra tải CPU","CPU stress test")}] {L("Hoàn tất","Completed")}: {Y(_lastCpuResult.Completed)} | {L("Đã hủy","Cancelled")}: {Y(_lastCpuResult.Cancelled)} | {L("Thiếu dữ liệu cảm biến","Sensor unavailable")}: {Y(_lastCpuResult.SensorUnavailable)} | {L("Điểm","Score")}: {(_lastCpuResult.Completed?_lastCpuResult.EstimatedScore.ToString("N0"):L("Chưa hoàn tất","Not completed"))} | {L("Thời gian","Duration")}: {_lastCpuResult.ElapsedSeconds}s | {L("Nhiệt độ cao nhất","Peak temperature")}: {FormattingHelper.FormatTemp(_lastCpuResult.PeakTempC, _settings.UseFahrenheit)} | {L("Xung nhịp tối đa","Max clock")}: {FormattingHelper.FormatClock(_lastCpuResult.PeakClockMhz)} | {L("Giảm xung do nhiệt","Thermal throttling")}: {Y(_lastCpuResult.ThermalThrottlingDetected)} | {L("Dừng do quá nhiệt","Overheat stop")}: {Y(_lastCpuResult.OverheatStopped)}");
        if (_lastDiskResult != null)
            sb.AppendLine($"[{L("Đo tốc độ ổ đĩa","Disk benchmark")} {_lastDiskResult.DrivePath}] {L("Đọc tuần tự","Sequential read")}: {_lastDiskResult.SeqReadMbPerSec:0.0} MB/s | {L("Ghi tuần tự","Sequential write")}: {_lastDiskResult.SeqWriteMbPerSec:0.0} MB/s | {L("Đọc 4K","4K read")}: {_lastDiskResult.Rand4KReadMbPerSec:0.0} MB/s ({_lastDiskResult.Rand4KReadIops:N0} IOPS)");
        if (_lastRamResult != null)
            sb.AppendLine($"[{L("Kiểm tra RAM","RAM test")} {_lastRamResult.TestedMb} MB] {L("Đạt","Passed")}: {Y(_lastRamResult.Passed)} ({L("Lỗi","Errors")}: {_lastRamResult.ErrorCount}) | {L("Ghi","Write")}: {_lastRamResult.WriteGbPerSec:0.0} GB/s | {L("Đọc","Read")}: {_lastRamResult.ReadGbPerSec:0.0} GB/s | {L("Sao chép","Copy")}: {_lastRamResult.CopyGbPerSec:0.0} GB/s");
        if (_lastNetResults.Count > 0)
        {
            sb.AppendLine(L("[ĐO ĐỘ TRỄ MẠNG]","[NETWORK PING]"));
            foreach (var n in _lastNetResults)
                sb.AppendLine($"  - {DiagnosticsService.NetworkTargetLabel(n.Name,vi)} ({n.Host}): {L("Trung bình","Average")}={n.AvgMs?.ToString("0.#") ?? L("Hết thời gian","Timed out")} ms, {L("Độ dao động","Jitter")}={n.JitterMs?.ToString("0.#") ?? "--"} ms, {L("Mất gói","Loss")}={n.LossPercent:0}%");
        }
        sb.AppendLine($"{L("[NHẬT KÝ LỖI WINDOWS (30 NGÀY)]","[WINDOWS HARDWARE/CRASH EVENTS (30 DAYS)]")} {L("Số lượng","Count")}: {(_errorsVerified?_lastErrors.Count.ToString():L("Chưa xác minh","Unverified"))}");
        foreach (var e in _lastErrors)
            sb.AppendLine($"  - {e.TimeText} | {DiagnosticsService.EventLabel(e,vi).Category} | {e.Source} ({e.EventId}) — {DiagnosticsService.EventLabel(e,vi).Summary}");
        return sb.ToString();
    }

    private static Panel CreateCard(string title)
    {
        var card = new Panel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = ThemePalette.BgCard,
            Tag = "card",
            Padding = new Padding(16, 12, 16, 14),
            Margin = new Padding(0, 0, 0, 12)
        };
        ThemePalette.ApplyCardSurfacePaint(card, 14);
        var lbl = new Label
        {
            Name = "cardTitle",
            Text = title,
            Dock = DockStyle.Top,
            Height = 28,
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
            ForeColor = ThemePalette.AccentCyan,
            BackColor = Color.Transparent,
            Tag = "accent"
        };
        card.Controls.Add(lbl);
        return card;
    }

    public void ApplyThemeInPlace()
    {
        if (_disposed) return;
        BackColor = ThemePalette.BgWindow;
        if (_lblHealthGrade != null && !_lblHealthGrade.IsDisposed)
            _lblHealthGrade.BackColor = ThemePalette.BgButton;
        if (_lblHealthSummary != null && !_lblHealthSummary.IsDisposed)
            _lblHealthSummary.ForeColor = ThemePalette.TextPrimary;
        if (_lastHealthReport != null && _dgvHealth != null && !_dgvHealth.IsDisposed)
            RenderHealthReport(_lastHealthReport);
        UpdateThermalHistory(_getSnapshot());
        for (int i = 0; i < Math.Min(_lastNetResults.Count, _dgvNet.Rows.Count); i++)
            _dgvNet.Rows[i].Cells[3].Style.ForeColor = _lastNetResults[i].LossPercent == 0 ? ThemePalette.AccentEmerald : ThemePalette.AccentRose;
        for (int i = 0; i < Math.Min(_lastErrors.Count, _dgvErrors.Rows.Count); i++)
            _dgvErrors.Rows[i].Cells[1].Style.ForeColor = _lastErrors[i].Category.Contains("BSOD") ? ThemePalette.AccentRose : ThemePalette.AccentAmber;
    }

    private static Label MakeCaption(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = ThemePalette.TextSecondary,
        Tag = "secondary",
        Font = new Font("Segoe UI", 9f),
        Padding = new Padding(0, 7, 4, 0)
    };

    private static ComboBox MakeCombo(string[] items, int sel, int width)
    {
        var cb = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = width,
            BackColor = ThemePalette.BgInput,
            ForeColor = ThemePalette.TextPrimary,
            Font = new Font("Segoe UI", 9f),
            Margin = new Padding(2, 4, 8, 4)
        };
        ThemePalette.StyleComboBox(cb);
        cb.Items.AddRange(items);
        if (sel >= 0 && sel < items.Length) cb.SelectedIndex = sel;
        return cb;
    }

    private static Button MakeButton(string text, int width, bool accent)
    {
        var b = new Button
        {
            Text = text,
            Width = width,
            Height = 32,
            Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 3, 8, 3)
        };
        if (accent) ThemePalette.StylePrimaryButton(b);
        else ThemePalette.StyleNeutralButton(b);
        return b;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _disposed = true;
            if(_baseline!=null)_baseline.StateChanged-=RefreshBaselineCard;
            _cpuCts?.Cancel();
            _cpuCts?.Dispose();
            _benchCts?.Cancel();
            _benchCts?.Dispose();
        }
        base.Dispose(disposing);
    }
}
