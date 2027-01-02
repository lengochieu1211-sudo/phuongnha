using System.Diagnostics;
using SysPulseMonitor.Models;
using SysPulseMonitor.Services;

namespace SysPulseMonitor.UI;

internal sealed class SoftwareInstallerPanel : Panel
{
    private readonly AppSettings _settings;
    private readonly HashSet<string> _selectedIds = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _opCts;
    private bool _disposed;
    private bool _isBusy;
    private bool _wingetChecked;
    private bool _wingetAvailable;
    private string _wingetVersion = "";
    private string _savedLogText = "";

    // Top status + Mode selector
    private Label _lblWingetStatus = null!;
    private Button _btnGetWinget = null!;
    private Button _btnModeCatalog = null!;
    private Button _btnModeSearch = null!;
    private Button _btnModeManage = null!;
    private Button _btnModeInventory = null!;
    private SystemInventoryPanel _pnlInventory = null!;

    // Catalog Controls
    private Panel _pnlCatalog = null!;
    private ComboBox _cmbCategory = null!;
    private TextBox _txtFilter = null!;
    private DataGridView _dgvCatalog = null!;
    private Label _lblSelectedCount = null!;
    private Button _btnInstallSelected = null!;

    // Online Search Controls
    private Panel _pnlSearch = null!;
    private TextBox _txtOnlineQuery = null!;
    private Button _btnOnlineSearch = null!;
    private DataGridView _dgvOnline = null!;
    private Button _btnInstallOnline = null!;

    // Updates & Installed Manager Controls
    private Panel _pnlManage = null!;
    private Button _btnCheckUpgrades = null!;
    private Button _btnUpgradeAll = null!;
    private Button _btnLoadInstalled = null!;
    private Button _btnActionSelected = null!;
    private Button _btnExportList = null!;
    private Button _btnImportList = null!;
    private DataGridView _dgvManage = null!;
    private bool _manageShowingUpgrades = true;
    private readonly WingetReadState _manageRead=new(),_searchRead=new();
    private CancellationTokenSource? _manageReadCts,_searchReadCts;
    private string _searchText="";

    // Shared Progress + Live Console Output
    private ProgressBar _pbInstall = null!;
    private Label _lblOpStatus = null!;
    private Button _btnCancelOp = null!;
    private TextBox _txtLog = null!;

    private int _activeSubMode; // 0 = Catalog, 1 = Online Search, 2 = Updates/Installed

    public SoftwareInstallerPanel(AppSettings settings)
    {
        _settings = settings;

        Dock = DockStyle.Fill;
        BackColor = ThemePalette.BgWindow;
        Tag = "window";
        Padding = new Padding(16);
        ThemePalette.ApplyBackdropPaint(this);

        RebuildUi();
    }

    public async Task EnsureWingetStatusAsync()
    {
        if (_wingetChecked) return;
        _wingetChecked = true;
        var (ok, ver) = await SoftwareCatalogService.CheckWingetAvailableAsync();
        _wingetAvailable = ok;
        _wingetVersion = ver;
        if (!_disposed && IsHandleCreated)
            BeginInvoke(UpdateWingetBanner);
    }

    public void RebuildUi()
    {
        int savedCategory=_cmbCategory!=null&&!_cmbCategory.IsDisposed?Math.Max(0,_cmbCategory.SelectedIndex):0;
        string savedFilter=_txtFilter!=null&&!_txtFilter.IsDisposed?_txtFilter.Text:"";
        if (_txtLog != null && !_txtLog.IsDisposed)
        {
            string cur = _txtLog.Text;
            _savedLogText = cur.Length > 16384 ? cur[^16384..] : cur;
        }

        SuspendLayout();
        BackColor = ThemePalette.BgWindow;
        var oldControls = Controls.Cast<Control>().ToList();
        Controls.Clear();
        foreach (var c in oldControls)
            c.Dispose();

        bool vi = _settings.IsVietnamese;

        // 1. Top Status + Mode Switch Bar
        var topBar = new Panel { Dock = DockStyle.Top, Height = 86, BackColor = ThemePalette.BgCard, Tag = "card", Padding = new Padding(12, 7, 12, 7) };

        var modeFlow = new FlowLayoutPanel { Name="SoftwareModeActions",Dock = DockStyle.Fill, AutoSize = false, WrapContents = true, BackColor = Color.Transparent };
        _btnModeCatalog = MakeButton(vi ? $"Kho Phần mềm ({SoftwareCatalogService.Catalog.Count})" : $"Curated Catalog ({SoftwareCatalogService.Catalog.Count})", 164, _activeSubMode == 0);
        _btnModeCatalog.Click += (_, _) => SwitchSubMode(0);

        _btnModeSearch = MakeButton(vi ? "Tìm thêm (winget)" : "Search Online (winget)", 168, _activeSubMode == 1);
        _btnModeSearch.Click += (_, _) => SwitchSubMode(1);

        _btnModeManage = MakeButton(vi ? "Cập nhật, gỡ cài đặt & sao lưu" : "Updates, Uninstall & Backup", 178, _activeSubMode == 2);
        _btnModeManage.Click += (_, _) => SwitchSubMode(2);

        _btnModeInventory = MakeButton(vi ? "Trình điều khiển & kích hoạt" : "Drivers & Licensing", vi?230:168, _activeSubMode == 3);
        _btnModeInventory.AccessibleName=vi?"Trình điều khiển và trạng thái kích hoạt":"Drivers and activation status";
        _btnModeInventory.Click += (_, _) => SwitchSubMode(3);
        modeFlow.Controls.AddRange(new Control[] { _btnModeCatalog, _btnModeSearch, _btnModeManage, _btnModeInventory });

        _btnGetWinget = MakeButton(vi ? "Cài Trình cài đặt ứng dụng" : "Get App Installer", vi?205:126, accent: false);
        _btnGetWinget.Dock = DockStyle.Right;
        _btnGetWinget.Visible = false;
        _btnGetWinget.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("https://aka.ms/getwinget") { UseShellExecute = true }); } catch { }
        };

        _lblWingetStatus = new Label
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            TextAlign = ContentAlignment.MiddleRight,
            Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
            ForeColor = ThemePalette.AccentEmerald,
            BackColor = Color.Transparent,
            Tag = "emerald",
            Padding = new Padding(8, 7, 8, 0)
        };

        topBar.Controls.Add(modeFlow);
        topBar.Controls.Add(_lblWingetStatus);
        topBar.Controls.Add(_btnGetWinget);
        ActionRowLayout.Apply(modeFlow,30,heightOwner:topBar);

        // 2. Bottom Live Progress & Log Console
        var logCard = new Panel { Dock = DockStyle.Bottom, Height = 152, BackColor = ThemePalette.BgCard, Tag = "card", Padding = new Padding(12, 8, 12, 10) };

        var opBar = new Panel { Dock = DockStyle.Top, Height = 30, BackColor = Color.Transparent };
        _lblOpStatus = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            ForeColor = ThemePalette.AccentCyan,
            BackColor = Color.Transparent,
            Tag = "accent",
            Text = vi ? "Cài qua danh mục winget của Microsoft. Một số bộ cài có thể cần xác nhận riêng."
                      : "Install through Microsoft winget. Some installers may require confirmation."
        };
        _btnCancelOp = MakeButton(vi ? "Hủy tác vụ" : "Cancel", 92, accent: false);
        _btnCancelOp.Dock = DockStyle.Right;
        _btnCancelOp.Height = 26;
        _btnCancelOp.Enabled = _isBusy;
        _btnCancelOp.Click += (_, _) => _opCts?.Cancel();
        opBar.Controls.Add(_lblOpStatus);
        opBar.Controls.Add(_btnCancelOp);

        _pbInstall = new ProgressBar { Dock = DockStyle.Top, Height = 8, Maximum = 100, Style = ProgressBarStyle.Continuous };

        _txtLog = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = ThemePalette.BgInput,
            ForeColor = ThemePalette.TextSecondary,
            Tag = "log",
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Consolas", 8.5f),
            Text = _savedLogText
        };

        logCard.Controls.Add(_txtLog);
        logCard.Controls.Add(new Label{Text=vi?"Nhật ký kỹ thuật gốc (winget)":"Original technical log (winget)",Dock=DockStyle.Top,Height=20,ForeColor=ThemePalette.TextSecondary,Tag="secondary"});
        logCard.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 6 });
        logCard.Controls.Add(_pbInstall);
        logCard.Controls.Add(opBar);

        // 3. Center Sub-Mode Host
        var centerHost = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Padding = new Padding(0, 10, 0, 10) };

        _pnlCatalog = BuildCatalogPanel(vi);
        _pnlSearch = BuildOnlineSearchPanel(vi);
        _pnlManage = BuildManagePanel(vi);
        _pnlInventory = new SystemInventoryPanel(vi);

        centerHost.Controls.Add(_pnlCatalog);
        centerHost.Controls.Add(_pnlSearch);
        centerHost.Controls.Add(_pnlManage);
        centerHost.Controls.Add(_pnlInventory);

        Controls.Add(centerHost);
        Controls.Add(logCard);
        Controls.Add(topBar);

        UpdateWingetBanner();
        SwitchSubMode(_activeSubMode);
        _cmbCategory.SelectedIndex=Math.Clamp(savedCategory,0,_cmbCategory.Items.Count-1);
        _txtFilter.Text=savedFilter;
        PopulateCatalogGrid();
        SetActionButtonsEnabled(!_isBusy);
        ResumeLayout(true);
    }

    private Panel BuildCatalogPanel(bool vi)
    {
        var panel = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };

        // Filter + Presets bar
        var filterCard = new Panel { Dock = DockStyle.Top, AutoSize = true, BackColor = ThemePalette.BgCard, Tag = "card", Padding = new Padding(10, 8, 10, 6) };

        var row1 = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, BackColor = Color.Transparent };
        _cmbCategory = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 220,
            BackColor = ThemePalette.BgInput,
            ForeColor = ThemePalette.TextPrimary,
            Font = new Font("Segoe UI", 9f),
            Margin = new Padding(0, 2, 10, 4)
        };
        ThemePalette.StyleComboBox(_cmbCategory);
        foreach (var cat in SoftwareCatalogService.Categories)
            _cmbCategory.Items.Add(vi ? cat.LabelVi : cat.LabelEn);
        _cmbCategory.SelectedIndex = 0;
        _cmbCategory.SelectedIndexChanged += (_, _) => PopulateCatalogGrid();

        _txtFilter = new TextBox
        {
            Width = 240,
            BackColor = ThemePalette.BgInput,
            ForeColor = ThemePalette.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Segoe UI", 9.2f),
            PlaceholderText = vi ? "Lọc nhanh (Zalo, Chrome, Office, PDF...)" : "Filter apps (Chrome, Office, PDF...)",
            Margin = new Padding(0, 2, 10, 4)
        };
        _txtFilter.TextChanged += (_, _) => PopulateCatalogGrid();

        _lblSelectedCount = new Label
        {
            AutoSize = true,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            ForeColor = ThemePalette.AccentAmber,
            BackColor = Color.Transparent,
            Tag = "amber",
            Padding = new Padding(4, 6, 8, 0)
        };

        _btnInstallSelected = MakeButton(vi ? "Cài đặt đã chọn" : "Install Selected", 150, accent: true);
        VectorIcons.Set(_btnInstallSelected,"download");
        _btnInstallSelected.Height = 29;
        _btnInstallSelected.Click += async (_, _) => await InstallSelectedCatalogAsync();

        row1.Name="SoftwareFilterActions";row1.Controls.AddRange(new Control[] { _cmbCategory, _txtFilter, _btnInstallSelected, _lblSelectedCount });
        ActionRowLayout.Apply(row1,30);

        // Row 2: One-click preset packs
        var row2 = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, BackColor = Color.Transparent, Padding = new Padding(0, 2, 0, 2) };
        var lblPreset = new Label { Text = vi ? "Chọn nhanh gói:" : "Quick Presets:", AutoSize = true, ForeColor = ThemePalette.TextSecondary, BackColor = Color.Transparent, Tag = "secondary", Font = new Font("Segoe UI", 8.6f, FontStyle.Bold), Padding = new Padding(0, 6, 6, 0) };

        var bOffice = MakeMiniPreset(vi ? "Văn phòng VN" : "VN Office Pack", () => SelectPreset(p => p.RecommendedOffice));
        var bFresh = MakeMiniPreset(vi ? "Mới cài Windows" : "Fresh Windows Pack", () => SelectPreset(p => p.RecommendedFreshWin));
        var bTech = MakeMiniPreset(vi ? "Kỹ thuật viên PC" : "PC Technician Pack", () => SelectPreset(p => p.RecommendedTech));
        var bDev = MakeMiniPreset(vi ? "Lập trình viên" : "Developer Pack", () => SelectPreset(p => p.RecommendedDev));
        var bClear = MakeMiniPreset(vi ? "Bỏ chọn hết" : "Clear Selection", () => { _selectedIds.Clear(); PopulateCatalogGrid(); });

        row2.Name="SoftwarePresetActions";row2.Controls.AddRange(new Control[] { lblPreset, bOffice, bFresh, bTech, bDev, bClear });
        ActionRowLayout.Apply(row2,28);

        filterCard.Controls.Add(row2);
        filterCard.Controls.Add(row1);

        // Catalog DataGridView with CheckBox column
        _dgvCatalog = new DataGridView { Dock = DockStyle.Fill };
        ThemePalette.StyleDataGridView(_dgvCatalog);
        _dgvCatalog.ReadOnly = false;
        _dgvCatalog.RowTemplate.Height = 30;

        var chkCol = new DataGridViewCheckBoxColumn
        {
            Name = "Sel",
            HeaderText = vi ? "Chọn" : "Pick",
            Width = 52,
            AutoSizeMode = DataGridViewAutoSizeColumnMode.None
        };
        _dgvCatalog.Columns.Add(chkCol);
        _dgvCatalog.Columns.Add(new DataGridViewTextBoxColumn { Name = "Name", HeaderText = vi ? "Phần mềm" : "Application", ReadOnly = true, FillWeight = 26 });
        _dgvCatalog.Columns.Add(new DataGridViewTextBoxColumn { Name = "Cat", HeaderText = vi ? "Danh mục" : "Category", ReadOnly = true, FillWeight = 20 });
        _dgvCatalog.Columns.Add(new DataGridViewTextBoxColumn { Name = "Desc", HeaderText = vi ? "Mô tả" : "Description", ReadOnly = true, FillWeight = 36 });
        _dgvCatalog.Columns.Add(new DataGridViewTextBoxColumn { Name = "Id", HeaderText = vi?"Mã gói":"Winget ID", ReadOnly = true, FillWeight = 18 });

        _dgvCatalog.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_dgvCatalog.IsCurrentCellDirty)
                _dgvCatalog.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _dgvCatalog.CellValueChanged += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex == 0)
            {
                string? id = _dgvCatalog.Rows[e.RowIndex].Cells["Id"].Value?.ToString();
                bool isChecked = Convert.ToBoolean(_dgvCatalog.Rows[e.RowIndex].Cells[0].Value ?? false);
                if (!string.IsNullOrEmpty(id))
                {
                    if (isChecked) _selectedIds.Add(id);
                    else _selectedIds.Remove(id);
                    UpdateSelectedCountLabel();
                }
            }
        };
        _dgvCatalog.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex > 0)
            {
                bool cur = Convert.ToBoolean(_dgvCatalog.Rows[e.RowIndex].Cells[0].Value ?? false);
                _dgvCatalog.Rows[e.RowIndex].Cells[0].Value = !cur;
            }
        };

        panel.Controls.Add(_dgvCatalog);
        panel.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8, BackColor = Color.Transparent });
        panel.Controls.Add(filterCard);
        return panel;
    }

    private Panel BuildOnlineSearchPanel(bool vi)
    {
        var panel = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, BackColor = ThemePalette.BgCard, Tag = "card", Padding = new Padding(10, 6, 10, 6) };
        _txtOnlineQuery = new TextBox
        {
            Width = 340,
            BackColor = ThemePalette.BgInput,
            ForeColor = ThemePalette.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Segoe UI", 9.5f),
            PlaceholderText = vi ? "Nhập tên phần mềm bất kỳ (vd: WinSCP, Figma, AutoHotkey, Telegram...)" : "Search any app on Microsoft winget (e.g. Figma, WinSCP, VLC...)",
            Margin = new Padding(0, 2, 10, 4)
        };
        _txtOnlineQuery.Text=_searchText;
        _txtOnlineQuery.TextChanged+=(_,_)=>{if(_searchText!=_txtOnlineQuery.Text){_searchText=_txtOnlineQuery.Text;_searchReadCts?.Cancel();_searchRead.Invalidate();RenderOnlineRead();}};
        _txtOnlineQuery.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await RunOnlineSearchAsync();
            }
        };

        _btnOnlineSearch = MakeButton(vi ? "Tìm trên kho winget" : "Search winget", 158, accent: true);
        VectorIcons.Set(_btnOnlineSearch,"search");
        _btnOnlineSearch.Height = 29;
        _btnOnlineSearch.Click += async (_, _) => await RunOnlineSearchAsync();

        _btnInstallOnline = MakeButton(vi ? "Cài dòng đang chọn" : "Install Selected Row", 162, accent: false);
        VectorIcons.Set(_btnInstallOnline,"download");
        _btnInstallOnline.Height = 29;
        _btnInstallOnline.Click += async (_, _) => await InstallSelectedOnlineRowAsync();

        bar.Name="SoftwareSearchActions";bar.Controls.AddRange(new Control[] { _txtOnlineQuery, _btnOnlineSearch, _btnInstallOnline });
        ActionRowLayout.Apply(bar,30);

        _dgvOnline = new DataGridView { Dock = DockStyle.Fill };
        ThemePalette.StyleDataGridView(_dgvOnline);
        _dgvOnline.Columns.Add("Name", vi ? "Tên phần mềm" : "Application Name");
        _dgvOnline.Columns.Add("Id", vi?"Mã gói (winget)":"Package ID (winget)");
        _dgvOnline.Columns.Add("Ver", vi ? "Phiên bản" : "Version");
        _dgvOnline.Columns[0].FillWeight = 44;
        _dgvOnline.Columns[1].FillWeight = 38;
        _dgvOnline.Columns[2].FillWeight = 18;
        RenderOnlineRead();

        panel.Controls.Add(_dgvOnline);
        panel.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8, BackColor = Color.Transparent });
        panel.Controls.Add(bar);
        return panel;
    }

    private Panel BuildManagePanel(bool vi)
    {
        var panel = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, BackColor = ThemePalette.BgCard, Tag = "card", Padding = new Padding(10, 6, 10, 6) };

        _btnCheckUpgrades = MakeButton(vi ? "Quét bản cập nhật mới" : "Check App Updates", 154, accent: true);
        _btnCheckUpgrades.Height = 29;
        _btnCheckUpgrades.Click += async (_, _) => await LoadUpgradesAsync();

        _btnUpgradeAll = MakeButton(vi ? "Cập nhật tất cả" : "Upgrade All", 136, accent: false);
        VectorIcons.Set(_btnUpgradeAll,"update");
        _btnUpgradeAll.Height = 29;
        _btnUpgradeAll.Click += async (_, _) => await RunUpgradeAllAsync();

        _btnLoadInstalled = MakeButton(vi ? "DS phần mềm đã cài" : "List Installed Apps", 150, accent: false);
        _btnLoadInstalled.Height = 29;
        _btnLoadInstalled.Click += async (_, _) => await LoadInstalledAsync();

        _btnActionSelected = MakeButton(vi ? "Cập nhật / Gỡ dòng chọn" : "Upgrade / Uninstall Row", 168, accent: false);
        _btnActionSelected.Height = 29;
        _btnActionSelected.Click += async (_, _) => await RunManageRowActionAsync();

        _btnExportList = MakeButton(vi ? "Xuất DS (.json)" : "Export Apps (.json)", 122, accent: false);
        _btnExportList.Height = 29;
        _btnExportList.Click += async (_, _) => await ExportAppsJsonAsync();

        _btnImportList = MakeButton(vi ? "Khôi phục DS (.json)" : "Restore Apps (.json)", 142, accent: false);
        _btnImportList.Height = 29;
        _btnImportList.Click += async (_, _) => await ImportAppsJsonAsync();

        bar.Name="SoftwareManageActions";bar.Controls.AddRange(new Control[] { _btnCheckUpgrades, _btnUpgradeAll, _btnLoadInstalled, _btnActionSelected, _btnExportList, _btnImportList });
        ActionRowLayout.Apply(bar,30);

        _dgvManage = new DataGridView { Dock = DockStyle.Fill };
        ThemePalette.StyleDataGridView(_dgvManage);
        _dgvManage.Columns.Add("Name", vi ? "Phần mềm" : "Application");
        _dgvManage.Columns.Add("Id", vi?"Mã gói":"Package ID");
        _dgvManage.Columns.Add("Cur", vi ? "Đang cài" : "Installed");
        _dgvManage.Columns.Add("New", vi ? "Bản mới" : "Available");
        _dgvManage.Columns[0].FillWeight = 36;
        _dgvManage.Columns[1].FillWeight = 34;
        _dgvManage.Columns[2].FillWeight = 15;
        _dgvManage.Columns[3].FillWeight = 15;
        RenderManageRead();

        panel.Controls.Add(_dgvManage);
        panel.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8, BackColor = Color.Transparent });
        panel.Controls.Add(bar);
        return panel;
    }

    private void SwitchSubMode(int mode)
    {
        _activeSubMode = mode;
        _pnlCatalog.Visible = mode == 0;
        _pnlSearch.Visible = mode == 1;
        _pnlManage.Visible = mode == 2;
        _pnlInventory.Visible = mode == 3;

        StyleModeBtn(_btnModeCatalog, mode == 0);
        StyleModeBtn(_btnModeSearch, mode == 1);
        StyleModeBtn(_btnModeManage, mode == 2);
        StyleModeBtn(_btnModeInventory, mode == 3);
    }

    private static void StyleModeBtn(Button b, bool active)
    {
        if (active)
        {
            ThemePalette.StylePrimaryButton(b);
        }
        else
        {
            ThemePalette.StyleNeutralButton(b);
            b.ForeColor = ThemePalette.TextSecondary;
        }
    }

    private void UpdateWingetBanner()
    {
        if (_disposed || _lblWingetStatus.IsDisposed) return;
        bool vi = _settings.IsVietnamese;
        if (!_wingetChecked)
        {
            _lblWingetStatus.ForeColor = ThemePalette.TextSecondary;
            _lblWingetStatus.Text = vi ? "Đang kiểm tra winget..." : "Checking winget...";
            _btnGetWinget.Visible = false;
        }
        else if (_wingetAvailable)
        {
            _lblWingetStatus.ForeColor = ThemePalette.AccentEmerald;
            _lblWingetStatus.Text = $"✓ winget {_wingetVersion}";
            _btnGetWinget.Visible = false;
        }
        else
        {
            _lblWingetStatus.ForeColor = ThemePalette.AccentAmber;
            _lblWingetStatus.Text = vi ? "Chưa có winget (bộ cài ứng dụng)" : "winget not detected";
            _btnGetWinget.Visible = true;
        }
    }

    private void PopulateCatalogGrid()
    {
        if (_disposed || _dgvCatalog.IsDisposed) return;
        bool vi = _settings.IsVietnamese;
        int catIdx = Math.Clamp(_cmbCategory.SelectedIndex, 0, SoftwareCatalogService.Categories.Count - 1);
        string catKey = SoftwareCatalogService.Categories[catIdx].Key;
        var catLookup = SoftwareCatalogService.Categories.ToDictionary(c => c.Key, c => vi ? c.LabelVi : c.LabelEn);

        _dgvCatalog.Rows.Clear();
        foreach (var pkg in SoftwareCatalogService.Filter(catKey, _txtFilter.Text))
        {
            bool picked = _selectedIds.Contains(pkg.Id);
            _dgvCatalog.Rows.Add(
                picked,
                pkg.Name,
                catLookup.GetValueOrDefault(pkg.CategoryKey, pkg.CategoryKey),
                vi ? pkg.DescriptionVi : pkg.DescriptionEn,
                pkg.Id);
        }
        UpdateSelectedCountLabel();
    }

    private void SelectPreset(Func<SoftwarePackage, bool> predicate)
    {
        _selectedIds.Clear();
        foreach (var pkg in SoftwareCatalogService.Catalog.Where(predicate))
            _selectedIds.Add(pkg.Id);
        _cmbCategory.SelectedIndex = 0;
        _txtFilter.Text = "";
        PopulateCatalogGrid();
    }

    private void UpdateSelectedCountLabel()
    {
        bool vi = _settings.IsVietnamese;
        _lblSelectedCount.Text = vi ? $"Đã chọn: {_selectedIds.Count} phần mềm" : $"Selected: {_selectedIds.Count} apps";
        _btnInstallSelected.Enabled = !_isBusy && _selectedIds.Count > 0;
    }

    private async Task InstallSelectedCatalogAsync()
    {
        bool vi = _settings.IsVietnamese;
        if (_selectedIds.Count == 0) return;

        var list = SoftwareCatalogService.Catalog
            .Where(p => _selectedIds.Contains(p.Id))
            .Select(p => (p.Id, p.Name))
            .ToList();

        if (MessageBox.Show(this,
                vi ? $"Cài {list.Count} phần mềm đã chọn? Có thể yêu cầu quyền quản trị."
                   : $"Install {list.Count} selected apps? Administrator approval may be needed.",
                "SysPulse Monitor", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

        await RunWingetOperationAsync(vi ? $"Đang cài {list.Count} phần mềm..." : $"Installing {list.Count} apps...", async (log, ct) =>
        {
            var prog = new Progress<(int Done, int Total, string Current)>(st =>
            {
                if (_disposed || _pbInstall.IsDisposed) return;
                _pbInstall.Value = st.Total > 0 ? Math.Clamp(st.Done * 100 / st.Total, 0, 100) : 0;
                if (!string.IsNullOrEmpty(st.Current))
                    _lblOpStatus.Text = vi ? $"Đang cài ({st.Done + 1}/{st.Total}): {st.Current}..." : $"Installing ({st.Done + 1}/{st.Total}): {st.Current}...";
            });
            var (ok, fail) = await SoftwareCatalogService.InstallPackagesAsync(list, log, prog, ct);
            return (fail == 0, vi ? $"Hoàn tất: {ok} thành công, {fail} lỗi." : $"Done: {ok} succeeded, {fail} failed.");
        });
    }

    private async Task RunOnlineSearchAsync()
    {
        string q=_txtOnlineQuery.Text.Trim();if(q.Length==0||_isBusy)return;
        _searchReadCts?.Cancel();
        using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(30));_searchReadCts=cts;
        long gen=_searchRead.Begin(SoftwareCatalogService.ReadKind.Search);RenderOnlineRead();
        try
        {
            if(!await EnsureWingetReadyWithPromptAsync()){_searchRead.Fail(gen,false,"launch");return;}
            var rows=await SoftwareCatalogService.SearchOnlineAsync(q,cts.Token);
            _searchRead.Complete(gen,rows);
        }
        catch(OperationCanceledException){_searchRead.Fail(gen,true);}
        catch(SoftwareCatalogService.ScanException ex){_searchRead.Fail(gen,false,ex.Reason,ex.ExitCode);}
        catch{_searchRead.Fail(gen,false,"launch");}
        finally{if(ReferenceEquals(_searchReadCts,cts))_searchReadCts=null;RenderOnlineRead();}
    }
    private string ReadStatus(WingetReadState state,bool vi)
    {
        if(state.Status==WingetReadState.Phase.Reading)return vi?"Đang đọc kết quả winget…":"Reading winget results…";
        if(state.Status==WingetReadState.Phase.Cancelled)return vi?"Đã dừng hoặc hết thời gian; chưa xác minh kết quả.":"Cancelled or timed out; results unverified.";
        if(state.Status==WingetReadState.Phase.Unverified)return new SoftwareCatalogService.ScanException(state.ErrorCode,state.ExitCode).LocalizedMessage(vi);
        if(state.Status==WingetReadState.Phase.Verified&&state.Rows.Count==0)
            return state.Kind==SoftwareCatalogService.ReadKind.Upgrades?(vi?"winget không báo bản cập nhật phù hợp. Không xác nhận mọi phần mềm đã mới nhất.":"winget reports no applicable updates. This does not certify every app is up to date."):
                (vi?"winget không báo gói phù hợp.":"winget reports no matching packages.");
        return "";
    }
    private void RenderOnlineRead()
    {
        if(_disposed||_dgvOnline==null||_dgvOnline.IsDisposed)return;
        bool vi=_settings.IsVietnamese;_dgvOnline.Rows.Clear();
        foreach(var item in _searchRead.Rows){int i=_dgvOnline.Rows.Add(item.Name,item.Id,item.Version);_dgvOnline.Rows[i].Tag=item;}
        string msg=ReadStatus(_searchRead,vi);
        if(msg.Length>0){int i=_dgvOnline.Rows.Add(msg,"","");_dgvOnline.Rows[i].Cells[0].ToolTipText=msg;_dgvOnline.Rows[i].Cells[0].Style.WrapMode=DataGridViewTriState.True;_dgvOnline.Rows[i].Height=64;}
        _btnOnlineSearch.Enabled=!_isBusy&&_searchRead.Status!=WingetReadState.Phase.Reading;
        _btnInstallOnline.Enabled=!_isBusy&&_searchRead.Status==WingetReadState.Phase.Verified&&_searchRead.Rows.Count>0;
    }

    private async Task InstallSelectedOnlineRowAsync()
    {
        bool vi = _settings.IsVietnamese;
        if (_searchRead.Status!=WingetReadState.Phase.Verified||_dgvOnline.SelectedRows.Count!=1||_dgvOnline.SelectedRows[0].Tag is not WingetSearchItem selected||!_searchRead.Rows.Contains(selected))return;
        string name=selected.Name,id=selected.Id;

        await RunWingetOperationAsync(vi ? $"Đang cài {name}..." : $"Installing {name}...", async (log, ct) =>
        {
            var (ok, _) = await SoftwareCatalogService.InstallPackagesAsync(new[] { (id, name ?? id) }, log, null, ct);
            return (ok > 0, ok > 0 ? (vi ? $"Đã cài xong {name}." : $"Installed {name}.") : (vi ? $"Cài {name} thất bại." : $"Failed to install {name}."));
        });
    }

    private Task LoadUpgradesAsync()=>ReadManageAsync(SoftwareCatalogService.ReadKind.Upgrades);
    private Task LoadInstalledAsync()=>ReadManageAsync(SoftwareCatalogService.ReadKind.Installed);
    private async Task ReadManageAsync(SoftwareCatalogService.ReadKind kind)
    {
        if(_isBusy)return;
        _manageReadCts?.Cancel();
        using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(45));_manageReadCts=cts;
        long gen=_manageRead.Begin(kind);RenderManageRead();
        try
        {
            if(!await EnsureWingetReadyWithPromptAsync()){_manageRead.Fail(gen,false,"launch");return;}
            var rows=kind==SoftwareCatalogService.ReadKind.Upgrades?
                await SoftwareCatalogService.ListUpgradesAsync(cts.Token):await SoftwareCatalogService.ListInstalledAsync(cts.Token);
            _manageRead.Complete(gen,rows);
        }
        catch(OperationCanceledException){_manageRead.Fail(gen,true);}
        catch(SoftwareCatalogService.ScanException ex){_manageRead.Fail(gen,false,ex.Reason,ex.ExitCode);}
        catch{_manageRead.Fail(gen,false,"launch");}
        finally{if(ReferenceEquals(_manageReadCts,cts))_manageReadCts=null;RenderManageRead();}
    }
    private void RenderManageRead()
    {
        if(_disposed||_dgvManage==null||_dgvManage.IsDisposed)return;
        bool vi=_settings.IsVietnamese;
        _manageShowingUpgrades=_manageRead.Kind!=SoftwareCatalogService.ReadKind.Installed;
        _btnActionSelected.Text=_manageShowingUpgrades?(vi?"Cập nhật dòng chọn":"Upgrade selected"):(vi?"Gỡ cài đặt dòng chọn":"Uninstall selected");
        if(_btnActionSelected.Parent is FlowLayoutPanel actionRow)ActionRowLayout.Apply(actionRow,30);
        _dgvManage.Rows.Clear();
        foreach(var item in _manageRead.Rows)
        {
            int i=_dgvManage.Rows.Add(item.Name,item.Id,item.Version,_manageShowingUpgrades?item.AvailableVersion:"--");_dgvManage.Rows[i].Tag=item;
        }
        string msg=ReadStatus(_manageRead,vi);
        if(msg.Length>0){int i=_dgvManage.Rows.Add(msg,"","","");_dgvManage.Rows[i].Cells[0].ToolTipText=msg;_dgvManage.Rows[i].Cells[0].Style.WrapMode=DataGridViewTriState.True;_dgvManage.Rows[i].Height=76;}
        _btnCheckUpgrades.Enabled=!_isBusy;_btnLoadInstalled.Enabled=!_isBusy;
        _btnActionSelected.Enabled=!_isBusy&&_manageRead.Status==WingetReadState.Phase.Verified&&_manageRead.Rows.Count>0;
    }

    private async Task RunUpgradeAllAsync()
    {
        bool vi = _settings.IsVietnamese;
        if (MessageBox.Show(this,
                vi ? "Cập nhật tất cả phần mềm mà winget tìm thấy? Có thể làm thay đổi ứng dụng đang sử dụng."
                   : "Upgrade every eligible app detected by winget? This may change apps in use.",
                "SysPulse Monitor", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        await RunWingetOperationAsync(vi ? "Đang cập nhật tất cả phần mềm..." : "Upgrading all packages...", async (log, ct) =>
        {
            int code = await SoftwareCatalogService.UpgradeAllAsync(log, ct);
            return (code == 0, code == 0 ? (vi ? "✓ Đã cập nhật xong tất cả phần mềm." : "✓ All upgrades finished.") : $"winget exit code {code}");
        });
    }

    private async Task RunManageRowActionAsync()
    {
        bool vi = _settings.IsVietnamese;
        if (_manageRead.Status!=WingetReadState.Phase.Verified||_dgvManage.SelectedRows.Count!=1||_dgvManage.SelectedRows[0].Tag is not WingetSearchItem selected||!_manageRead.Rows.Contains(selected))return;
        string name=selected.Name,id=selected.Id;

        if (_manageShowingUpgrades)
        {
            await RunWingetOperationAsync(vi ? $"Đang cập nhật {name}..." : $"Upgrading {name}...", async (log, ct) =>
            {
                int code = await SoftwareCatalogService.UpgradePackageAsync(id, log, ct);
                return (code == 0, code == 0 ? (vi ? $"✓ Đã cập nhật {name}." : $"✓ Upgraded {name}.") : $"Exit code {code}");
            });
        }
        else
        {
            var confirm = MessageBox.Show(
                vi ? $"Bạn có chắc muốn gỡ cài đặt '{name}' ({id})?" : $"Are you sure you want to uninstall '{name}' ({id})?",
                "SysPulse Monitor", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes) return;

            await RunWingetOperationAsync(vi ? $"Đang gỡ cài đặt {name}..." : $"Uninstalling {name}...", async (log, ct) =>
            {
                int code = await SoftwareCatalogService.UninstallPackageAsync(id, log, ct);
                return (code == 0, code == 0 ? (vi ? $"✓ Đã gỡ {name}." : $"✓ Uninstalled {name}.") : $"Exit code {code}");
            });
        }
    }

    private async Task ExportAppsJsonAsync()
    {
        bool vi = _settings.IsVietnamese;
        using var sfd = new SaveFileDialog
        {
            Title = vi ? "Sao lưu danh sách phần mềm Windows (.json)" : "Export Installed Apps List (.json)",
            Filter = "Winget Package List (*.json)|*.json",
            FileName = $"SysPulse-AppsBackup-{DateTime.Now:yyyyMMdd}.json"
        };
        if (sfd.ShowDialog() != DialogResult.OK) return;

        await RunWingetOperationAsync(vi ? "Đang xuất danh sách phần mềm..." : "Exporting installed apps...", async (log, ct) =>
        {
            int code = await SoftwareCatalogService.ExportInstalledJsonAsync(sfd.FileName, log, ct);
            return (code == 0, code == 0 ? (vi ? $"✓ Đã xuất danh sách ra {Path.GetFileName(sfd.FileName)}" : $"✓ Exported to {Path.GetFileName(sfd.FileName)}") : $"Exit code {code}");
        });
    }

    private async Task ImportAppsJsonAsync()
    {
        bool vi = _settings.IsVietnamese;
        using var ofd = new OpenFileDialog
        {
            Title = vi ? "Chọn tệp danh sách phần mềm sao lưu (.json)" : "Select Winget Package Backup (.json)",
            Filter = "Winget Package List (*.json)|*.json"
        };
        if (ofd.ShowDialog() != DialogResult.OK) return;

        if (MessageBox.Show(this,
                vi ? $"Cài phần mềm theo danh sách '{Path.GetFileName(ofd.FileName)}'?"
                   : $"Install apps listed in '{Path.GetFileName(ofd.FileName)}'?",
                "SysPulse Monitor", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        await RunWingetOperationAsync(vi ? "Đang khôi phục hàng loạt phần mềm..." : "Restoring apps from backup...", async (log, ct) =>
        {
            int code = await SoftwareCatalogService.ImportInstalledJsonAsync(ofd.FileName, log, ct);
            return (code == 0, code == 0 ? (vi ? "✓ Đã khôi phục danh sách phần mềm." : "✓ Restored apps from backup.") : $"Exit code {code}");
        });
    }

    private async Task<bool> EnsureWingetReadyWithPromptAsync()
    {
        if (!_wingetChecked)
            await EnsureWingetStatusAsync();

        if (!_wingetAvailable)
        {
            bool vi = _settings.IsVietnamese;
            MessageBox.Show(
                vi ? "Máy chưa cài Trình quản lý gói Windows (winget).\nHãy nhấn nút 'Cài Trình cài đặt ứng dụng' ở góc trên bên phải để cài từ Microsoft Store rồi thử lại."
                   : "Trình quản lý gói Windows (winget) is not installed.\nClick 'Get App Installer' at the top-right to install it from Microsoft Store and try again.",
                "SysPulse Monitor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        return true;
    }

    private void SetActionButtonsEnabled(bool enabled)
    {
        if (_disposed) return;
        if (_btnInstallSelected != null && !_btnInstallSelected.IsDisposed) _btnInstallSelected.Enabled = enabled && _selectedIds.Count > 0;
        if (_btnInstallOnline != null && !_btnInstallOnline.IsDisposed) _btnInstallOnline.Enabled = enabled&&_searchRead.Status==WingetReadState.Phase.Verified&&_searchRead.Rows.Count>0;
        if (_btnUpgradeAll != null && !_btnUpgradeAll.IsDisposed) _btnUpgradeAll.Enabled = enabled;
        if (_btnActionSelected != null && !_btnActionSelected.IsDisposed) _btnActionSelected.Enabled = enabled&&_manageRead.Status==WingetReadState.Phase.Verified&&_manageRead.Rows.Count>0;
        if (_btnExportList != null && !_btnExportList.IsDisposed) _btnExportList.Enabled = enabled;
        if (_btnImportList != null && !_btnImportList.IsDisposed) _btnImportList.Enabled = enabled;
    }

    private void AppendLogSafe(string line)
    {
        if (_disposed || _txtLog == null || _txtLog.IsDisposed) return;
        if (_txtLog.TextLength > 32768)
        {
            string trimmed = _txtLog.Text[^16384..];
            _txtLog.Text = trimmed;
        }
        _txtLog.AppendText(line + "\r\n");
    }

    private async Task RunWingetOperationAsync(string startText, Func<IProgress<string>, CancellationToken, Task<(bool Success, string Text)>> work)
    {
        bool vi = _settings.IsVietnamese;
        if (_isBusy)
        {
            MessageBox.Show(
                vi ? "Đang có tác vụ cài đặt/cập nhật chạy. Vui lòng đợi xong hoặc bấm 'Hủy tác vụ'."
                   : "A winget operation is already running. Please wait or click Cancel first.",
                "SysPulse Monitor", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        // Reserve before awaiting the winget probe, so double clicks or
        // concurrent entry points cannot launch a second operation.
        _isBusy = true;
        _manageReadCts?.Cancel();_searchReadCts?.Cancel();_manageRead.Invalidate();_searchRead.Invalidate();RenderManageRead();RenderOnlineRead();
        SetActionButtonsEnabled(false);
        try
        {
            if (!await EnsureWingetReadyWithPromptAsync() || _disposed) return;
            _opCts?.Cancel();
            _opCts?.Dispose();
            _opCts = new CancellationTokenSource();

            _btnCancelOp.Enabled = true;
            _pbInstall.Value = 15;
            _lblOpStatus.ForeColor = ThemePalette.AccentCyan;
            _lblOpStatus.Text = startText;
            AppendLogSafe($"[{DateTime.Now:HH:mm:ss}] {startText}");

            var log = new Progress<string>(AppendLogSafe);
            var result = await work(log, _opCts.Token);
            if (!_disposed && !_lblOpStatus.IsDisposed)
            {
                _pbInstall.Value = 100;
                _lblOpStatus.ForeColor = result.Success ? ThemePalette.AccentEmerald : ThemePalette.AccentAmber;
                _lblOpStatus.Text = result.Success?(_settings.IsVietnamese?"Tác vụ hoàn tất. Xem nhật ký để biết chi tiết.":"Operation completed. See log for details."):(_settings.IsVietnamese?"Tác vụ chưa thành công. Xem nhật ký.":"Operation unsuccessful. See log.");
                AppendLogSafe($"[{DateTime.Now:HH:mm:ss}] {result.Text}");
            }
        }
        catch (OperationCanceledException)
        {
            if (!_disposed && !_lblOpStatus.IsDisposed)
            {
                _lblOpStatus.ForeColor = ThemePalette.AccentAmber;
                _lblOpStatus.Text = _settings.IsVietnamese ? "Đã hủy tác vụ. Kiểm tra các thay đổi đã hoàn tất." : "Cancelled. Check any changes already completed.";
            }
        }
        catch (Exception ex)
        {
            if (!_disposed && !_lblOpStatus.IsDisposed)
            {
                _lblOpStatus.ForeColor = ThemePalette.AccentAmber;
                _lblOpStatus.Text = _settings.IsVietnamese?"Tác vụ thất bại. Xem nhật ký.":"Operation failed. See log.";
                AppendLogSafe(_lblOpStatus.Text+" ["+ex.GetType().Name+"]");
            }
        }
        finally
        {
            _isBusy = false;
            RenderManageRead();RenderOnlineRead();
            if (!_disposed && !_btnCancelOp.IsDisposed)
            {
                _btnCancelOp.Enabled = false;
                SetActionButtonsEnabled(true);
            }
        }
    }

    public void ApplyThemeInPlace()
    {
        if (_disposed) return;
        BackColor = ThemePalette.BgWindow;
        SwitchSubMode(_activeSubMode);
        UpdateWingetBanner();
    }

    private static Button MakeButton(string text, int width, bool accent)
    {
        var b = new Button
        {
            Text = text,
            Width = width,
            Height = 30,
            Font = new Font("Segoe UI", 8.6f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 3, 8, 3)
        };
        if (accent) ThemePalette.StylePrimaryButton(b);
        else ThemePalette.StyleNeutralButton(b);
        return b;
    }

    private static Button MakeMiniPreset(string text, Action onClick)
    {
        var b = new Button
        {
            Text = text,
            AutoSize = true,
            Height = 25,
            Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Padding = new Padding(6, 0, 6, 0),
            Margin = new Padding(0, 3, 8, 3)
        };
        ThemePalette.StyleNeutralButton(b, accentText: true);
        b.Click += (_, _) => onClick();
        return b;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _disposed = true;
            _manageReadCts?.Cancel();_searchReadCts?.Cancel();
            _opCts?.Cancel();
            _opCts?.Dispose();
        }
        base.Dispose(disposing);
    }
}
