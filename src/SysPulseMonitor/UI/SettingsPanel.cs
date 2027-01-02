using SysPulseMonitor.Models;
using SysPulseMonitor.Services;

namespace SysPulseMonitor.UI;

internal sealed class SettingsPanel : Panel
{
    private readonly AppSettings _settings;
    private readonly ReminderService _reminders;
    private readonly JarvisVoiceService? _jarvisVoice;
    private readonly Action _onChanged;
    private readonly Action _onLanguageChanged;
    private readonly Action _onThemeChanged;
    private readonly Action _onBackupRestored;
    private FlowLayoutPanel? _flow;
    private ComboBox? _cmbTheme;
    private ComboBox? _cmbJarvisLang;
    private ComboBox? _cmbVietnameseVoice;
    private CancellationTokenSource? _voiceInstallCts;
    private string? _localVoiceStatus;
    private Label? _lblJarvisVoiceStatus;
    private bool _loading;
    public Action? SystemToolsRequested { get; set; }
    internal Func<bool>? IsLogging { get; set; }
    internal Action? ToggleLoggingRequested { get; set; }
    internal Action<bool>? ExportReportRequested { get; set; }
    private Button? _btnLogCsv;
    private const int MonitoringLogSection = 7;
    internal void OpenMonitoringLog() => ExpandSection(MonitoringLogSection);

    internal void SyncLoggingState()
    {
        if (_btnLogCsv is not { IsDisposed: false } button) return;
        bool vi = _settings.IsVietnamese;
        bool active = IsLogging?.Invoke() == true;
        button.Text = active ? (vi ? "Dừng ghi CSV" : "Stop CSV") : (vi ? "Bắt đầu ghi CSV" : "Start CSV");
        if (active) ThemePalette.StyleDangerButton(button);
        else ThemePalette.StyleNeutralButton(button);
    }
    private readonly ToolTip _tips = new();
    private sealed class SettingsSection
    {
        public required string Title { get; init; }
        public required FlowLayoutPanel Host { get; init; }
        public required Button Header { get; init; }
        public required Func<Panel> Build { get; init; }
        public Panel? Body { get; set; }
    }
    private readonly List<SettingsSection> _sections = new();
    private int _expandedSection = 0;

    public void SyncThemeSelector()
    {
        if (_cmbTheme != null && !_cmbTheme.IsDisposed)
        {
            int idx = Math.Clamp((int)_settings.ThemeMode, 0, _cmbTheme.Items.Count - 1);
            if (_cmbTheme.SelectedIndex != idx)
            {
                _loading = true;
                _cmbTheme.SelectedIndex = idx;
                _loading = false;
            }
        }
        UpdateJarvisVoiceStatusLabel(_settings.IsVietnamese);
    }

    public void SyncJarvisLanguageSelector()
    {
        if (_cmbJarvisLang == null || _cmbJarvisLang.IsDisposed) return;
        int idx = GetJarvisLangIndex(_settings.JarvisVoiceLanguage);
        if (_cmbJarvisLang.SelectedIndex != idx)
        {
            _loading = true;
            _cmbJarvisLang.SelectedIndex = idx;
            _loading = false;
        }
        UpdateJarvisVoiceStatusLabel(_settings.IsVietnamese);
    }

    private static int GetJarvisLangIndex(string? lang) =>
        lang?.ToLowerInvariant() switch
        {
            "en" => 1,
            "auto" => 2,
            _ => 0
        };

    public SettingsPanel(
        AppSettings settings,
        ReminderService reminders,
        JarvisVoiceService? jarvisVoice,
        Action onChanged,
        Action onLanguageChanged,
        Action onThemeChanged,
        Action onBackupRestored)
    {
        _settings = settings;
        _reminders = reminders;
        _jarvisVoice = jarvisVoice;
        _onChanged = onChanged;
        _onLanguageChanged = onLanguageChanged;
        _onThemeChanged = onThemeChanged;
        _onBackupRestored = onBackupRestored;
        Disposed += (_, _) =>
        {
            _tips.Dispose();
            try { _voiceInstallCts?.Cancel(); } catch { }
            if (_jarvisVoice != null) { _jarvisVoice.VoiceError -= ShowVoiceError; _jarvisVoice.BundledVoicePreparationChanged -= RefreshBundledVoiceStatus; }
        };
        if (_jarvisVoice != null) { _jarvisVoice.VoiceError += ShowVoiceError; _jarvisVoice.BundledVoicePreparationChanged += RefreshBundledVoiceStatus; }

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
                SyncJarvisLanguageSelector();
            }
        };
        RebuildUi();
    }

    private int _lastCardWidth = -1;

    private void AdjustCardWidths()
    {
        if (_flow == null || _flow.IsDisposed) return;
        int avail = ClientSize.Width > 0 ? ClientSize.Width : 900;
        int w = Math.Max(560, avail - SystemInformation.VerticalScrollBarWidth - 36);
        if (w == _lastCardWidth) return;
        _lastCardWidth = w;
        _flow.SuspendLayout();
        foreach (var section in _sections)
        {
            section.Host.MinimumSize = new Size(w, 42);
            section.Host.MaximumSize = new Size(w, 0);
            section.Host.Width = w;
            section.Header.Width = w;
            if (section.Body != null)
            {
                section.Body.MinimumSize = new Size(w, 0);
                section.Body.MaximumSize = new Size(w, 0);
                section.Body.Width = w;
            }
        }
        _flow.ResumeLayout(true);
        PerformLayout();
    }

    public void RebuildUi()
    {
        _loading = true;
        SuspendLayout();
        BackColor = ThemePalette.BgWindow;
        var oldControls = Controls.Cast<Control>().ToList();
        Controls.Clear();
        _flow = null;
        _sections.Clear();
        _lastCardWidth = -1;
        _cmbTheme = null;
        _cmbJarvisLang = null;
        _cmbVietnameseVoice = null;
        _lblJarvisVoiceStatus = null;
        _btnLogCsv = null;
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

        _flow = flow;
        Controls.Add(flow);
        AddSection(vi ? "Cài đặt chung, Giao diện & Phím tắt" : "General, Theme & Global Hotkeys", () => BuildGeneralCard(vi));
        AddSection(vi ? "Trợ lý ảo Pulse" : "Pulse Assistant", () => BuildJarvisCard(vi));
        AddSection(vi ? "Cửa sổ nổi" : "Floating Overlay", () => BuildFloatingCard(vi));
        AddSection(vi ? "Thanh tác vụ" : "Taskbar Overlay", () => BuildTaskbarCard(vi));
        AddSection(vi ? "Biểu tượng khay hệ thống" : "System Tray Icons", () => BuildTrayCard(vi));
        AddSection(vi ? "Âm lịch, Nhắc nhở & Cảnh báo" : "Lunar, Reminders & Alerts", () => BuildRemindersCard(vi));
        AddSection(vi ? "Sao lưu & Khôi phục" : "Backup & Restore", () => BuildBackupCard(vi));
        AddSection(vi ? "Nhật ký theo dõi & Xuất báo cáo" : "Monitoring Log & Reports", () => BuildMonitoringLogCard(vi));
        ExpandSection(Math.Clamp(_expandedSection, 0, _sections.Count - 1));
        AdjustCardWidths();

        ResumeLayout(true);
        _loading = false;
    }

    private void AddSection(string title, Func<Panel> build)
    {
        var host = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = ThemePalette.BgWindow,
            Tag = "window",
            Margin = new Padding(0, 0, 0, 8)
        };
        var header = new Button
        {
            Text = "▸  " + title,
            Height = 36,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(12, 0, 0, 0),
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            Margin = Padding.Empty,
            Cursor = Cursors.Hand
        };
        ThemePalette.StyleNeutralButton(header);
        int index = _sections.Count;
        header.Click += (_, _) => ExpandSection(index == _expandedSection ? -1 : index);
        host.Controls.Add(header);
        _sections.Add(new SettingsSection { Title = title, Host = host, Header = header, Build = build });
        _flow!.Controls.Add(host);
    }

    // Lazy initialize the controls of a group only when it is selected.
    // Only one group is visible, with all eight destinations always reachable.
    // Already-created groups keep their controls and entered preferences.
    internal void ExpandSection(int index)
    {
        if (_flow == null || index < -1 || index >= _sections.Count) return;
        bool priorLoading = _loading;
        _loading = true;
        _flow.SuspendLayout();
        try
        {
            for (int i = 0; i < _sections.Count; i++)
            {
                var section = _sections[i];
                bool isOpen = i == index;
                section.Header.Text = (isOpen ? "▾  " : "▸  ") + section.Title;
                if (isOpen && section.Body == null)
                {
                    var body = section.Build();
                    body.Margin = Padding.Empty;
                    body.Padding = new Padding(body.Padding.Left, body.Padding.Top, body.Padding.Right, body.Padding.Bottom + 12);
                    if (body.Controls["cardTitle"] is Control title) title.Visible = false;
                    ApplyOpaqueFormSurface(body);
                    section.Body = body;
                    section.Host.Controls.Add(body);
                }
                if (section.Body != null) section.Body.Visible = isOpen;
            }
            _expandedSection = index;
            _lastCardWidth = -1;
        }
        finally { _flow.ResumeLayout(true); _loading = priorLoading; }
        AdjustCardWidths();
    }

    private Panel BuildGeneralCard(bool vi)
    {
        var card = CreateCard(vi ? "Cài đặt chung, Giao diện & Phím tắt" : "General, Theme & Global Hotkeys");
        var grid = CreateFormTable(2);

        // Language
        var cmbLang = CreateComboBox(new[] { "Tiếng Việt", "English" }, _settings.IsVietnamese ? 0 : 1);
        cmbLang.SelectedIndexChanged += (_, _) =>
        {
            if (_loading) return;
            _settings.Language = cmbLang.SelectedIndex == 0 ? "vi" : "en";
            SaveAndNotify();
            _onLanguageChanged();
        };
        AddRow(grid, vi ? "Ngôn ngữ giao diện" : "Display Language", cmbLang);

        // Theme Mode (Dark / Light / Auto Windows / Liquid Glass iPhone / Liquid Glass Dark)
        var cmbTheme = CreateComboBox(
            vi ? new[]
               {
                   "Giao diện tối",
                   "Giao diện sáng",
                   "Tự động theo Windows",
                   "Kính lỏng sáng",
                   "Kính lỏng tối"
               }
               : new[]
               {
                   "Dark Theme",
                   "Light Theme",
                   "Follow Windows Theme (Auto)",
                   "Liquid Glass (iPhone Frosted Light)",
                   "Liquid Glass Dark (iPhone Midnight)"
               },
            (int)_settings.ThemeMode);
        _cmbTheme = cmbTheme;
        cmbTheme.SelectedIndexChanged += (_, _) =>
        {
            if (_loading) return;
            _settings.ThemeMode = (AppThemeMode)cmbTheme.SelectedIndex;
            SettingsService.SaveAsync(_settings);
            _onThemeChanged();
        };
        AddRow(grid, vi ? "Chủ đề màu sắc" : "Color Theme", cmbTheme);

        // Temperature unit
        var cmbUnit = CreateComboBox(vi ? new[] { "Độ C (°C)", "Độ F (°F)" } : new[] { "Celsius (°C)", "Fahrenheit (°F)" }, _settings.UseFahrenheit ? 1 : 0);
        cmbUnit.SelectedIndexChanged += (_, _) =>
        {
            if (_loading) return;
            _settings.UseFahrenheit = cmbUnit.SelectedIndex == 1;
            SaveAndNotify();
        };
        AddRow(grid, vi ? "Đơn vị nhiệt độ" : "Temperature Unit", cmbUnit);

        // Refresh interval
        int[] intervals = { 500, 1000, 2000, 5000 };
        int selInt = Array.IndexOf(intervals, _settings.RefreshIntervalMs);
        if (selInt < 0) selInt = 1;
        var cmbRefresh = CreateComboBox(
            vi ? new[] { "0.5 giây (Nhanh)", "1 giây (Mặc định)", "2 giây (Tiết kiệm)", "5 giây" }
               : new[] { "0.5 sec (Fast)", "1 sec (Default)", "2 sec (Eco)", "5 sec" },
            selInt);
        cmbRefresh.SelectedIndexChanged += (_, _) =>
        {
            if (_loading) return;
            _settings.RefreshIntervalMs = intervals[cmbRefresh.SelectedIndex];
            SaveAndNotify();
        };
        AddRow(grid, vi ? "Tốc độ cập nhật cảm biến" : "Sensor Polling Interval", cmbRefresh);
        var eco=new CheckBox{Checked=_settings.EnableEcoBackground,Text=vi?"Giảm tần suất cập nhật khi chạy nền":"Reduce update frequency in the background",AutoSize=true};
        eco.CheckedChanged+=(_,_)=>{if(!_loading){_settings.EnableEcoBackground=eco.Checked;SaveAndNotify();}};
        AddRow(grid,vi?"Tiết kiệm tài nguyên":"Resource saving",eco);

        // Thresholds
        var threshFlow = new FlowLayoutPanel { Name="TemperatureThresholds", AutoSize = true, WrapContents = true, BackColor = Color.Transparent };
        var numWarn = CreateNumeric(45, 100, (decimal)_settings.TempWarningC);
        var numCrit = CreateNumeric(55, 110, (decimal)_settings.TempCriticalC);
        var numDisk = CreateNumeric(40, 95, (decimal)_settings.DiskTempAlertC);
        numWarn.ValueChanged += (_, _) =>
        {
            if (_loading) return;
            _settings.TempWarningC = (float)numWarn.Value;
            if (numCrit.Value < numWarn.Value + 5)
            {
                decimal nextCrit = Math.Min(numCrit.Maximum, numWarn.Value + 5);
                _loading=true;
                try{numCrit.Value = nextCrit;}finally{_loading=false;}
                _settings.TempCriticalC = (float)nextCrit;
            }
            SaveAndNotify();
        };
        numCrit.ValueChanged += (_, _) =>
        {
            if (_loading) return;
            _settings.TempCriticalC = (float)numCrit.Value;
            if (numWarn.Value > numCrit.Value - 5)
            {
                decimal nextWarn = Math.Max(numWarn.Minimum, numCrit.Value - 5);
                _loading=true;
                try{numWarn.Value = nextWarn;}finally{_loading=false;}
                _settings.TempWarningC = (float)nextWarn;
            }
            SaveAndNotify();
        };
        numDisk.ValueChanged += (_, _) => { if (!_loading) { _settings.DiskTempAlertC = (float)numDisk.Value; SaveAndNotify(); } };
        // A label and value wrap together, never leave the value on its own line.
        FlowLayoutPanel Pair(string name,string label,NumericUpDown value)
        {
            var pair=new FlowLayoutPanel{Name=name, AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                WrapContents=false,BackColor=Color.Transparent,Margin=new Padding(0,0,8,0),Padding=Padding.Empty};
            value.AccessibleName=label;
            pair.Controls.Add(MakeInlineLabel(label));pair.Controls.Add(value);
            return pair;
        }
        threshFlow.Controls.Add(Pair("ThresholdWarning",vi?"Cảnh báo (°C):":"Warn (°C):",numWarn));
        threshFlow.Controls.Add(Pair("ThresholdCritical",vi?"Nguy hiểm (°C):":"Crit (°C):",numCrit));
        threshFlow.Controls.Add(Pair("ThresholdDisk",vi?"Ổ cứng (°C):":"Disk (°C):",numDisk));
        AddRow(grid, vi ? "Ngưỡng cảnh báo nhiệt độ" : "Temperature Thresholds", threshFlow);

        // Startup & Hotkeys
        var chkWrap = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, BackColor = Color.Transparent };
        var chkStartup = CreateCheckBox(vi ? "Khởi động cùng Windows (quyền thường)" : "Start with Windows (standard user)", _settings.StartWithWindows);
        var chkSensorAuto = CreateCheckBox(vi ? "Ghi nhớ mở quyền cảm biến (lần khởi động sau)" : "Remember sensor access (next launch)", _settings.RememberSensorAccess);
        string sensorHelp=vi ? "Bản cài đặt trong Program Files: chỉ xin quyền một lần khi cửa sổ mở; vẫn cần xác nhận UAC. Bản chạy độc lập mở quyền thủ công."
            : "Installed in Program Files: request once when window opens; UAC confirmation still required. Portable requires manual access.";
        _tips.SetToolTip(chkSensorAuto,sensorHelp);
        chkSensorAuto.AccessibleDescription=sensorHelp;
        chkSensorAuto.CheckedChanged+=(_,_)=> { if(!_loading) { _settings.RememberSensorAccess=chkSensorAuto.Checked; SaveAndNotify(); } };
        var chkStartMin = CreateCheckBox(vi ? "Khởi động thu gọn xuống khay hệ thống / thanh tác vụ" : "Start minimized to System Tray / Taskbar", _settings.StartMinimized);
        var chkMinClose = CreateCheckBox(vi ? "Thu nhỏ xuống khay hệ thống khi bấm nút Đóng (X)" : "Minimize to tray when closing main window", _settings.MinimizeToTrayOnClose);
        var chkHotkeys = CreateCheckBox(vi ? "Bật phím tắt toàn cục" : "Enable global hotkeys", _settings.EnableGlobalHotkeys);
        string hotkeyHelp = vi ? "Ctrl+Alt+J: Pulse; Ctrl+Alt+F: Nổi; Ctrl+Alt+X: Xuyên chuột; Ctrl+Alt+T: Thanh tác vụ"
            : "Ctrl+Alt+J: Pulse; Ctrl+Alt+F: Floating; Ctrl+Alt+X: Click-through; Ctrl+Alt+T: Thanh tác vụ";
        chkHotkeys.AccessibleDescription = hotkeyHelp;
        _tips.SetToolTip(chkHotkeys, hotkeyHelp);

        chkStartup.CheckedChanged += (_, _) =>
        {
            if (_loading) return;
            if (!SettingsService.ApplyStartWithWindows(chkStartup.Checked,_settings.StartMinimized))
            {
                bool oldLoading=_loading; _loading=true;
                chkStartup.Checked=SettingsService.IsStartWithWindowsEnabled();
                _settings.StartWithWindows=chkStartup.Checked;
                _loading=oldLoading;
                MessageBox.Show(this,vi ? "Không cập nhật được khởi động cùng Windows." : "Could not change Windows startup.","SysPulse",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                return;
            }
            _settings.StartWithWindows = chkStartup.Checked;
            SaveAndNotify();
        };
        chkStartMin.CheckedChanged += (_, _) =>
        {
            if (_loading) return;
            _settings.StartMinimized = chkStartMin.Checked;
            if (_settings.StartWithWindows)
                SettingsService.ApplyStartWithWindows(true, _settings.StartMinimized);
            SaveAndNotify();
        };
        chkMinClose.CheckedChanged += (_, _) => { if (!_loading) { _settings.MinimizeToTrayOnClose = chkMinClose.Checked; SaveAndNotify(); } };
        chkHotkeys.CheckedChanged += (_, _) => { if (!_loading) { _settings.EnableGlobalHotkeys = chkHotkeys.Checked; SaveAndNotify(); } };

        chkWrap.Controls.AddRange(new Control[] { chkStartup, chkStartMin, chkSensorAuto, chkMinClose, chkHotkeys });
        AddRow(grid, vi ? "Khởi động & Phím tắt" : "Startup & Hotkeys", chkWrap);
        var btnTools=new Button{Text=vi?"Mở hẹn giờ và tư vấn máy":"Open power timer and PC review",AutoSize=true,Height=30};
        ThemePalette.StyleNeutralButton(btnTools);VectorIcons.Set(btnTools,"power");
        btnTools.Click+=(_,_)=>SystemToolsRequested?.Invoke();
        AddRow(grid,vi?"Nguồn điện & kiểm tra máy":"Power & PC review",btnTools);
        var btnConnect=new Button{Text=vi?"Mở kết nối":"Open Connect",AutoSize=true,Height=30};ThemePalette.StyleNeutralButton(btnConnect);VectorIcons.Set(btnConnect,"network");
        btnConnect.Click+=(_,_)=>{using var connect=new LanTransferForm(vi);connect.ShowDialog(FindForm());};
        AddRow(grid,vi?"SysPulse Connect · LAN":"SysPulse Connect · LAN",btnConnect);

        card.Controls.Add(grid);
        return card;
    }

    private Panel BuildJarvisCard(bool vi)
    {
        var card = CreateCard(vi ? "Trợ lý Pulse" : "Pulse assistant");
        var grid = CreateFormTable(2);

        // Dedicated Pulse Language selector (Vietnamese / English / Follow App)
        var cmbJarvisLang = CreateComboBox(
            vi ? new[]
               {
                   "Tiếng Việt",
                   "English",
                   "Theo ngôn ngữ giao diện"
               }
               : new[]
               {
                   "Tiếng Việt",
                   "English",
                   "Follow App Interface Language (Auto)"
               },
            GetJarvisLangIndex(_settings.JarvisVoiceLanguage));
        cmbJarvisLang.Width = 360;
        _cmbJarvisLang = cmbJarvisLang;
        cmbJarvisLang.SelectedIndexChanged += (_, _) =>
        {
            if (_loading) return;
            _settings.JarvisVoiceLanguage = cmbJarvisLang.SelectedIndex switch
            {
                1 => "en",
                2 => "auto",
                _ => "vi"
            };
            SettingsService.SaveAsync(_settings);
            UpdateJarvisVoiceStatusLabel(_settings.IsVietnamese);
            _onChanged();
        };
        AddRow(grid, vi ? "Ngôn ngữ Pulse" : "Pulse Language", cmbJarvisLang);

        var cmbVoiceMode = CreateComboBox(vi ? new[] { "Giọng Windows", "Giọng Việt AI cũ (R1 đã cài)", "Giọng Việt AI (R2 đã cài)" }
            : new[] { "Windows voice", "Legacy Vietnamese AI (installed R1)", "Vietnamese AI (installed R2)" },
            _settings.JarvisVietnameseVoiceMode == "bundled" ? 2 : _settings.JarvisVietnameseVoiceMode == "local" ? 1 : 0);
        cmbVoiceMode.Width = 350;
        _cmbVietnameseVoice = cmbVoiceMode;
        cmbVoiceMode.SelectedIndexChanged += (_, _) =>
        {
            if (_loading) return;
            _jarvisVoice?.StopSpeaking();
            _settings.JarvisVietnameseVoiceMode = cmbVoiceMode.SelectedIndex == 2 ? "bundled" : cmbVoiceMode.SelectedIndex == 1 ? "local" : "windows";
            _localVoiceStatus = null;
            SettingsService.SaveAsync(_settings);
            UpdateJarvisVoiceStatusLabel(_settings.IsVietnamese);
            _onChanged();
        };
        AddRow(grid, vi ? "Bộ đọc tiếng Việt" : "Vietnamese speech engine", cmbVoiceMode);

        // Vietnamese Voice Status + Test Voice + Install Windows OneCore Vietnamese Voice Pack
        var viVoiceCol = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = Padding.Empty
        };
        _lblJarvisVoiceStatus = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(560, 0),
            Font = new Font("Segoe UI", 8.6f, FontStyle.Bold),
            BackColor = Color.Transparent,
            Margin = new Padding(0, 2, 0, 6)
        };
        UpdateJarvisVoiceStatusLabel(vi);

        var viBtnRow = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.Transparent,
            Margin = Padding.Empty
        };
        var btnTestVoice = new Button
        {
            Text = vi ? "Nghe thử giọng tiếng Việt" : "Test Pulse Voice",
            AutoSize = true,
            Height = 30,
            Font = new Font("Segoe UI", 8.6f, FontStyle.Bold),
            Padding = new Padding(10, 0, 10, 0),
            Margin = new Padding(0, 0, 10, 4),
            Cursor = Cursors.Hand
        };
        ThemePalette.StylePrimaryButton(btnTestVoice);VectorIcons.Set(btnTestVoice,"volume");
        btnTestVoice.Click += (_, _) =>
        {
            bool local = _settings.JarvisVietnameseVoiceMode == "local";
            bool bundled = _settings.JarvisVietnameseVoiceMode == "bundled";
            if (!local && !bundled) _jarvisVoice?.RefreshInstalledVoices();
            _localVoiceStatus = null;
            UpdateJarvisVoiceStatusLabel(_settings.IsVietnamese);
            bool speakVi = true;
            _jarvisVoice?.Speak(
                "Xin chào, tôi là Pulse, trợ lý của SysPulse Monitor. Hệ thống giọng nói Tiếng Việt đang hoạt động sẵn sàng hỗ trợ bạn.",
                "Hello, sir. Pulse voice synthesis is online and ready to assist.",
                speakVi,
                _settings.JarvisVoiceRate,
                _settings.JarvisVoiceVolume, local, bundled);
        };

        var btnInstallViVoice = new Button
        {
            Text = vi ? "Cài giọng tiếng Việt (Windows)" : "Install Vietnamese Voice (Windows)",
            AutoSize = true,
            Height = 30,
            Font = new Font("Segoe UI", 8.6f, FontStyle.Bold),
            Padding = new Padding(10, 0, 10, 0),
            Margin = new Padding(0, 0, 0, 4),
            Cursor = Cursors.Hand
        };
        ThemePalette.StyleNeutralButton(btnInstallViVoice);VectorIcons.Set(btnInstallViVoice,"download");
        btnInstallViVoice.Click += (_, _) =>
        {
            JarvisVoiceService.OpenWindowsVietnameseVoiceSettings();
            MessageBox.Show(this,
                vi ? "Đã mở Cài đặt Giọng nói Windows (Cài đặt → Thời gian & ngôn ngữ → Giọng nói).\n\nCách cài giọng Tiếng Việt bản địa (Microsoft An):\n1. Kéo xuống mục 'Quản lý giọng nói' → bấm 'Thêm giọng nói'\n2. Tìm 'Tiếng Việt' → tích chọn → bấm 'Thêm'\n3. Đợi Windows tải xong rồi bấm lại 'Nghe thử giọng tiếng Việt' tại đây!"
                   : "Opened Windows Speech Settings (Settings → Time & language → Speech).\n\nTo install native Vietnamese voice (Microsoft An):\n1. Scroll to 'Manage voices' → click 'Add voices'\n2. Search 'Vietnamese' → check it → click 'Add'\n3. Once installed, click 'Test Pulse Voice' here!",
                "Pulse — Tiếng Việt",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        };

        var btnInstallLocal = new Button
        {
            AutoSize = true, Height = 30, Cursor = Cursors.Hand,
            Text = _jarvisVoice?.IsCompactVoiceUpdate==true ? (vi ? "Kiểm tra giọng Việt R2" : "Verify existing Vietnamese R2") : (vi ? "Chuẩn bị giọng Việt tích hợp" : "Prepare bundled Vietnamese voice"),
            Padding = new Padding(10, 0, 10, 0), Margin = new Padding(0, 0, 8, 4)
        };
        ThemePalette.StyleNeutralButton(btnInstallLocal, accentText:true);
        btnInstallLocal.Click += async (_, _) =>
        {
            if (_voiceInstallCts != null) { _voiceInstallCts.Cancel(); return; }
            if (_jarvisVoice == null || _jarvisVoice.BundledVoicePreparationState == "preparing") return;
            using var cts = new CancellationTokenSource();
            _voiceInstallCts = cts;
            btnInstallLocal.Text = vi ? "Dừng chuẩn bị" : "Cancel preparation";
            try
            {
                var progress = new Progress<string>(status =>
                {
                    if (IsDisposed) return;
                    _localVoiceStatus = status;
                    if (_lblJarvisVoiceStatus != null && !_lblJarvisVoiceStatus.IsDisposed)
                    {
                        _lblJarvisVoiceStatus.Text = status;
                        _lblJarvisVoiceStatus.ForeColor = ThemePalette.AccentCyan;
                    }
                });
                await _jarvisVoice.InstallBundledVoiceAsync(progress,cts.Token);
                if (IsDisposed) return;
                _localVoiceStatus = null;
                _jarvisVoice.StopSpeaking();
                if (!_jarvisVoice.IsCompactVoiceUpdate) _settings.JarvisVietnameseVoiceMode = "bundled";
                if (!_jarvisVoice.IsCompactVoiceUpdate && _cmbVietnameseVoice != null && !_cmbVietnameseVoice.IsDisposed)
                {
                    bool previousLoading = _loading; _loading = true;
                    _cmbVietnameseVoice.SelectedIndex = 2; _loading = previousLoading;
                }
                SettingsService.Save(_settings);
                UpdateJarvisVoiceStatusLabel(_settings.IsVietnamese);
                _onChanged();
            }
            catch(OperationCanceledException)
            {
                _localVoiceStatus = "voice:cancel";
                UpdateJarvisVoiceStatusLabel(_settings.IsVietnamese);
            }
            catch(Exception ex)
            {
                _localVoiceStatus = "voice:prepare-error";
                UpdateJarvisVoiceStatusLabel(_settings.IsVietnamese);
            }
            finally
            {
                if (_voiceInstallCts == cts) _voiceInstallCts=null;
                if (!btnInstallLocal.IsDisposed) btnInstallLocal.Text = _jarvisVoice.IsCompactVoiceUpdate ? (vi ? "Kiểm tra giọng Việt R2" : "Verify existing Vietnamese R2") : (vi ? "Chuẩn bị giọng Việt tích hợp" : "Prepare bundled Vietnamese voice");
            }
        };
        viBtnRow.Controls.Add(btnTestVoice);
        viBtnRow.Controls.Add(btnInstallLocal);
        viBtnRow.Controls.Add(btnInstallViVoice);
        ActionRowLayout.Apply(viBtnRow,30);
        viVoiceCol.Controls.Add(_lblJarvisVoiceStatus);
        viVoiceCol.Controls.Add(viBtnRow);
        AddRow(grid, vi ? "Giọng tiếng Việt" : "Vietnamese Voice", viVoiceCol);

        var chkOrb = CreateCheckBox(vi ? "Hiện biểu tượng Pulse trên màn hình (bấm vào hoặc Ctrl+Alt+J để trò chuyện)" : "Show Pulse on desktop (click or press Ctrl+Alt+J)", _settings.ShowJarvisOrb);
        chkOrb.CheckedChanged += (_, _) => { if (!_loading) { _settings.ShowJarvisOrb = chkOrb.Checked; SaveAndNotify(); } };
        AddRow(grid, vi ? "Quả cầu nổi" : "Floating Orb", chkOrb);

        var voiceWrap = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, BackColor = Color.Transparent };
        var chkVoice = CreateCheckBox(vi ? "Bật giọng nói phản hồi & đọc cảnh báo tự động" : "Enable Pulse spoken voice briefings & alerts", _settings.JarvisVoiceEnabled);
        var chkProactive = CreateCheckBox(vi ? "Chủ động cảnh báo & hướng dẫn xử lý khi quá nhiệt, đầy RAM/ổ C:, pin yếu hoặc đầy" : "Proactive alerts and guidance (overheating, memory, storage or battery)", _settings.JarvisProactiveAlerts);
        var chkGreet = CreateCheckBox(vi ? "Chào và tóm tắt tình trạng máy khi mở Pulse" : "Greet and summarize system health when opening Pulse", _settings.JarvisStartupGreeting);
        chkVoice.CheckedChanged += (_, _) => { if (!_loading) { _settings.JarvisVoiceEnabled = chkVoice.Checked; SaveAndNotify(); } };
        chkProactive.CheckedChanged += (_, _) => { if (!_loading) { _settings.JarvisProactiveAlerts = chkProactive.Checked; SaveAndNotify(); } };
        chkGreet.CheckedChanged += (_, _) => { if (!_loading) { _settings.JarvisStartupGreeting = chkGreet.Checked; SaveAndNotify(); } };
        voiceWrap.Controls.AddRange(new Control[] { chkVoice, chkProactive, chkGreet });
        AddRow(grid, vi ? "Giọng nói & Cảnh báo" : "Voice & alerts", voiceWrap);

        var habits = CreateCheckBox(vi ? "Theo dõi thời gian tương tác (chỉ lưu tổng theo ngày trên máy)" : "Track input time (daily totals stored locally only)", _settings.EnableUsageHabits);
        var habitReminder = CreateCheckBox(vi ? "Nhắc nghỉ ngơi" : "Break reminder", _settings.EnableUsageBreakReminder);
        var habitMinutes = CreateNumeric(20,120,Math.Clamp(_settings.UsageBreakMinutes,20,120));
        habitReminder.Enabled=habitMinutes.Enabled=_settings.EnableUsageHabits;
        var habitFlow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, BackColor = Color.Transparent };
        var habitTiming = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = Color.Transparent };
        habitTiming.Controls.AddRange(new Control[]{habitReminder,habitMinutes,MakeInlineLabel(vi?"phút":"min")});
        habits.CheckedChanged+=(_,_)=>{if(!_loading){_settings.EnableUsageHabits=habits.Checked;habitReminder.Enabled=habitMinutes.Enabled=habits.Checked;SaveAndNotify();}};
        habitReminder.CheckedChanged+=(_,_)=>{if(!_loading){_settings.EnableUsageBreakReminder=habitReminder.Checked;SaveAndNotify();}};
        habitMinutes.ValueChanged+=(_,_)=>{if(!_loading){_settings.UsageBreakMinutes=(int)habitMinutes.Value;SaveAndNotify();}};
        habitFlow.Controls.AddRange(new Control[]{habits,habitTiming});
        AddRow(grid,vi?"Thói quen sử dụng":"Usage habits",habitFlow);

        var tuneFlow = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = Color.Transparent };
        var numVol = CreateNumeric(10, 100, _settings.JarvisVoiceVolume);
        var numRate = CreateNumeric(-4, 4, _settings.JarvisVoiceRate);
        var numOrbSize = CreateNumeric(56, 96, _settings.JarvisOrbSize);
        numVol.ValueChanged += (_, _) => { if (!_loading) { _settings.JarvisVoiceVolume = (int)numVol.Value; SaveAndNotify(); } };
        numRate.ValueChanged += (_, _) => { if (!_loading) { _settings.JarvisVoiceRate = (int)numRate.Value; SaveAndNotify(); } };
        numOrbSize.ValueChanged += (_, _) => { if (!_loading) { _settings.JarvisOrbSize = (int)numOrbSize.Value; SaveAndNotify(); } };
        tuneFlow.Controls.Add(MakeInlineLabel(vi ? "Âm lượng (%):" : "Volume (%):"));
        tuneFlow.Controls.Add(numVol);
        tuneFlow.Controls.Add(MakeInlineLabel(vi ? "  Tốc độ (-4..4):" : "  Rate (-4..4):"));
        tuneFlow.Controls.Add(numRate);
        tuneFlow.Controls.Add(MakeInlineLabel(vi ? "  Cỡ biểu tượng (px):" : "  Orb Size (px):"));
        tuneFlow.Controls.Add(numOrbSize);
        AddRow(grid, vi ? "Tinh chỉnh" : "Voice & Size", tuneFlow);

        var behFlow = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = Color.Transparent };
        var chkLock = CreateCheckBox(vi ? "Khóa vị trí quả cầu" : "Lock Orb Position", _settings.JarvisLockPosition);
        var chkFs = CreateCheckBox(vi ? "Tự ẩn khi mở game/video toàn màn hình" : "Auto-hide in Fullscreen", _settings.JarvisHideInFullscreen);
        chkLock.CheckedChanged += (_, _) => { if (!_loading) { _settings.JarvisLockPosition = chkLock.Checked; SaveAndNotify(); } };
        chkFs.CheckedChanged += (_, _) => { if (!_loading) { _settings.JarvisHideInFullscreen = chkFs.Checked; SaveAndNotify(); } };
        behFlow.Controls.AddRange(new Control[] { chkLock, chkFs });
        AddRow(grid, vi ? "Tương tác" : "Behavior", behFlow);

        card.Controls.Add(grid);
        return card;
    }

    private void ShowVoiceError(string message)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try
        {
            BeginInvoke((Action)(() =>
            {
                if (IsDisposed) return;
                _localVoiceStatus = message;
                UpdateJarvisVoiceStatusLabel(_settings.IsVietnamese);
            }));
        }
        catch { }
    }

    private void RefreshBundledVoiceStatus()
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke((Action)(()=>UpdateJarvisVoiceStatusLabel(_settings.IsVietnamese))); } catch { }
    }

    private void UpdateJarvisVoiceStatusLabel(bool vi)
    {
        if (_lblJarvisVoiceStatus == null || _lblJarvisVoiceStatus.IsDisposed) return;
        if (!string.IsNullOrWhiteSpace(_localVoiceStatus))
        {
            _lblJarvisVoiceStatus.Text = FormattingHelper.VoiceStatusLabel(_localVoiceStatus,vi);
            _lblJarvisVoiceStatus.ForeColor = ThemePalette.AccentAmber;
            return;
        }
        string preparation = _jarvisVoice?.BundledVoicePreparationState ?? "idle";
        if (preparation=="preparing")
        {
            _lblJarvisVoiceStatus.Text = vi ? "Đang chuẩn bị giọng Việt R2 ngoại tuyến…" : "Preparing bundled Vietnamese R2 offline…";
            _lblJarvisVoiceStatus.ForeColor = ThemePalette.AccentCyan;
            return;
        }
        if (_settings.JarvisVietnameseVoiceMode == "bundled")
        {
            if (_jarvisVoice?.IsCompactVoiceUpdate==true && !_jarvisVoice.BundledVoiceFilesPresent)
            {
                _lblJarvisVoiceStatus.Text=vi ? "R2 chưa có. Bản cập nhật gọn không kèm giọng; cần bộ cài đầy đủ cùng phiên bản hoặc mới hơn." : "R2 missing. Compact update excludes the voice pack; use full same-or-newer Setup.";
                _lblJarvisVoiceStatus.ForeColor=ThemePalette.AccentAmber;
                return;
            }
            if (preparation=="failed")
            {
                _lblJarvisVoiceStatus.Text = vi ? "Không xác minh được R2; tệp cũ không bị ghi đè." : "R2 verification failed; existing files were not overwritten.";
                _lblJarvisVoiceStatus.ForeColor = ThemePalette.AccentAmber;
                return;
            }
            bool present = _jarvisVoice?.BundledVoiceFilesPresent == true;
            _lblJarvisVoiceStatus.Text = present
                ? (vi ? "Giọng Việt AI R2. Xác minh khi phát." : "Vietnamese AI R2. Verified before playback.")
                : (vi ? "Gói có sẵn. Tự chuẩn bị ngoại tuyến hoặc bấm Chuẩn bị." : "Included package. Prepared offline automatically or click Prepare.");
            _lblJarvisVoiceStatus.ForeColor = present ? ThemePalette.AccentEmerald : ThemePalette.AccentAmber;
            return;
        }
        if (_settings.JarvisVietnameseVoiceMode == "local")
        {
            bool present = _jarvisVoice?.LocalVoiceFilesPresent == true;
            _lblJarvisVoiceStatus.Text = present
                ? (vi ? "Giọng Việt AI cục bộ: VAIS1000 / Piper. Xác minh khi phát." : "Local Vietnamese VAIS1000 / Piper. Verified before playback.")
                : (vi ? "Giọng R1 chưa có. Dùng giọng Windows hoặc R2 đã cài." : "Legacy R1 voice missing. Use Windows or installed R2.");
            _lblJarvisVoiceStatus.ForeColor = present ? ThemePalette.AccentEmerald : ThemePalette.AccentAmber;
            return;
        }
        bool hasVi = _jarvisVoice?.HasVietnameseVoice == true;
        string vName = _jarvisVoice?.ActiveVietnameseVoiceDisplayName ?? "";
        _lblJarvisVoiceStatus.Text = hasVi
            ? (vi ? $"Giọng Windows: {vName}" : $"Windows voice: {vName}")
            : (vi ? "Chưa có giọng Việt Windows. Có thể chọn giọng Việt AI R2." : "Windows Vietnamese voice not installed. Bundled R2 is available as an option.");
        _lblJarvisVoiceStatus.ForeColor = hasVi ? ThemePalette.AccentEmerald : ThemePalette.AccentAmber;
    }

    private Panel BuildFloatingCard(bool vi)
    {
        var card = CreateCard(vi ? "Cửa sổ nổi luôn trên cùng" : "Always-on-Top Floating Overlay");
        var grid = CreateFormTable(2);

        var chkShow = CreateCheckBox(vi ? "Bật hiển thị cửa sổ nổi trên màn hình" : "Enable Floating Overlay Widget", _settings.ShowFloatingOverlay);
        chkShow.CheckedChanged += (_, _) => { if (!_loading) { _settings.ShowFloatingOverlay = chkShow.Checked; SaveAndNotify(); } };
        AddRow(grid, vi ? "Trạng thái" : "Enabled", chkShow);

        var cmbLayout = CreateComboBox(
            vi ? new[] { "Thanh ngang gọn", "Thẻ dọc" }
               : new[] { "Compact Horizontal Bar", "Vertical Card Stack" },
            (int)_settings.FloatingLayout);
        cmbLayout.SelectedIndexChanged += (_, _) =>
        {
            if (_loading) return;
            _settings.FloatingLayout = (OverlayLayoutMode)cmbLayout.SelectedIndex;
            SaveAndNotify();
        };
        AddRow(grid, vi ? "Kiểu bố cục" : "Layout Style", cmbLayout);

        var styleFlow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.Transparent };
        var numOpacity = CreateNumeric(30, 100, (decimal)Math.Round(_settings.FloatingOpacity * 100));
        var numFont = CreateNumeric(8, 16, (decimal)Math.Round(_settings.FloatingFontSize));
        numOpacity.ValueChanged += (_, _) => { if (!_loading) { _settings.FloatingOpacity = (double)numOpacity.Value / 100.0; SaveAndNotify(); } };
        numFont.ValueChanged += (_, _) => { if (!_loading) { _settings.FloatingFontSize = (float)numFont.Value; SaveAndNotify(); } };
        styleFlow.Controls.Add(MakeInlineLabel(vi ? "Độ đục (%):" : "Opacity (%):"));
        styleFlow.Controls.Add(numOpacity);
        styleFlow.Controls.Add(MakeInlineLabel(vi ? "  Cỡ chữ:" : "  Font Size:"));
        styleFlow.Controls.Add(numFont);
        AddRow(grid, vi ? "Giao diện nổi" : "Appearance", styleFlow);

        var behFlow = new FlowLayoutPanel { AutoSize = true, WrapContents = true, MaximumSize = new Size(560, 0), BackColor = Color.Transparent };
        var chkLock = CreateCheckBox(vi ? "Khóa vị trí" : "Lock Position", _settings.FloatingLockPosition);
        var chkClick = CreateCheckBox(vi ? "Xuyên chuột (Ctrl+Alt+X)" : "Click-through (Ctrl+Alt+X)", _settings.FloatingClickThrough);
        var chkFs = CreateCheckBox(vi ? "Tự ẩn khi toàn màn hình" : "Auto-hide in Fullscreen", _settings.FloatingHideInFullscreen);
        chkLock.CheckedChanged += (_, _) => { if (!_loading) { _settings.FloatingLockPosition = chkLock.Checked; SaveAndNotify(); } };
        chkClick.CheckedChanged += (_, _) => { if (!_loading) { _settings.FloatingClickThrough = chkClick.Checked; SaveAndNotify(); } };
        chkFs.CheckedChanged += (_, _) => { if (!_loading) { _settings.FloatingHideInFullscreen = chkFs.Checked; SaveAndNotify(); } };
        behFlow.Controls.AddRange(new Control[] { chkLock, chkClick, chkFs });
        AddRow(grid, vi ? "Tùy chọn tương tác" : "Behavior", behFlow);

        AddRow(grid, vi ? "Thông số hiển thị nổi" : "Visible Metrics", BuildMetricCheckboxes(_settings.FloatingMetrics, vi));

        card.Controls.Add(grid);
        return card;
    }

    private Panel BuildTaskbarCard(bool vi)
    {
        var card = CreateCard(vi ? "Hiển thị thông số trên thanh tác vụ (Windows 10/11)" : "Taskbar Overlay Bar (Windows 10 & 11)");
        var grid = CreateFormTable(2);

        var chkShow = CreateCheckBox(vi ? "Hiện thông số trên thanh tác vụ" : "Enable Taskbar Monitor Bar", _settings.ShowTaskbarOverlay);
        chkShow.CheckedChanged += (_, _) => { if (!_loading) { _settings.ShowTaskbarOverlay = chkShow.Checked; SaveAndNotify(); } };
        AddRow(grid, vi ? "Trạng thái" : "Enabled", chkShow);

        // Multi-Monitor selector
        var monOptions = new List<string> { vi ? "Màn hình chính" : "Primary Monitor" };
        var screens = Screen.AllScreens;
        for (int i = 0; i < screens.Length; i++)
            monOptions.Add($"{(vi ? "Màn hình" : "Monitor")} #{i + 1} ({screens[i].Bounds.Width}×{screens[i].Bounds.Height}{(screens[i].Primary ? " ★" : "")})");

        int selMon = Math.Clamp(_settings.TaskbarMonitorIndex, 0, monOptions.Count - 1);
        var cmbMonitor = CreateComboBox(monOptions.ToArray(), selMon);
        cmbMonitor.SelectedIndexChanged += (_, _) =>
        {
            if (_loading) return;
            _settings.TaskbarMonitorIndex = cmbMonitor.SelectedIndex;
            SaveAndNotify();
        };
        AddRow(grid, vi ? "Màn hình hiển thị" : "Target Monitor", cmbMonitor);

        var cmbAnchor = CreateComboBox(
            vi ? new[] { "Ưu tiên cạnh khay hệ thống", "Ưu tiên bên trái", "Ưu tiên vị trí tùy chỉnh" }
               : new[] { "Right - Near System Tray (Recommended)", "Left Side (Ideal for Win 11 centered)", "Custom X Offset" },
            (int)_settings.TaskbarAnchor);
        cmbAnchor.SelectedIndexChanged += (_, _) =>
        {
            if (_loading) return;
            _settings.TaskbarAnchor = (TaskbarAnchorMode)cmbAnchor.SelectedIndex;
            SaveAndNotify();
        };
        AddRow(grid, vi ? "Vị trí ưu tiên (tự tránh ứng dụng)" : "Preferred Taskbar Position", cmbAnchor);

        var numFlow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.Transparent };
        var numOffset = CreateNumeric(0, 2000, _settings.TaskbarOffsetX);
        var numFont = CreateNumeric(7, 13, (decimal)Math.Round(_settings.TaskbarFontSize));
        numOffset.ValueChanged += (_, _) => { if (!_loading) { _settings.TaskbarOffsetX = (int)numOffset.Value; SaveAndNotify(); } };
        numFont.ValueChanged += (_, _) => { if (!_loading) { _settings.TaskbarFontSize = (float)numFont.Value; SaveAndNotify(); } };
        numFlow.Controls.Add(MakeInlineLabel(vi ? "Độ lệch X (px):" : "X Offset (px):"));
        numFlow.Controls.Add(numOffset);
        numFlow.Controls.Add(MakeInlineLabel(vi ? "  Cỡ chữ:" : "  Font Size:"));
        numFlow.Controls.Add(numFont);
        AddRow(grid, vi ? "Căn chỉnh" : "Adjustment", numFlow);

        var optsFlow = new FlowLayoutPanel { AutoSize = true, WrapContents = true, MaximumSize = new Size(560, 0), BackColor = Color.Transparent };
        var chkTwoRow = CreateCheckBox(vi ? "Hiển thị 2 dòng gọn" : "Compact 2-Row Layout", _settings.TaskbarTwoRows);
        var chkAutoTheme = CreateCheckBox(vi ? "Khớp màu sáng/tối của thanh tác vụ" : "Auto-match Light/Dark Taskbar", _settings.TaskbarAutoTheme);
        var chkFs = CreateCheckBox(vi ? "Tự ẩn khi mở toàn màn hình" : "Auto-hide in Fullscreen", _settings.TaskbarHideInFullscreen);
        chkTwoRow.CheckedChanged += (_, _) => { if (!_loading) { _settings.TaskbarTwoRows = chkTwoRow.Checked; SaveAndNotify(); } };
        chkAutoTheme.CheckedChanged += (_, _) => { if (!_loading) { _settings.TaskbarAutoTheme = chkAutoTheme.Checked; SaveAndNotify(); } };
        chkFs.CheckedChanged += (_, _) => { if (!_loading) { _settings.TaskbarHideInFullscreen = chkFs.Checked; SaveAndNotify(); } };
        optsFlow.Controls.AddRange(new Control[] { chkTwoRow, chkAutoTheme, chkFs });
        AddRow(grid, vi ? "Hiển thị" : "Display", optsFlow);

        AddRow(grid, vi ? "Thông số trên thanh tác vụ" : "Taskbar Metrics", BuildMetricCheckboxes(_settings.TaskbarMetrics, vi));

        card.Controls.Add(grid);
        return card;
    }

    private Panel BuildTrayCard(bool vi)
    {
        var card = CreateCard(vi ? "Chỉ số trên khay hệ thống" : "Live Numeric System Tray Icons");
        var flow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, BackColor = Color.Transparent, Padding = new Padding(0, 6, 0, 4) };

        var c1 = CreateCheckBox(vi ? "Biểu tượng nhiệt độ CPU" : "CPU Temp Tray Icon", _settings.ShowTrayCpuTemp);
        var c2 = CreateCheckBox(vi ? "Biểu tượng nhiệt độ GPU" : "GPU Temp Tray Icon", _settings.ShowTrayGpuTemp);
        var c3 = CreateCheckBox(vi ? "Biểu tượng nhiệt độ ổ cứng (HDD/SSD)" : "Disk Temp Tray Icon", _settings.ShowTrayDiskTemp);
        var c4 = CreateCheckBox(vi ? "Biểu tượng độ chai pin (%)" : "Battery Wear % Tray Icon", _settings.ShowTrayBatteryWear);

        c1.CheckedChanged += (_, _) => { if (!_loading) { _settings.ShowTrayCpuTemp = c1.Checked; SaveAndNotify(); } };
        c2.CheckedChanged += (_, _) => { if (!_loading) { _settings.ShowTrayGpuTemp = c2.Checked; SaveAndNotify(); } };
        c3.CheckedChanged += (_, _) => { if (!_loading) { _settings.ShowTrayDiskTemp = c3.Checked; SaveAndNotify(); } };
        c4.CheckedChanged += (_, _) => { if (!_loading) { _settings.ShowTrayBatteryWear = c4.Checked; SaveAndNotify(); } };

        flow.Controls.AddRange(new Control[] { c1, c2, c3, c4 });
        card.Controls.Add(flow);
        return card;
    }

    private Panel BuildRemindersCard(bool vi)
    {
        var card = CreateCard(vi ? "Âm lịch, nhắc nhở, bảo vệ pin và cảnh báo" : "Lunar calendar, reminders, battery care and alerts");
        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 6, 0, 4)
        };

        var cToast = CreateCheckBox(vi ? "Hiện cửa sổ thông báo nhắc nhở nổi (Góc phải dưới)" : "Show floating toast notification popup", _settings.EnableReminderToasts);
        var cSound = CreateCheckBox(vi ? "Phát âm báo nhẹ khi có nhắc nhở / cảnh báo" : "Play gentle notification sound on alert", _settings.EnableReminderSound);
        var cLunar = CreateCheckBox(vi ? "Tự động nhắc ngày Mùng 1 & Ngày Rằm (15 Âm lịch)" : "Auto-remind on Lunar 1st & 15th (Full Moon) days", _settings.EnableMung1RamAutoRemind);
        var cTemp = CreateCheckBox(vi ? "Cảnh báo khi nhiệt độ CPU / GPU vượt ngưỡng nguy hiểm" : "Alert when CPU/GPU temperature exceeds critical threshold", _settings.EnableTempAlertNotification);
        var cDisk = CreateCheckBox(vi ? "Cảnh báo khi nhiệt độ ổ cứng HDD/SSD/NVMe quá nóng" : "Alert when HDD/SSD/NVMe temperature exceeds disk threshold", _settings.EnableDiskTempAlertNotification);
        var cBat = CreateCheckBox(vi ? "Cảnh báo khi pin yếu (≤ 20%)" : "Alert when laptop battery is low (≤ 20%)", _settings.EnableLowBatteryAlert);

        var limitRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.Transparent, Margin = Padding.Empty };
        var cLimit = CreateCheckBox(vi ? "Nhắc khi đang sạc và đạt (%):" : "Remind while charging at (%):", _settings.EnableBatteryChargeLimitAlert);
        var numLimit = CreateNumeric(50, 100, _settings.BatteryChargeLimitPercent);
        cLimit.CheckedChanged += (_, _) => { if (!_loading) { _settings.EnableBatteryChargeLimitAlert = cLimit.Checked; SaveAndNotify(); } };
        numLimit.ValueChanged += (_, _) => { if (!_loading) { _settings.BatteryChargeLimitPercent = (int)numLimit.Value; SaveAndNotify(); } };
        limitRow.Controls.Add(cLimit);
        limitRow.Controls.Add(numLimit);

        cToast.CheckedChanged += (_, _) => { if (!_loading) { _settings.EnableReminderToasts = cToast.Checked; SaveAndNotify(); } };
        cSound.CheckedChanged += (_, _) => { if (!_loading) { _settings.EnableReminderSound = cSound.Checked; SaveAndNotify(); } };
        cLunar.CheckedChanged += (_, _) => { if (!_loading) { _settings.EnableMung1RamAutoRemind = cLunar.Checked; SaveAndNotify(); } };
        cTemp.CheckedChanged += (_, _) => { if (!_loading) { _settings.EnableTempAlertNotification = cTemp.Checked; SaveAndNotify(); } };
        cDisk.CheckedChanged += (_, _) => { if (!_loading) { _settings.EnableDiskTempAlertNotification = cDisk.Checked; SaveAndNotify(); } };
        cBat.CheckedChanged += (_, _) => { if (!_loading) { _settings.EnableLowBatteryAlert = cBat.Checked; SaveAndNotify(); } };

        flow.Controls.AddRange(new Control[] { cToast, cSound, cLunar, cTemp, cDisk, cBat, limitRow });
        card.Controls.Add(flow);
        return card;
    }

    private Panel BuildMonitoringLogCard(bool vi)
    {
        var card = CreateCard(vi ? "Nhật ký theo dõi & Xuất báo cáo" : "Monitoring Log & Reports");
        var grid = CreateFormTable(2);
        var log = new Button
        {
            Name = "MonitoringCsvToggle", Width = 174, Height = 32,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold), Cursor = Cursors.Hand
        };
        _btnLogCsv = log;
        SyncLoggingState();
        log.Click += (_, _) => { ToggleLoggingRequested?.Invoke(); SyncLoggingState(); };
        _tips.SetToolTip(log, vi ? "Ghi liên tục cảm biến vào thư mục Nhật ký (CSV)." : "Record sensor readings to the Logs folder (CSV).");
        AddRow(grid, vi ? "Ghi nhật ký cảm biến (CSV)" : "Sensor telemetry (CSV)", log);

        var flow = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = Color.Transparent, Padding = Padding.Empty };
        var format = CreateComboBox(new[] { "TXT", "JSON" }, 0);
        format.Name = "MonitoringReportFormat";
        format.Width = 87;
        format.Margin = new Padding(0, 4, 8, 0);
        var export = new Button
        {
            Name = "MonitoringExportReport", Text = vi ? "Xuất báo cáo" : "Export report",
            Width = 140, Height = 32, Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            Margin = Padding.Empty, Cursor = Cursors.Hand
        };
        ThemePalette.StylePrimaryButton(export);
        export.Click += (_, _) => ExportReportRequested?.Invoke(format.SelectedIndex == 1);
        flow.Controls.Add(format);
        flow.Controls.Add(export);
        AddRow(grid, vi ? "Báo cáo phần cứng" : "Hardware report", flow);
        card.Controls.Add(grid);
        return card;
    }

    private Panel BuildBackupCard(bool vi)
    {
        var card = CreateCard(vi ? "Sao lưu & Khôi phục cấu hình + Nhắc nhở" : "Backup & Restore Configuration + Reminders");
        var flow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, BackColor = Color.Transparent, Padding = new Padding(0, 8, 0, 4) };

        var btnExport = new Button
        {
            Text = vi ? "Sao lưu (.json)" : "Export Backup (.json)",
            Width = 190,
            Height = 32,
            Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 12, 0)
        };
        ThemePalette.StylePrimaryButton(btnExport);
        btnExport.Click += (_, _) =>
        {
            using var sfd = new SaveFileDialog
            {
                Title = vi ? "Sao lưu cấu hình & nhắc nhở" : "Export Backup",
                Filter = vi ? "Bản sao lưu SysPulse (*.json)|*.json" : "SysPulse backup (*.json)|*.json",
                FileName = $"SysPulse-Backup-{DateTime.Now:yyyyMMdd}.json"
            };
            if (sfd.ShowDialog(this) == DialogResult.OK)
            {
                try
                {
                    SettingsService.ExportBackup(sfd.FileName, _settings, _reminders.Items);
                    MessageBox.Show(this,
                        vi ? $"Đã sao lưu thành công tại:\n{sfd.FileName}" : $"Backup saved to:\n{sfd.FileName}",
                        "SysPulse Monitor", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, FormattingHelper.OperationErrorLabel(ex,vi), vi ? "Lỗi sao lưu" : "Backup error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        };

        var btnImport = new Button
        {
            Text = vi ? "Khôi phục (.json)" : "Restore Backup (.json)",
            Width = 190,
            Height = 32,
            Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        ThemePalette.StyleNeutralButton(btnImport);
        btnImport.Click += (_, _) =>
        {
            using var ofd = new OpenFileDialog
            {
                Title = vi ? "Chọn tệp sao lưu SysPulse" : "Select SysPulse Backup File",
                Filter = vi ? "Bản sao lưu SysPulse (*.json)|*.json" : "SysPulse backup (*.json)|*.json"
            };
            if (ofd.ShowDialog(this) == DialogResult.OK)
            {
                try
                {
                    var bundle = SettingsService.ImportBackup(ofd.FileName);
                    var confirmed = MessageBox.Show(this,
                        vi ? $"Khôi phục cấu hình và {bundle.Reminders.Count} nhắc nhở? Dữ liệu hiện tại sẽ được thay thế. Giữ nguyên tùy chọn khởi động Windows."
                           : $"Restore settings and {bundle.Reminders.Count} reminders? Current data will be replaced. Windows startup stays unchanged.",
                        "SysPulse Monitor", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                    if (confirmed != DialogResult.Yes) return;
                    bundle.Settings.StartWithWindows = _settings.StartWithWindows;
                    bundle.Settings.StartMinimized = _settings.StartMinimized;
                    bundle.Settings.RememberSensorAccess = _settings.RememberSensorAccess;
                    bundle.Settings.LegacyStartupMigrationHandled = _settings.LegacyStartupMigrationHandled;
                    var previous = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(_settings))!;
                    string recovery=Path.Combine(SettingsService.SettingsDirectory,"Recovery","BeforeRestore-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")+".json");
                    SettingsService.ExportBackup(recovery,previous,_reminders.Items);
                    RestoreTransaction.Apply(previous,bundle.Settings,bundle.Reminders,SettingsService.SaveChecked,_reminders.ReplaceAll);
                    CopySettings(bundle.Settings,_settings);
                    _onBackupRestored();
                    bool restoredVi = _settings.IsVietnamese;
                    MessageBox.Show(this,
                        restoredVi ? "Đã khôi phục cấu hình và danh sách nhắc nhở thành công!" : "Configuration and reminders restored successfully!",
                        "SysPulse Monitor", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, FormattingHelper.OperationErrorLabel(ex,vi), vi ? "Lỗi khôi phục" : "Restore error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        };

        flow.Controls.Add(btnExport);
        flow.Controls.Add(btnImport);
        ActionRowLayout.Apply(flow,30);
        card.Controls.Add(flow);
        return card;
    }

    private static void CopySettings(AppSettings src, AppSettings dst)
    {
        dst.Language = src.Language;
        dst.ThemeMode = src.ThemeMode;
        dst.UseFahrenheit = src.UseFahrenheit;
        dst.RefreshIntervalMs = src.RefreshIntervalMs;
        dst.StartWithWindows = src.StartWithWindows;
        dst.StartMinimized = src.StartMinimized;
        dst.RememberSensorAccess = src.RememberSensorAccess;
        dst.LegacyStartupMigrationHandled = src.LegacyStartupMigrationHandled;
        dst.MinimizeToTrayOnClose = src.MinimizeToTrayOnClose;
        dst.EnableGlobalHotkeys = src.EnableGlobalHotkeys;
        dst.TempWarningC = src.TempWarningC;
        dst.TempCriticalC = src.TempCriticalC;
        dst.DiskTempAlertC = src.DiskTempAlertC;
        dst.EnableBatteryChargeLimitAlert = src.EnableBatteryChargeLimitAlert;
        dst.BatteryChargeLimitPercent = src.BatteryChargeLimitPercent;
        dst.EnableReminderToasts = src.EnableReminderToasts;
        dst.EnableReminderSound = src.EnableReminderSound;
        dst.EnableMung1RamAutoRemind = src.EnableMung1RamAutoRemind;
        dst.EnableTempAlertNotification = src.EnableTempAlertNotification;
        dst.EnableDiskTempAlertNotification = src.EnableDiskTempAlertNotification;
        dst.EnableLowBatteryAlert = src.EnableLowBatteryAlert;
        dst.TaskbarMonitorIndex = src.TaskbarMonitorIndex;
        dst.ShowFloatingOverlay = src.ShowFloatingOverlay;
        dst.FloatingLayout = src.FloatingLayout;
        dst.FloatingOpacity = src.FloatingOpacity;
        dst.FloatingFontSize = src.FloatingFontSize;
        dst.FloatingClickThrough = src.FloatingClickThrough;
        dst.FloatingLockPosition = src.FloatingLockPosition;
        dst.FloatingHideInFullscreen = src.FloatingHideInFullscreen;
        dst.FloatingX = src.FloatingX;
        dst.FloatingY = src.FloatingY;
        dst.FloatingBgHex = src.FloatingBgHex;
        dst.FloatingTextHex = src.FloatingTextHex;
        dst.FloatingMetrics = src.FloatingMetrics;
        dst.ShowTaskbarOverlay = src.ShowTaskbarOverlay;
        dst.TaskbarAnchor = src.TaskbarAnchor;
        dst.TaskbarOffsetX = src.TaskbarOffsetX;
        dst.TaskbarTwoRows = src.TaskbarTwoRows;
        dst.TaskbarAutoTheme = src.TaskbarAutoTheme;
        dst.TaskbarHideInFullscreen = src.TaskbarHideInFullscreen;
        dst.TaskbarFontSize = src.TaskbarFontSize;
        dst.TaskbarMetrics = src.TaskbarMetrics;
        dst.ShowTrayCpuTemp = src.ShowTrayCpuTemp;
        dst.ShowTrayGpuTemp = src.ShowTrayGpuTemp;
        dst.ShowTrayDiskTemp = src.ShowTrayDiskTemp;
        dst.ShowTrayBatteryWear = src.ShowTrayBatteryWear;
        dst.ShowJarvisOrb = src.ShowJarvisOrb;
        dst.JarvisVietnameseVoiceMode = src.JarvisVietnameseVoiceMode;
        dst.JarvisVoiceLanguage = src.JarvisVoiceLanguage;
        dst.JarvisVoiceEnabled = src.JarvisVoiceEnabled;
        dst.JarvisProactiveAlerts = src.JarvisProactiveAlerts;
        dst.JarvisStartupGreeting = src.JarvisStartupGreeting;
        dst.JarvisVoiceRate = src.JarvisVoiceRate;
        dst.JarvisVoiceVolume = src.JarvisVoiceVolume;
        dst.JarvisOrbSize = src.JarvisOrbSize;
        dst.JarvisOrbX = src.JarvisOrbX;
        dst.JarvisOrbY = src.JarvisOrbY;
        dst.JarvisLockPosition = src.JarvisLockPosition;
        dst.JarvisHideInFullscreen = src.JarvisHideInFullscreen;
    }

    private Control BuildMetricCheckboxes(MetricSelection sel, bool vi)
    {
        var panel = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = true,
            MaximumSize = new Size(560, 0),
            BackColor = Color.Transparent
        };

        void AddToggle(string text, bool initial, Action<bool> setter)
        {
            var cb = CreateCheckBox(text, initial);
            cb.Margin = new Padding(0, 2, 14, 4);
            cb.CheckedChanged += (_, _) => { if (!_loading) { setter(cb.Checked); SaveAndNotify(); } };
            panel.Controls.Add(cb);
        }

        AddToggle(vi ? "Nhiệt độ CPU" : "CPU Temp", sel.CpuTemp, v => sel.CpuTemp = v);
        AddToggle(vi ? "Tải CPU (%)" : "CPU Load (%)", sel.CpuLoad, v => sel.CpuLoad = v);
        AddToggle(vi ? "Xung nhịp CPU" : "CPU Clock", sel.CpuClock, v => sel.CpuClock = v);
        AddToggle(vi ? "Công suất CPU (W)" : "CPU Power (W)", sel.CpuPower, v => sel.CpuPower = v);
        AddToggle(vi ? "Nhiệt độ GPU" : "GPU Temp", sel.GpuTemp, v => sel.GpuTemp = v);
        AddToggle(vi ? "Tải GPU (%)" : "GPU Load (%)", sel.GpuLoad, v => sel.GpuLoad = v);
        AddToggle(vi ? "RAM sử dụng" : "RAM Usage", sel.RamUsage, v => sel.RamUsage = v);
        AddToggle(vi ? "Nhiệt độ HDD/SSD" : "HDD/SSD Temp", sel.DiskTemp, v => sel.DiskTemp = v);
        AddToggle(vi ? "Hiện từng ổ cứng" : "List Each Drive", sel.DiskAllDrives, v => sel.DiskAllDrives = v);
        AddToggle(vi ? "Phần trăm Pin" : "Battery %", sel.BatteryPercent, v => sel.BatteryPercent = v);
        AddToggle(vi ? "Độ chai pin (%)" : "Battery Wear %", sel.BatteryWear, v => sel.BatteryWear = v);
        AddToggle(vi ? "Tốc độ mạng (↓/↑)" : "Network Speed", sel.NetSpeed, v => sel.NetSpeed = v);
        AddToggle(vi ? "Tốc độ quạt (RPM)" : "Fan RPM", sel.FanRpm, v => sel.FanRpm = v);
        AddToggle(vi ? "Âm lịch (Ngày/Tháng)" : "Lunar Date", sel.LunarDate, v => sel.LunarDate = v);
        AddToggle(vi ? "Đồng hồ (HH:mm)" : "Clock (HH:mm)", sel.ClockTime, v => sel.ClockTime = v);

        return panel;
    }

    private void SaveAndNotify()
    {
        SettingsService.Save(_settings);
        _onChanged();
    }

    // Forms contain many native child controls. Transparent label/layout trees
    // repaint every ancestor card for each child; keep the rounded outer card,
    // but use the current opaque card fill for form interiors.
    private static void ApplyOpaqueFormSurface(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            if (child is Panel or Label or CheckBox)
                child.BackColor = ThemePalette.BgCard;
            ApplyOpaqueFormSurface(child);
        }
    }

    public void ApplyThemeInPlace()
    {
        if (_flow == null || _flow.IsDisposed) return;
        foreach (var section in _sections)
            if (section.Body != null) ApplyOpaqueFormSurface(section.Body);
        SyncThemeSelector();
        SyncJarvisLanguageSelector();
        SyncLoggingState();
    }

    private static Panel CreateCard(string title)
    {
        var card = new Panel
        {
            BackColor = ThemePalette.BgCard,
            Tag = "card",
            Padding = new Padding(16, 12, 16, 14),
            Margin = new Padding(0, 0, 0, 14),
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink
        };
        ThemePalette.ApplyCardSurfacePaint(card, 14);

        var lbl = new Label
        {
            Name = "cardTitle",
            Text = title,
            Dock = DockStyle.Top,
            Height = 28,
            Font = new Font("Segoe UI", 10.2f, FontStyle.Bold),
            ForeColor = ThemePalette.AccentCyan,
            BackColor = Color.Transparent,
            Tag = "accent"
        };
        card.Controls.Add(lbl);
        return card;
    }

    private static TableLayoutPanel CreateFormTable(int cols)
    {
        var tbl = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = cols,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 6, 0, 0)
        };
        tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210));
        tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return tbl;
    }

    private static void AddRow(TableLayoutPanel tbl, string label, Control ctrl)
    {
        int row = tbl.RowCount++;
        tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var lbl = new Label
        {
            Text = label,
            AutoSize = true,
            ForeColor = ThemePalette.TextSecondary,
            Tag = "secondary",
            Font = new Font("Segoe UI", 9f),
            Margin = new Padding(0, 7, 10, 6)
        };
        ctrl.Margin = new Padding(0, 4, 0, 6);
        tbl.Controls.Add(lbl, 0, row);
        tbl.Controls.Add(ctrl, 1, row);
    }

    private static ComboBox CreateComboBox(string[] items, int selectedIndex)
    {
        var cmb = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 300,
            BackColor = ThemePalette.BgInput,
            ForeColor = ThemePalette.TextPrimary,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9f)
        };
        ThemePalette.StyleComboBox(cmb);
        cmb.Items.AddRange(items);
        cmb.SelectedIndex = Math.Clamp(selectedIndex, 0, items.Length - 1);
        return cmb;
    }

    private static NumericUpDown CreateNumeric(decimal min, decimal max, decimal val) => new()
    {
        Minimum = min,
        Maximum = max,
        Value = Math.Clamp(val, min, max),
        Width = 66,
        BackColor = ThemePalette.BgInput,
        ForeColor = ThemePalette.TextPrimary,
        BorderStyle = BorderStyle.FixedSingle,
        Font = new Font("Segoe UI", 9f)
    };

    private static CheckBox CreateCheckBox(string text, bool isChecked) => new()
    {
        Text = text,
        Checked = isChecked,
        AutoSize = true,
        ForeColor = ThemePalette.TextPrimary,
        Font = new Font("Segoe UI", 9f),
        Cursor = Cursors.Hand
    };

    private static Label MakeInlineLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = ThemePalette.TextSecondary,
        Tag = "secondary",
        Font = new Font("Segoe UI", 9f),
        Padding = new Padding(0, 4, 4, 0)
    };
}
