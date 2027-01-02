using System.Drawing.Drawing2D;
using SysPulseMonitor.Models;
using SysPulseMonitor.Native;
using SysPulseMonitor.Services;

namespace SysPulseMonitor.UI;

internal sealed class MainForm : Form
{
    private const int HK_TOGGLE_FLOATING = 101;
    private const int HK_TOGGLE_CLICKTHROUGH = 102;
    private const int HK_TOGGLE_TASKBAR = 103;
    private const int HK_TOGGLE_JARVIS = 104;

    private readonly AppSettings _settings;
    private readonly HardwareMonitorService _monitor;
    private readonly HardwareBaselineMonitor? _baseline;
    private readonly ReminderService _reminders;
    private readonly CsvLoggerService _csvLogger;
    private readonly JarvisVoiceService _jarvisVoice;
    private readonly Action _onSettingsChanged;
    private readonly Action _onThemeChanged;
    private readonly Action<TriggeredReminder> _onTestToast;
    private readonly Action _onToggleJarvisHud;
    private readonly Action _onElevateAdmin;
    private readonly Action _onExitRequested;

    private HardwareSnapshot _lastSnapshot = new() { Timestamp = DateTime.MinValue };
    private int _activeTab;
    private int _shownTab = -1;
    private readonly HardwareSnapshot?[] _renderedSnapshots = new HardwareSnapshot?[10];
    private bool _allowClose;
    private bool _hotkeysRegistered;

    // Navigation & Header
    private readonly List<NavItemControl> _navItems = new();
    private Panel _sidebar = null!;
    private Panel _topHeader = null!;
    private FlowLayoutPanel _headerRightFlow = null!;
    private Panel _statusBar = null!;
    private Panel _contentHost = null!;
    private readonly Panel[] _pages = new Panel[10];
    private Label _lblHeaderTitle = null!;
    private Font[] _headerTitleFonts=Array.Empty<Font>();
    private readonly ToolTip _headerTip=new();
    private string _headerLunarFullText="",_headerLunarCompactText="";
    private bool _layingOutHeader,_fittingHeaderTitle;
    private Button _btnHeaderJarvis = null!;
    private Button _btnHeaderLunarPill = null!;
    private Button _btnThemeSwitch = null!;
    private Button _btnLangSwitch = null!;
    private Button _btnQuickFloating = null!;
    private Button _btnQuickTaskbar = null!;
    private Label _lblStatusAdmin = null!;
    private string _sensorAccessNotice = "";
    private Label _lblStatusInfo = null!;
    private Label _lblCsvStatus = null!;
    private Button _btnCpuDriver = null!;

    // Section headers (for dynamic VI/EN localization)
    private Label _secTopProcs = null!;
    private Label _secCpuSpec = null!;
    private Label _secCpuCores = null!;
    private Label _secBoard = null!;
    private Label _secRam = null!;
    private Label _secGpu = null!;
    private Label _secDrives = null!;
    private Label _secParts = null!;
    private Label _secBattery = null!;

    // Page 0: Overview
    private MetricCardControl _cardCpu = null!;
    private MetricCardControl _cardGpu = null!;
    private MetricCardControl _cardRam = null!;
    private MetricCardControl _cardDisk = null!;
    private MetricCardControl _cardBat = null!;
    private MetricCardControl _cardNet = null!;
    private SparklineChart _chartCpuTemp = null!;
    private SparklineChart _chartCpuLoad = null!;
    private SparklineChart _chartGpuTemp = null!;
    private SparklineChart _chartDiskTemp = null!;
    private DataGridView _dgvTopProcs = null!;

    // Page 1: CPU
    private DataGridView _dgvCpuSpecs = null!;
    private DataGridView _dgvCpuCores = null!;

    // Page 2: Mainboard & RAM (CPU-Z)
    private DataGridView _dgvBoardSpecs = null!;
    private DataGridView _dgvRamModules = null!;

    // Page 3: GPU & Storage
    private DataGridView _dgvGpus = null!;
    private DataGridView _dgvDrives = null!;
    private DataGridView _dgvPartitions = null!;

    // Page 4: Battery & Wear Level
    private BatteryGaugeControl _batteryGauge = null!;
    private DataGridView _dgvBatteryDetails = null!;
    private Button _btnBatteryCare = null!;

    // Page 5: All Sensors (HWMonitor)
    private TextBox _txtSensorFilter = null!;
    private Button _btnResetMinMax = null!;
    private DataGridView _dgvSensors = null!;

    // Page 6: PC & Laptop Diagnostics
    private DiagnosticsPanel _diagnosticsPanel = null!;

    // Page 7: Quick Software Installer (winget App Manager)
    private SoftwareInstallerPanel _softwarePanel = null!;

    // Page 8: Lunar Calendar & Reminders
    private LunarReminderPanel _lunarPanel = null!;

    // Page 9: Settings
    private SettingsPanel _settingsPanel = null!;

    public MainForm(
        AppSettings settings,
        HardwareMonitorService monitor,
        ReminderService reminders,
        CsvLoggerService csvLogger,
        JarvisVoiceService jarvisVoice,
        Action onSettingsChanged,
        Action onThemeChanged,
        Action<TriggeredReminder> onTestToast,
        Action onToggleJarvisHud,
        Action onElevateAdmin,
        Action onExitRequested, HardwareBaselineMonitor? baseline=null)
    {
        _settings = settings;
        _monitor = monitor;
        _baseline = baseline;
        _reminders = reminders;
        _csvLogger = csvLogger;
        _jarvisVoice = jarvisVoice;
        _onSettingsChanged = onSettingsChanged;
        _onThemeChanged = onThemeChanged;
        _onTestToast = onTestToast;
        _onToggleJarvisHud = onToggleJarvisHud;
        _onElevateAdmin = onElevateAdmin;
        _onExitRequested = onExitRequested;

        Text = BuildWindowTitle(_settings.IsVietnamese);
        Icon = ThemePalette.LoadAppIcon();
        BackColor = ThemePalette.BgWindow;
        ForeColor = ThemePalette.TextPrimary;
        Tag = "window";
        Font = new Font("Segoe UI", 9.5f);
        MinimumSize = new Size(1000, 660);
        Size = new Size(1200, 750);
        StartPosition = FormStartPosition.CenterScreen;
        DoubleBuffered = true;

        BuildLayout();
        Disposed+=(_,_)=>{_headerTip.Dispose();foreach(var font in _headerTitleFonts)font.Dispose();};
        RoundedChrome.AttachTree(this);
        ApplyLocalizedText();
        SwitchTab(0);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        LayoutHeaderActions();
        Win32Api.ApplyWindowBackdrop(Handle, dark: !ThemePalette.IsLightMode, liquidGlass: ThemePalette.IsLiquidGlass, transientOverlay: false);
        SyncGlobalHotkeys();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        LayoutHeaderActions();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        UnregisterGlobalHotkeys();
        base.OnHandleDestroyed(e);
    }

    public void SyncGlobalHotkeys()
    {
        if (_settings == null || !IsHandleCreated || !OperatingSystem.IsWindows()) return;
        UnregisterGlobalHotkeys();
        if (!_settings.EnableGlobalHotkeys) return;

        uint mods = Win32Api.MOD_CONTROL | Win32Api.MOD_ALT | Win32Api.MOD_NOREPEAT;
        Win32Api.RegisterHotKey(Handle, HK_TOGGLE_FLOATING, mods, (uint)Keys.F);
        Win32Api.RegisterHotKey(Handle, HK_TOGGLE_CLICKTHROUGH, mods, (uint)Keys.X);
        Win32Api.RegisterHotKey(Handle, HK_TOGGLE_TASKBAR, mods, (uint)Keys.T);
        Win32Api.RegisterHotKey(Handle, HK_TOGGLE_JARVIS, mods, (uint)Keys.J);
        _hotkeysRegistered = true;
    }

    private void UnregisterGlobalHotkeys()
    {
        if (!_hotkeysRegistered || !IsHandleCreated || !OperatingSystem.IsWindows()) return;
        Win32Api.UnregisterHotKey(Handle, HK_TOGGLE_FLOATING);
        Win32Api.UnregisterHotKey(Handle, HK_TOGGLE_CLICKTHROUGH);
        Win32Api.UnregisterHotKey(Handle, HK_TOGGLE_TASKBAR);
        Win32Api.UnregisterHotKey(Handle, HK_TOGGLE_JARVIS);
        _hotkeysRegistered = false;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Win32Api.WM_HOTKEY && _settings != null)
        {
            int id = m.WParam.ToInt32();
            bool vi = _settings.IsVietnamese;
            if (id == HK_TOGGLE_FLOATING)
            {
                _settings.ShowFloatingOverlay = !_settings.ShowFloatingOverlay;
                SettingsService.Save(_settings);
                UpdateQuickToggleButtons();
                _onSettingsChanged();
            }
            else if (id == HK_TOGGLE_CLICKTHROUGH)
            {
                _settings.FloatingClickThrough = !_settings.FloatingClickThrough;
                SettingsService.Save(_settings);
                _onSettingsChanged();
                _onTestToast(new TriggeredReminder(
                    "hk-clickthrough",
                    vi ? "Chế độ Xuyên chuột (Click-through)" : "Floating Click-Through Mode",
                    _settings.FloatingClickThrough
                        ? (vi ? "Đã BẬT xuyên chuột cho Cửa sổ nổi. Nhấn Ctrl+Alt+X để tắt." : "Click-through ENABLED. Press Ctrl+Alt+X to disable.")
                        : (vi ? "Đã TẮT xuyên chuột — có thể kéo thả lại Cửa sổ nổi." : "Click-through DISABLED — floating bar is interactive again.")));
            }
            else if (id == HK_TOGGLE_TASKBAR)
            {
                _settings.ShowTaskbarOverlay = !_settings.ShowTaskbarOverlay;
                SettingsService.Save(_settings);
                UpdateQuickToggleButtons();
                _onSettingsChanged();
            }
            else if (id == HK_TOGGLE_JARVIS)
            {
                _onToggleJarvisHud();
            }
        }
        base.WndProc(ref m);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_allowClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            if (_settings?.MinimizeToTrayOnClose == true)
                Hide();
            else
                _onExitRequested();
            return;
        }
        base.OnFormClosing(e);
    }

    public void ForceClose()
    {
        _allowClose = true;
        UnregisterGlobalHotkeys();
        Close();
    }

    public void RestoreAndFocus()
    {
        Show();
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;
        UpdateSnapshot(_monitor.LatestSnapshot);
        BringToFront();
        Activate();
    }

    public void OpenCalendarTab() => OpenTab(8);

    public void OpenTab(int index)
    {
        if (index < 0 || index >= _pages.Length) return;
        // Do not redraw the old page before navigating from Pulse/tray.
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        _lastSnapshot = _monitor.LatestSnapshot;
        if (_shownTab == index) UpdateSnapshot(_lastSnapshot);
        else SwitchTab(index);
        BringToFront();
        Activate();
    }

    public Action? SystemToolsRequested { get; set; }
    internal bool PerformanceTestRunning=>_diagnosticsPanel?.PerformanceTestRunning==true;
    public void TriggerToggleCsv() => ToggleCsvLogging();
    public void TriggerExportTxt() { RestoreAndFocus(); ExportReport(asJson: false); }

    public void TriggerToggleTheme()
    {
        _settings.ThemeMode = _settings.ThemeMode switch
        {
            AppThemeMode.Dark => AppThemeMode.Light,
            AppThemeMode.Light => AppThemeMode.LiquidGlass,
            AppThemeMode.LiquidGlass => AppThemeMode.LiquidGlassDark,
            AppThemeMode.LiquidGlassDark => AppThemeMode.Dark,
            _ => AppThemeMode.LiquidGlass
        };
        SettingsService.SaveAsync(_settings);
        _onThemeChanged();
    }

    public void SetThemeMode(AppThemeMode mode)
    {
        _settings.ThemeMode = mode;
        SettingsService.SaveAsync(_settings);
        _onThemeChanged();
    }

    public void TriggerToggleLanguage()
    {
        _settings.Language = _settings.IsVietnamese ? "en" : "vi";
        SettingsService.Save(_settings);
        RefreshLanguage();
    }

    public void TriggerHardwareTester(JarvisActionType action)
    {
        bool vi = _settings.IsVietnamese;
        Form? tester = action switch
        {
            JarvisActionType.RunDeadPixelTest => new DeadPixelTestForm(vi),
            JarvisActionType.RunKeyboardTest => new KeyboardTestForm(vi),
            JarvisActionType.RunMouseTest => new MouseTestForm(vi),
            _ => null
        };
        if (tester == null) return;
        using (tester)
        {
            if (Visible) tester.ShowDialog(this);
            else tester.ShowDialog();
        }
    }

    public void ApplyCurrentTheme()
    {
        bool froze = IsHandleCreated;
        if (froze) Win32Api.BeginRedrawFreeze(Handle);
        try
        {
            BackColor = ThemePalette.BgWindow;
            ForeColor = ThemePalette.TextPrimary;
            if (IsHandleCreated)
                Win32Api.ApplyWindowBackdrop(Handle, dark: !ThemePalette.IsLightMode, liquidGlass: ThemePalette.IsLiquidGlass, transientOverlay: false);

            Array.Clear(_renderedSnapshots);
            ThemePalette.RefreshControlTree(this, invalidate: false);

            ThemePalette.StyleNeutralButton(_btnLangSwitch, accentText: true);
            ThemePalette.StyleNeutralButton(_btnHeaderLunarPill, accentText: false);
            ThemePalette.StylePrimaryButton(_btnHeaderJarvis);
        VectorIcons.Set(_btnHeaderJarvis,"pulse",18);
            ThemePalette.StyleNeutralButton(_btnResetMinMax);

            _btnThemeSwitch.BackColor = ThemePalette.IsLiquidGlass
                ? (ThemePalette.IsLiquidGlassLight ? Color.FromArgb(218, 239, 255) : Color.FromArgb(24, 52, 92))
                : ThemePalette.BgButton;
            _btnThemeSwitch.ForeColor = ThemePalette.IsLiquidGlass ? ThemePalette.AccentCyan : ThemePalette.TextPrimary;
            _btnThemeSwitch.FlatAppearance.BorderColor = ThemePalette.IsLiquidGlass ? ThemePalette.AccentCyan : ThemePalette.BorderSubtle;
            _btnThemeSwitch.FlatAppearance.MouseOverBackColor = ThemePalette.BgButtonHover;

            UpdateThemeButtonText();
            UpdateHeaderLunarPill();
            UpdateQuickToggleButtons();
            UpdateCsvButtonState();
            _settingsPanel.ApplyThemeInPlace();
            _diagnosticsPanel.ApplyThemeInPlace();
            _softwarePanel.ApplyThemeInPlace();
            _lunarPanel.ApplyThemeInPlace();
            UpdateSnapshot(_lastSnapshot);
        }
        finally
        {
            if (froze) Win32Api.EndRedrawFreeze(Handle);
            else Invalidate(true);
        }
    }

    public void RefreshLanguage()
    {
        Array.Clear(_renderedSnapshots);
        ApplyLocalizedText();
        _diagnosticsPanel.RebuildUi();
        _softwarePanel.RebuildUi();
        _lunarPanel.RefreshLanguage();
        _settingsPanel.RebuildUi();
        ActionRowLayout.RefreshTree(this);
        UpdateSnapshot(_lastSnapshot);
        _onSettingsChanged();
    }

    private string[] GetTabTitles(bool vi) => vi
        ? new[] { "Tổng quan", "CPU", "Bo mạch & RAM", "GPU & ổ cứng", "Pin & độ chai", "Tất cả cảm biến", "Kiểm tra máy", "Cài phần mềm", "Âm lịch & nhắc nhở", "Tùy chọn hiển thị" }
        : new[] { "Overview", "CPU", "Board & RAM", "GPU & Storage", "Battery & Wear", "All Sensors", "PC Diagnostics", "App Manager", "Lunar & Reminders", "Settings" };

    private static string BuildWindowTitle(bool vi) => $"SysPulse Monitor {typeof(MainForm).Assembly.GetName().Version?.ToString(3) ?? "TEST"} TEST" +
        (BundledVietnameseVoice.IsCompactUpdate ? (vi ? " · Bản cập nhật gọn" : " · Compact Update") : "");

    private void ApplyLocalizedText()
    {
        bool vi = _settings.IsVietnamese;
        Text = BuildWindowTitle(vi);
        _sidebar?.Invalidate(true);
        var titles = GetTabTitles(vi);
        for (int i = 0; i < _navItems.Count && i < titles.Length; i++)
        {
            _navItems[i].Text = titles[i];
            _navItems[i].Invalidate();
        }

        _lblHeaderTitle.Text = titles[_activeTab];
        _btnLangSwitch.Text = vi ? "VI  |  EN" : "EN  |  VI";
        UpdateThemeButtonText();
        UpdateHeaderLunarPill();

        _secTopProcs.Text = vi ? "5 tiến trình dùng CPU / RAM nhiều nhất" : "Top 5 Processes (CPU / RAM)";
        SetHeaders(_dgvTopProcs, vi ? new[] { "Ứng dụng", "CPU", "RAM" } : new[] { "Process", "CPU", "RAM" });

        _btnCpuDriver.Text = vi ? "Cài PawnIO ngoại tuyến" : "Install PawnIO driver offline";
        _secCpuSpec.Text = vi ? "Thông số CPU" : "CPU Specifications";
        _secCpuCores.Text = vi ? "Nhiệt độ, xung nhịp và tải từng nhân" : "Per-Core Live Telemetry";
        SetHeaders(_dgvCpuSpecs, vi ? new[] { "Thông số", "Giá trị" } : new[] { "Property", "Value" });
        SetHeaders(_dgvCpuCores, vi ? new[] { "Nhân CPU", "Nhiệt độ", "Xung nhịp", "Tải (%)" } : new[] { "Core", "Temperature", "Clock", "Load" });

        _secBoard.Text = vi ? "Bo mạch chủ, BIOS và hệ điều hành" : "Motherboard, BIOS & Operating System";
        _secRam.Text = vi ? "Chi tiết từng thanh RAM (DIMM)" : "Memory Modules (RAM DIMMs)";
        SetHeaders(_dgvBoardSpecs, vi ? new[] { "Thông số", "Giá trị" } : new[] { "Property", "Value" });
        SetHeaders(_dgvRamModules, vi ? new[] { "Khe cắm", "Hãng", "Loại RAM", "Dung lượng", "Tốc độ (MHz)", "Điện áp", "Mã linh kiện" }
                                      : new[] { "Slot", "Vendor", "Type", "Capacity", "Speed (MHz)", "Voltage", "Part Number" });

        _secGpu.Text = vi ? "Card đồ họa (GPU)" : "Graphics (GPU)";
        _secDrives.Text = vi ? "Ổ cứng: nhiệt độ và tình trạng (HDD / SSD / NVMe)" : "Storage Drives — HDD / SSD / NVMe Temperature & SMART";
        _secParts.Text = vi ? "Phân vùng ổ đĩa (C:, D:, ...)" : "Logical Partitions (C:, D:, ...)";
        SetHeaders(_dgvGpus, vi ? new[] { "GPU", "Nhiệt độ", "Tải GPU", "Xung nhịp", "VRAM", "Công suất / Quạt", "Trình điều khiển" }
                                : new[] { "GPU", "Temperature", "Load", "Clock", "VRAM", "Power / Fan", "Driver" });
        SetHeaders(_dgvDrives, vi ? new[] { "Ổ cứng", "Loại", "Dung lượng", "Nhiệt độ", "Sức khỏe SMART", "Đọc / Ghi", "Tình trạng" }
                                  : new[] { "Drive", "Type", "Capacity", "Temperature", "SMART Health", "Read / Write", "Status" });
        SetHeaders(_dgvPartitions, vi ? new[] { "Ổ đĩa", "Nhãn", "Định dạng", "Tổng", "Còn trống", "Đã dùng" }
                                      : new[] { "Drive", "Label", "FS", "Total", "Free", "Used" });

        _btnBatteryCare.Text = vi ? "Bảo vệ pin / Giới hạn sạc" : "Battery care / charge limit";
        _secBattery.Text = vi ? "Tình trạng pin và độ chai" : "Battery Health & Wear Diagnostics";
        SetHeaders(_dgvBatteryDetails, vi ? new[] { "Thông số pin", "Giá trị" } : new[] { "Battery Metric", "Value" });

        _txtSensorFilter.PlaceholderText = vi ? "Tìm cảm biến (CPU, nhiệt độ, quạt, pin…)" : "Filter sensors (CPU, temperature, fan, battery…)";
        _btnResetMinMax.Text = vi ? "Đặt lại cực trị" : "Reset Min/Max";
        _headerTip.SetToolTip(_btnResetMinMax,vi?"Đặt lại giá trị nhỏ nhất và lớn nhất của cảm biến":"Reset minimum and maximum sensor readings");
        SetHeaders(_dgvSensors, vi ? new[] { "Phần cứng", "Loại", "Cảm biến", "Hiện tại", "Nhỏ nhất", "Lớn nhất" }
                                   : new[] { "Hardware", "Type", "Sensor", "Current", "Min", "Max" });

        UpdateQuickToggleButtons();
        UpdateCsvButtonState();
    }

    private void UpdateThemeButtonText()
    {
        bool vi = _settings.IsVietnamese;
        var text = _settings.ThemeMode switch
        {
            AppThemeMode.LiquidGlass => vi ? "Kính sáng" : "Liquid Glass",
            AppThemeMode.LiquidGlassDark => vi ? "Kính tối" : "Glass Dark",
            AppThemeMode.Light => vi ? "Sáng" : "Light",
            AppThemeMode.SystemAuto => ThemePalette.IsLightMode ? "Auto" : "Auto",
            _ => vi ? "Tối" : "Dark"
        };
        if (_btnThemeSwitch.Text != text)
            _btnThemeSwitch.Text = text;
        VectorIcons.Set(_btnThemeSwitch,_settings.ThemeMode is AppThemeMode.LiquidGlass or AppThemeMode.LiquidGlassDark ? "glass" : ThemePalette.IsLightMode ? "sun" : "moon");
        LayoutHeaderActions();
    }

    private void UpdateHeaderLunarPill()
    {
        bool vi = _settings.IsVietnamese;
        var now = DateTime.Now;
        var lunar = VietnameseLunarCalendar.FromSolar(now);
        string leap = lunar.IsLeapMonth ? (vi ? "N" : "L") : "";
        string compact=vi ? $"{now:dd/MM/yyyy}  •  ÂL {lunar.Day}/{lunar.Month}{leap}"
            : $"{now:yyyy-MM-dd}  •  Lunar {lunar.Day}/{lunar.Month}{leap}";
        string text=$"{compact} ({lunar.YearCanChi})";
        if (_headerLunarFullText != text)
        {
            _headerLunarFullText=text;
            _headerLunarCompactText=compact;
            _btnHeaderLunarPill.AccessibleDescription=text;
            _headerTip.SetToolTip(_btnHeaderLunarPill,text);
            LayoutHeaderActions();
        }
        _btnHeaderLunarPill.ForeColor = lunar.IsMung1OrRam ? ThemePalette.AccentAmber : ThemePalette.TextPrimary;
    }

    private void LayoutHeaderActions()
    {
        if (_layingOutHeader || _headerRightFlow == null || _btnLangSwitch == null || _btnThemeSwitch == null ||
            _btnHeaderJarvis == null || _btnHeaderLunarPill == null) return;
        int Scale(int n) => (int)Math.Round(n * DeviceDpi / 96.0);
        var buttons = new[] { _btnLangSwitch, _btnThemeSwitch, _btnHeaderJarvis, _btnHeaderLunarPill };
        var minWidths = new[] { 78, 86, 104, 160 };
        int height = Math.Max(Scale(32), buttons.Max(b => b.Font.Height) + Scale(12));
        int headerHeight = Math.Max(Scale(52), height + Scale(16));
        _layingOutHeader=true;
        _headerRightFlow.SuspendLayout();
        try
        {
            if (_topHeader.Height != headerHeight) _topHeader.Height = headerHeight;
            // Keep the four right-hand actions on one row and reserve the title.
            // The full lunar date remains in the tooltip/accessibility description.
            if(!string.IsNullOrEmpty(_headerLunarFullText))
            {
                int Needed(Button b,string text,int min)=>Math.Max(Scale(min),
                    TextRenderer.MeasureText(text,b.Font,Size.Empty,TextFormatFlags.SingleLine).Width+b.Padding.Horizontal+Scale(26))+Scale(8);
                int full=Needed(_btnHeaderLunarPill,_headerLunarFullText,160);
                for(int i=0;i<3;i++)full+=Needed(buttons[i],buttons[i].Text,minWidths[i]);
                string chosen=_topHeader.ClientSize.Width-_topHeader.Padding.Horizontal-full<Scale(190)
                    ?_headerLunarCompactText:_headerLunarFullText;
                if(_btnHeaderLunarPill.Text!=chosen)_btnHeaderLunarPill.Text=chosen;
            }
            var flowPadding = new Padding(0, (headerHeight - height) / 2, 0, 0);
            if (_headerRightFlow.Padding != flowPadding) _headerRightFlow.Padding = flowPadding;
            for (int i = 0; i < buttons.Length; i++)
            {
                var button = buttons[i];
                int textWidth = TextRenderer.MeasureText(button.Text, button.Font, Size.Empty,
                    TextFormatFlags.SingleLine).Width;
                // WinForms button text has internal drawing margins in addition to
                // Padding. Reserve them explicitly so long lunar names never wrap.
                int width = Math.Max(Scale(minWidths[i]),textWidth + button.Padding.Horizontal + Math.Max(Scale(26),VectorIcons.ExtraWidth(button)+Scale(10)));
                button.AutoSize = false;
                button.AutoEllipsis = true;
                var margin = new Padding(Scale(8), 0, 0, 0);
                if (button.Margin != margin) button.Margin = margin;
                if (button.Size != new Size(width, height)) button.Size = new Size(width, height);
            }
        }
        finally { _headerRightFlow.ResumeLayout(true);_layingOutHeader=false; }
        FitHeaderTitle();
    }

    private void FitHeaderTitle()
    {
        if(_fittingHeaderTitle||_lblHeaderTitle==null||_headerTitleFonts.Length==0||_lblHeaderTitle.Width<=0)return;
        _fittingHeaderTitle=true;
        try
        {
            int width=Math.Max(1,_lblHeaderTitle.ClientSize.Width-_lblHeaderTitle.Padding.Horizontal);
            string full=GetTabTitles(_settings.IsVietnamese)[_activeTab];
            // Preserve the full navigation name; compact header labels are intentionally
            // shorter than tiny/unreadable fonts on unusually narrow screens.
            string shortTitle=(_settings.IsVietnamese
                ?new[]{"Tổng quan","CPU","Bo mạch & RAM","GPU / Ổ cứng","Pin","Cảm biến","Kiểm tra","Phần mềm","Âm lịch","Cài đặt"}
                :new[]{"Overview","CPU","Board & RAM","GPU / Disk","Battery","Sensors","Diagnostics","Apps","Calendar","Settings"})[_activeTab];
            Font? Fits(string text)=>_headerTitleFonts.FirstOrDefault(f=>TextRenderer.MeasureText(text,f,Size.Empty,
                TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix).Width<=width);
            var font=Fits(full);
            var shown=full;
            if(font is null){shown=shortTitle;font=Fits(shown)??_headerTitleFonts[^1];}
            if(_lblHeaderTitle.Text!=shown)_lblHeaderTitle.Text=shown;
            if(!ReferenceEquals(_lblHeaderTitle.Font,font))_lblHeaderTitle.Font=font;
            if(_lblHeaderTitle.AccessibleName!=full)
            {
                _lblHeaderTitle.AccessibleName=full;
                _headerTip.SetToolTip(_lblHeaderTitle,full);
            }
        }
        finally{_fittingHeaderTitle=false;}
    }

    internal void UpdateCsvButtonState()
    {
        bool vi = _settings.IsVietnamese;
        bool active = _csvLogger.IsLogging;
        _lblCsvStatus.Text = "● CSV";
        _lblCsvStatus.ForeColor = ThemePalette.AccentEmerald;
        _lblCsvStatus.AccessibleName = vi ? "Đang ghi CSV" : "Recording CSV";
        _headerTip.SetToolTip(_lblCsvStatus, vi ? "Đang ghi CSV · Mở nhật ký theo dõi" : "Recording CSV · Open monitoring log");
        _lblCsvStatus.Visible = active;
        _settingsPanel?.SyncLoggingState();
    }

    public void UpdateQuickToggleButtons()
    {
        bool vi = _settings.IsVietnamese;
        _btnQuickFloating.Text = (vi ? "Cửa sổ nổi: " : "Floating: ") + FormattingHelper.OnOff(_settings.ShowFloatingOverlay, vi);
        if (_settings.ShowFloatingOverlay)
        {
            ThemePalette.StylePrimaryButton(_btnQuickFloating);
        }
        else
        {
            ThemePalette.StyleNeutralButton(_btnQuickFloating);
            _btnQuickFloating.ForeColor = ThemePalette.TextSecondary;
        }

        _btnQuickTaskbar.Text = (vi ? "Thanh tác vụ: " : "Taskbar: ") + FormattingHelper.OnOff(_settings.ShowTaskbarOverlay, vi);
        if (_settings.ShowTaskbarOverlay)
        {
            _btnQuickTaskbar.Tag = null;
            _btnQuickTaskbar.BackColor = ThemePalette.AccentSuccessBg;
            _btnQuickTaskbar.ForeColor = Color.White;
            _btnQuickTaskbar.FlatAppearance.BorderSize = 0;
            _btnQuickTaskbar.FlatAppearance.MouseOverBackColor = ThemePalette.AccentEmerald;
        }
        else
        {
            ThemePalette.StyleNeutralButton(_btnQuickTaskbar);
            _btnQuickTaskbar.ForeColor = ThemePalette.TextSecondary;
        }
        _settingsPanel?.SyncJarvisLanguageSelector();
    }

    private void BuildLayout()
    {
        // Bottom Status Bar
        _statusBar = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 36,
            BackColor = ThemePalette.BgSidebar,
            Tag = "statusbar",
            Padding = new Padding(14, 0, 14, 0)
        };
        _statusBar.Paint += (_, e) =>
        {
            using var pen = new Pen(ThemePalette.BorderSubtle, 1f);
            e.Graphics.DrawLine(pen, 0, 0, _statusBar.Width, 0);
        };

        _lblStatusAdmin = new Label
        {
            AutoSize = true,
            Dock = DockStyle.Left,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            ForeColor = ThemePalette.AccentEmerald,
            Padding = new Padding(0, 9, 12, 0),
            Cursor = Cursors.Hand
        };
        _lblStatusAdmin.Click += (_, _) =>
        {
            if (!_lastSnapshot.SensorAccessElevated || _sensorAccessNotice is "cancelled" or "disconnected")
                _onElevateAdmin();
        };
        _lblStatusInfo = new Label
        {
            AutoSize = true,
            Dock = DockStyle.Left,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Segoe UI", 8.5f),
            ForeColor = ThemePalette.TextSecondary,
            Tag = "secondary",
            Padding = new Padding(8, 9, 0, 0)
        };

        _lblCsvStatus = new Label
        {
            Name = "CsvRecordingStatus",
            AutoSize = true,
            Dock = DockStyle.Right,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            Padding = new Padding(6, 9, 0, 0),
            ForeColor = ThemePalette.AccentEmerald,
            Cursor = Cursors.Hand,
            Visible = false
        };
        _lblCsvStatus.Click += (_, _) => { SwitchTab(9); _settingsPanel.OpenMonitoringLog(); };

        _statusBar.Controls.Add(_lblStatusInfo);
        _statusBar.Controls.Add(_lblStatusAdmin);
        _statusBar.Controls.Add(_lblCsvStatus);

        // Left Sidebar with Minimalist Logo Header
        _sidebar = new Panel
        {
            Dock = DockStyle.Left,
            Width = 220,
            BackColor = ThemePalette.BgSidebar,
            Tag = "sidebar",
            Padding = new Padding(12, 14, 12, 12)
        };
        _sidebar.Paint += (_, e) =>
        {
            using var pen = new Pen(ThemePalette.BorderSubtle, 1f);
            e.Graphics.DrawLine(pen, _sidebar.Width - 1, 0, _sidebar.Width - 1, _sidebar.Height);
        };

        var brandPanel = new Panel { Dock = DockStyle.Top, Height = 52, BackColor = Color.Transparent };
        brandPanel.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            var logo = ThemePalette.LoadLogoImage();
            if (logo != null)
                g.DrawImage(logo, 2, 4, 34, 34);

            using var f1 = new Font("Segoe UI", 12f, FontStyle.Bold);
            using var f2 = new Font("Segoe UI", 7.8f, FontStyle.Regular);
            using var b1 = new SolidBrush(ThemePalette.TextPrimary);
            using var b2 = new SolidBrush(ThemePalette.AccentCyan);
            g.DrawString("SysPulse", f1, b1, 44, 3);
            g.DrawString(_settings.IsVietnamese ? "Giám sát phần cứng" : "Hardware Monitor", f2, b2, 45, 25);
        };

        var navList = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(0, 10, 0, 0),
            BackColor = Color.Transparent
        };

        for (int i = 0; i < 10; i++)
        {
            int idx = i;
            var item = new NavItemControl { IconIndex = i, Width = 194, Height = 35 };
            item.Click += (_, _) => SwitchTab(idx);
            _navItems.Add(item);
            navList.Controls.Add(item);
        }

        navList.SizeChanged += (_, _) =>
        {
            int width = Math.Max(60, navList.ClientSize.Width - navList.Padding.Horizontal
                - SystemInformation.VerticalScrollBarWidth - 6);
            foreach (var item in _navItems) item.Width = width;
        };

        var quickBox = new Panel { Dock = DockStyle.Bottom, Height = 78, BackColor = Color.Transparent };
        _btnQuickFloating = new Button
        {
            Dock = DockStyle.Top,
            Height = 33,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 8.6f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        _btnQuickFloating.FlatAppearance.BorderColor = ThemePalette.BorderSubtle;
        _btnQuickFloating.Click += (_, _) =>
        {
            _settings.ShowFloatingOverlay = !_settings.ShowFloatingOverlay;
            SettingsService.Save(_settings);
            UpdateQuickToggleButtons();
            _onSettingsChanged();
        };

        var spacer = new Panel { Dock = DockStyle.Top, Height = 8 };

        _btnQuickTaskbar = new Button
        {
            Dock = DockStyle.Top,
            Height = 33,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 8.6f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        _btnQuickTaskbar.FlatAppearance.BorderColor = ThemePalette.BorderSubtle;
        _btnQuickTaskbar.Click += (_, _) =>
        {
            _settings.ShowTaskbarOverlay = !_settings.ShowTaskbarOverlay;
            SettingsService.Save(_settings);
            UpdateQuickToggleButtons();
            _onSettingsChanged();
        };

        quickBox.Controls.Add(_btnQuickTaskbar);
        quickBox.Controls.Add(spacer);
        quickBox.Controls.Add(_btnQuickFloating);

        _sidebar.Controls.Add(navList);
        _sidebar.Controls.Add(brandPanel);
        _sidebar.Controls.Add(quickBox);

        // Right Workspace: Top Header + Content Host
        var rightArea = new Panel { Dock = DockStyle.Fill, BackColor = ThemePalette.BgWindow, Tag = "window" };

        _topHeader = new Panel
        {
            Dock = DockStyle.Top,
            Height = 52,
            BackColor = ThemePalette.BgHeader,
            Tag = "header",
            Padding = new Padding(18, 0, 16, 0)
        };
        _topHeader.Paint += (_, e) =>
        {
            using var pen = new Pen(ThemePalette.BorderSubtle, 1f);
            e.Graphics.DrawLine(pen, 0, _topHeader.Height - 1, _topHeader.Width, _topHeader.Height - 1);
        };

        _headerTitleFonts=new[]{13f,12f,11f,10f}.Select(size=>new Font("Segoe UI",size,FontStyle.Bold)).ToArray();
        _lblHeaderTitle = new CenteredHeaderTitle
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = _headerTitleFonts[0],
            ForeColor = ThemePalette.TextPrimary,
            Tag = "primary",
            Padding = new Padding(0, 0, 8, 0)
        };

        _headerRightFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 10, 0, 0)
        };

        _btnLangSwitch = new Button
        {
            Text = "VI  |  EN",
            Width = 78,
            Height = 32,
            Font = new Font("Segoe UI", 8.4f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Margin = new Padding(8, 0, 0, 0)
        };
        ThemePalette.StyleNeutralButton(_btnLangSwitch, accentText: true);
        _btnLangSwitch.Click += (_, _) =>
        {
            _settings.Language = _settings.IsVietnamese ? "en" : "vi";
            SettingsService.Save(_settings);
            RefreshLanguage();
        };

        _btnThemeSwitch = new Button
        {
            Text = "Tối",
            AutoSize = false,
            Width = 86,
            Height = 32,
            Font = new Font("Segoe UI", 8.4f, FontStyle.Bold),
            Padding = new Padding(8, 0, 8, 0),
            Cursor = Cursors.Hand,
            Margin = new Padding(8, 0, 0, 0)
        };
        ThemePalette.StyleNeutralButton(_btnThemeSwitch);
        VectorIcons.Set(_btnThemeSwitch,"moon");
        _btnThemeSwitch.Click += (_, _) => TriggerToggleTheme();

        _btnHeaderLunarPill = new Button
        {
            AutoSize = false,
            Width = 160,
            Height = 32,
            Margin = new Padding(8, 0, 0, 0),
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            Padding = new Padding(10, 0, 10, 0),
            Cursor = Cursors.Hand
        };
        ThemePalette.StyleNeutralButton(_btnHeaderLunarPill);
        _btnHeaderLunarPill.Click += (_, _) => SwitchTab(8);

        _btnHeaderJarvis = new Button
        {
            Text = "Pulse",
            Width = 104,
            Height = 32,
            Font = new Font("Segoe UI", 8.4f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Margin = new Padding(8, 0, 0, 0)
        };
        ThemePalette.StylePrimaryButton(_btnHeaderJarvis);
        VectorIcons.Set(_btnHeaderJarvis,"pulse",18);
        _btnHeaderJarvis.Click += (_, _) => _onToggleJarvisHud();

        _headerRightFlow.Controls.Add(_btnLangSwitch);
        _headerRightFlow.Controls.Add(_btnThemeSwitch);
        _headerRightFlow.Controls.Add(_btnHeaderJarvis);
        _headerRightFlow.Controls.Add(_btnHeaderLunarPill);

        _topHeader.Controls.Add(_lblHeaderTitle);
        _topHeader.Controls.Add(_headerRightFlow);
        _topHeader.SizeChanged+=(_,_)=>LayoutHeaderActions();
        _lblHeaderTitle.SizeChanged+=(_,_)=>FitHeaderTitle();
        _lblHeaderTitle.TextChanged+=(_,_)=>FitHeaderTitle();

        _contentHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = ThemePalette.BgWindow,
            Tag = "window"
        };
        ThemePalette.EnableDoubleBuffering(_contentHost);

        _pages[0] = BuildOverviewPage();
        _pages[1] = BuildCpuPage();
        _pages[2] = BuildBoardRamPage();
        _pages[3] = BuildGpuStoragePage();
        _pages[4] = BuildBatteryPage();
        _pages[5] = BuildSensorsPage();
        // Paint the visible page once instead of stacking host and page backdrops.
        for (int i = 0; i < 6; i++)
            ThemePalette.ApplyBackdropPaint(_pages[i]);
        _diagnosticsPanel = new DiagnosticsPanel(_settings, () => _lastSnapshot,_baseline);
        _pages[6] = _diagnosticsPanel;
        _softwarePanel = new SoftwareInstallerPanel(_settings);
        _pages[7] = _softwarePanel;
        _lunarPanel = new LunarReminderPanel(_settings, _reminders, _onTestToast);
        _pages[8] = _lunarPanel;
        _settingsPanel = new SettingsPanel(
            _settings,
            _reminders,
            _jarvisVoice,
            onChanged: () =>
            {
                UpdateQuickToggleButtons();
                SyncGlobalHotkeys();
                _onSettingsChanged();
            },
            onLanguageChanged: RefreshLanguage,
            onThemeChanged: _onThemeChanged,
            onBackupRestored: () =>
            {
                _onThemeChanged();
                RefreshLanguage();
                SyncGlobalHotkeys();
                _lunarPanel.RefreshCalendarAndList();
            });
        _settingsPanel.SystemToolsRequested = ()=>SystemToolsRequested?.Invoke();
        _settingsPanel.IsLogging = () => _csvLogger.IsLogging;
        _settingsPanel.ToggleLoggingRequested = ToggleCsvLogging;
        _settingsPanel.ExportReportRequested = ExportReport;
        _pages[9] = _settingsPanel;

        foreach (var p in _pages)
        {
            p.Visible = false;
            _contentHost.Controls.Add(p);
        }

        rightArea.Controls.Add(_contentHost);
        rightArea.Controls.Add(_topHeader);

        Controls.Add(rightArea);
        Controls.Add(_sidebar);
        Controls.Add(_statusBar);
    }

    private void SwitchTab(int index)
    {
        if ((uint)index >= (uint)_pages.Length || _shownTab == index) return;
        int previous = _shownTab;
        _activeTab = _shownTab = index;
        _lblHeaderTitle.Text = GetTabTitles(_settings.IsVietnamese)[index];

        _contentHost.SuspendLayout();
        try
        {
            if (previous >= 0)
            {
                _pages[previous].Visible = false;
                _navItems[previous].IsActive = false;
                _navItems[previous].Invalidate();
            }
            _pages[index].Visible = true;
            _pages[index].BringToFront();
            _navItems[index].IsActive = true;
            _navItems[index].Invalidate();
        }
        finally { _contentHost.ResumeLayout(true); }

        void RefreshSelected()
        {
            if (IsDisposed || _shownTab != index) return;
            if (index == 8)
                _lunarPanel.RefreshOnTabActivated();
            else if (index == 7)
                _ = _softwarePanel.EnsureWingetStatusAsync();
            else if (index < 6 && !ReferenceEquals(_renderedSnapshots[index], _lastSnapshot))
                UpdateSnapshot(_lastSnapshot);
        }

        // Show the selected page before populating tables; rapid clicks discard
        // obsolete deferred refreshes. A warm page with the same sample is reused.
        if (IsHandleCreated) BeginInvoke((Action)RefreshSelected);
        else RefreshSelected();
    }

    private Panel BuildOverviewPage()
    {
        var page = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16), BackColor = ThemePalette.BgWindow, Tag = "window" };

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.Transparent
        };
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 46f));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 54f));

        var cardsGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 2,
            BackColor = ThemePalette.BgWindow,
            Tag = "window",
            Margin = new Padding(0, 0, 0, 10)
        };
        for (int c = 0; c < 3; c++) cardsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        for (int r = 0; r < 2; r++) cardsGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

        _cardCpu = new MetricCardControl { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 10, 10) };
        _cardGpu = new MetricCardControl { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 10, 10) };
        _cardRam = new MetricCardControl { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 10) };
        _cardDisk = new MetricCardControl { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 10, 0) };
        _cardBat = new MetricCardControl { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 10, 0) };
        _cardNet = new MetricCardControl { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 0) };

        cardsGrid.Controls.Add(_cardCpu, 0, 0);
        cardsGrid.Controls.Add(_cardGpu, 1, 0);
        cardsGrid.Controls.Add(_cardRam, 2, 0);
        cardsGrid.Controls.Add(_cardDisk, 0, 1);
        cardsGrid.Controls.Add(_cardBat, 1, 1);
        cardsGrid.Controls.Add(_cardNet, 2, 1);

        // Bottom row: Left 68% = 2x2 real-time charts, Right 32% = Top 5 Processes
        var bottomSplit = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent
        };
        bottomSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 67f));
        bottomSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33f));

        var chartsGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            BackColor = ThemePalette.BgWindow,
            Tag = "window",
            Margin = new Padding(0, 0, 10, 0)
        };
        chartsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        chartsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        chartsGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
        chartsGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

        _chartCpuTemp = new SparklineChart { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 10, 10), LineColor = ThemePalette.AccentCyan, MaxScale = 105f };
        _chartCpuLoad = new SparklineChart { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 10), LineColor = ThemePalette.AccentPurple, MaxScale = 100f };
        _chartGpuTemp = new SparklineChart { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 10, 0), LineColor = ThemePalette.AccentEmerald, MaxScale = 105f };
        _chartDiskTemp = new SparklineChart { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 0), LineColor = ThemePalette.AccentAmber, MaxScale = 85f };

        chartsGrid.Controls.Add(_chartCpuTemp, 0, 0);
        chartsGrid.Controls.Add(_chartCpuLoad, 1, 0);
        chartsGrid.Controls.Add(_chartGpuTemp, 0, 1);
        chartsGrid.Controls.Add(_chartDiskTemp, 1, 1);

        _dgvTopProcs = CreateGrid("Process", "CPU", "RAM");
        _dgvTopProcs.Columns[0].FillWeight = 50;
        _dgvTopProcs.Columns[1].FillWeight = 23;
        _dgvTopProcs.Columns[1].MinimumWidth = 64;
        _dgvTopProcs.Columns[1].SortMode = DataGridViewColumnSortMode.NotSortable;
        _dgvTopProcs.Columns[2].FillWeight = 27;
        _dgvTopProcs.Columns[2].MinimumWidth = 64;
        _dgvTopProcs.ColumnHeadersDefaultCellStyle.Padding = new Padding(4,0,4,0);
        _dgvTopProcs.Columns[2].SortMode = DataGridViewColumnSortMode.NotSortable;
        var topProcBox = WrapSection("Top 5 Processes", _dgvTopProcs, out _secTopProcs);
        topProcBox.Margin = Padding.Empty;

        bottomSplit.Controls.Add(chartsGrid, 0, 0);
        bottomSplit.Controls.Add(topProcBox, 1, 0);

        root.Controls.Add(cardsGrid, 0, 0);
        root.Controls.Add(bottomSplit, 0, 1);
        page.Controls.Add(root);
        return page;
    }

    private Panel BuildCpuPage()
    {
        var page = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16), BackColor = ThemePalette.BgWindow, Tag = "window" };
        var split = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = ThemePalette.BgWindow, Tag = "window", RowCount = 2, ColumnCount = 1 };
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 46f));
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 54f));

        _dgvCpuSpecs = CreateGrid("Property", "Value");
        _dgvCpuSpecs.Columns[0].FillWeight = 35;
        _dgvCpuSpecs.Columns[1].FillWeight = 65;

        _dgvCpuCores = CreateGrid("Core", "Temp", "Clock", "Load");

        split.Controls.Add(WrapSection("", _dgvCpuSpecs, out _secCpuSpec), 0, 0);
        split.Controls.Add(WrapSection("", _dgvCpuCores, out _secCpuCores), 0, 1);
        _btnCpuDriver = CreateMiniButton("Cài trình điều khiển PawnIO ngoại tuyến");
        _btnCpuDriver.Dock = DockStyle.Top;
        _btnCpuDriver.Height = 30;
        _btnCpuDriver.Click += async (_, _) => await OfferPawnIoInstallAsync();
        page.Controls.Add(split);
        page.Controls.Add(_btnCpuDriver);
        return page;
    }

    private async Task OfferPawnIoInstallAsync()
    {
        bool vi = _settings.IsVietnamese;
        const string title = "PawnIO " + PawnIoInstallPolicy.Version;
        var presence = PawnIoInstaller.DetectPresence();
        if (presence != PawnIoPresence.Missing)
        {
            MessageBox.Show(this, PawnIoResultMessage(
                new PawnIoInstallResult(PawnIoInstallPolicy.BeforeLaunch(true, presence)), vi),
                title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (MessageBox.Show(this, vi
                ? "SysPulse đã tích hợp bộ cài chính thức PawnIO 2.2.0 có chữ ký. Cài trình điều khiển dùng chung để đọc cảm biến CPU/quạt? Không cần Internet. Windows sẽ hỏi quyền quản trị. Tùy phần cứng, một số cảm biến vẫn có thể không đọc được."
                : "SysPulse includes the official signed PawnIO 2.2.0 installer. Install the shared sensor driver for CPU/fan readings? No Internet required. Windows will request Administrator permission. Some hardware may still not expose sensors.",
            title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;

        _btnCpuDriver.Enabled = false;
        try
        {
            var result = await PawnIoInstaller.InstallAsync(consent: true);
            if (IsDisposed || Disposing) return;
            MessageBox.Show(this, PawnIoResultMessage(result, _settings.IsVietnamese),
                title, MessageBoxButtons.OK,
                result.Status is PawnIoInstallStatus.InvalidPackage or PawnIoInstallStatus.Failed or PawnIoInstallStatus.Unverified
                    ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }
        finally
        {
            if (!IsDisposed && !Disposing) _btnCpuDriver.Enabled = true;
        }
    }

    private static string PawnIoResultMessage(PawnIoInstallResult result, bool vi) => result.Status switch
    {
        PawnIoInstallStatus.Existing => vi
            ? "Đã có PawnIO dùng chung trên máy; SysPulse không cài đè. Bật quyền cảm biến ở thanh trạng thái. Nếu vẫn thiếu số liệu, hãy mở lại ứng dụng; phần cứng có thể không hỗ trợ."
            : "A shared PawnIO installation exists; SysPulse will not replace it. Enable sensor access in the status bar. Restart the app if readings remain unavailable; hardware support may vary.",
        PawnIoInstallStatus.UnknownPresence => vi
            ? "Không xác minh được trạng thái trình điều khiển. Đã bỏ qua cài đặt để không ảnh hưởng trình điều khiển hiện có."
            : "Unable to verify existing driver state. Installation was skipped to protect any existing driver.",
        PawnIoInstallStatus.Installed => vi
            ? "Bộ cài trả thành công và đã phát hiện PawnIO. Bật quyền cảm biến ở thanh trạng thái, hoặc mở lại SysPulse để kiểm tra CPU/quạt. Không đảm bảo mọi cảm biến đều có dữ liệu."
            : "The installer returned success and PawnIO was detected. Enable sensor access in the status bar or reopen SysPulse to check CPU/fan readings. Not all sensors are guaranteed.",
        PawnIoInstallStatus.RestartRequired => vi
            ? "Bộ cài yêu cầu khởi động lại Windows. Lưu công việc và tự khởi động lại khi thuận tiện; SysPulse không tự khởi động lại máy."
            : "The installer requires a Windows restart. Save your work and restart when convenient; SysPulse will not restart the computer.",
        PawnIoInstallStatus.InvalidPackage => vi
            ? "Bộ cài tích hợp không khớp mã kiểm tra. Đã chặn chạy. Hãy dùng bản SysPulse chính thức mới."
            : "The embedded installer failed its integrity check. Nothing was launched. Use a verified SysPulse release.",
        PawnIoInstallStatus.Cancelled or PawnIoInstallStatus.Declined => vi
            ? "Đã hủy, không cài trình điều khiển." : "Cancelled; no driver installation was requested.",
        PawnIoInstallStatus.Busy => vi
            ? "Đang có yêu cầu cài PawnIO." : "A PawnIO installation request is already running.",
        PawnIoInstallStatus.Unverified => vi
            ? "Bộ cài báo thành công nhưng chưa xác minh được PawnIO. Kiểm tra lại sau khi mở lại ứng dụng."
            : "The installer reported success but PawnIO could not be verified. Recheck after reopening the app.",
        _ => vi
            ? $"Không cài được PawnIO (mã: {result.ExitCode?.ToString() ?? "--"}). Không thay đổi cài đặt bảo mật Windows."
            : $"PawnIO installation did not complete (code: {result.ExitCode?.ToString() ?? "--"}). Do not disable Windows security."
    };

    private Panel BuildBoardRamPage()
    {
        var page = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16), BackColor = ThemePalette.BgWindow, Tag = "window" };
        var split = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = ThemePalette.BgWindow, Tag = "window", RowCount = 2, ColumnCount = 1 };
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 52f));
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 48f));

        _dgvBoardSpecs = CreateGrid("Property", "Value");
        _dgvBoardSpecs.Columns[0].FillWeight = 32;
        _dgvBoardSpecs.Columns[1].FillWeight = 68;

        _dgvRamModules = CreateGrid("Slot", "Vendor", "Type", "Capacity", "Speed", "Voltage", "Part Number");

        split.Controls.Add(WrapSection("", _dgvBoardSpecs, out _secBoard), 0, 0);
        split.Controls.Add(WrapSection("", _dgvRamModules, out _secRam), 0, 1);
        page.Controls.Add(split);
        return page;
    }

    private Panel BuildGpuStoragePage()
    {
        var page = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16), BackColor = ThemePalette.BgWindow, Tag = "window" };
        var split = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = ThemePalette.BgWindow, Tag = "window", RowCount = 3, ColumnCount = 1 };
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 30f));
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 40f));
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 30f));

        _dgvGpus = CreateGrid("GPU", "Temp", "Load", "Clock", "VRAM", "Power / Fan", "Driver");
        _dgvGpus.ColumnHeadersDefaultCellStyle.WrapMode=DataGridViewTriState.True;
        _dgvGpus.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        _dgvDrives = CreateGrid("Drive", "Type", "Size", "Temp", "SMART", "R/W", "Status");
        _dgvPartitions = CreateGrid("Drive", "Label", "FS", "Total", "Free", "Used");

        split.Controls.Add(WrapSection("", _dgvGpus, out _secGpu), 0, 0);
        split.Controls.Add(WrapSection("", _dgvDrives, out _secDrives), 0, 1);
        split.Controls.Add(WrapSection("", _dgvPartitions, out _secParts), 0, 2);
        page.Controls.Add(split);
        return page;
    }

    private Panel BuildBatteryPage()
    {
        var page = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16), BackColor = ThemePalette.BgWindow, Tag = "window" };
        var split = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = ThemePalette.BgWindow, Tag = "window", ColumnCount = 2, RowCount = 1 };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 290));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        _batteryGauge = new BatteryGaugeControl { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 14, 0) };
        _dgvBatteryDetails = CreateGrid("Metric", "Value");
        _dgvBatteryDetails.Columns[0].FillWeight = 42;
        _dgvBatteryDetails.Columns[1].FillWeight = 58;

        split.Controls.Add(_batteryGauge, 0, 0);
        split.Controls.Add(WrapSection("", _dgvBatteryDetails, out _secBattery), 1, 0);
        var careRow=new FlowLayoutPanel { Dock=DockStyle.Top, Height=37, BackColor=Color.Transparent };
        _btnBatteryCare=CreateMiniButton("Bảo vệ pin / Giới hạn sạc");
        _btnBatteryCare.Width=240;
        _btnBatteryCare.Click += (_,_) =>
        {
            bool vi=_settings.IsVietnamese;
            var msg=vi ? "Nếu dùng máy tính xách tay cắm điện thường xuyên, hãy tìm chế độ sạc thông minh hoặc giới hạn sạc trong ứng dụng/BIOS chính thức của hãng. SysPulse chỉ đọc trạng thái nguồn, không điều khiển mạch sạc. Khi pin không sạc, không thể kết luận giới hạn BIOS đã bật.\n\nMở hướng dẫn chính thức của Microsoft?"
                : "If often plugged in, look for Smart Charging or charge limits in the manufacturer's official app/BIOS. SysPulse only reads power status; not charging does not confirm a hardware limit.\n\nOpen Microsoft's official help?";
            if (MessageBox.Show(this,msg,"SysPulse",MessageBoxButtons.YesNo,MessageBoxIcon.Information,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://support.microsoft.com/en-au/windows/experience/power-battery/use-smart-charging-in-windows"){UseShellExecute=true}); }
                catch(Exception ex) { MessageBox.Show(this,FormattingHelper.OperationErrorLabel(ex,_settings.IsVietnamese),"SysPulse"); }
        };
        careRow.Controls.Add(_btnBatteryCare);
        page.Controls.Add(split);
        page.Controls.Add(careRow);
        return page;
    }

    private Panel BuildSensorsPage()
    {
        var page = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16), BackColor = ThemePalette.BgWindow, Tag = "window" };

        var toolbar = new Panel { Dock = DockStyle.Top, Height = 38, BackColor = Color.Transparent };
        _txtSensorFilter = new TextBox
        {
            Width = 300,
            Location = new Point(0, 5),
            BackColor = ThemePalette.BgInput,
            ForeColor = ThemePalette.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle
        };
        _txtSensorFilter.TextChanged += (_, _) => PopulateSensorsGrid(_lastSnapshot);

        _btnResetMinMax = CreateMiniButton("Reset Min/Max");
        _btnResetMinMax.Width = 148;
        _btnResetMinMax.Location = new Point(312, 4);
        _btnResetMinMax.Height = 26;
        _btnResetMinMax.Click += (_, _) =>
        {
            _monitor.ResetMinMax();
            foreach (var s in _lastSnapshot.AllSensors)
            {
                s.Min = s.Value;
                s.Max = s.Value;
            }
            PopulateSensorsGrid(_lastSnapshot);
        };

        toolbar.Controls.Add(_txtSensorFilter);
        toolbar.Controls.Add(_btnResetMinMax);

        _dgvSensors = CreateGrid("Hardware", "Type", "Sensor", "Current", "Min", "Max");
        _dgvSensors.Columns[0].FillWeight = 24;
        _dgvSensors.Columns[1].FillWeight = 13;
        _dgvSensors.Columns[2].FillWeight = 27;
        _dgvSensors.Columns[3].FillWeight = 12;
        _dgvSensors.Columns[4].FillWeight = 12;
        _dgvSensors.Columns[5].FillWeight = 12;

        page.Controls.Add(_dgvSensors);
        page.Controls.Add(toolbar);
        return page;
    }

    public void UpdateSnapshot(HardwareSnapshot snap)
    {
        _lastSnapshot = snap;
        if (_activeTab >= 0 && _activeTab < 6) _renderedSnapshots[_activeTab] = snap;
        bool vi = _settings.IsVietnamese;
        bool f = _settings.UseFahrenheit;

        UpdateHeaderLunarPill();

        if (snap.SensorWorkerActive || snap.IsAdministrator) _sensorAccessNotice="";
        _lblStatusAdmin.Text = snap.SensorWorkerActive
            ? (vi ? "● Cảm biến quản trị · Ứng dụng thường" : "● Elevated sensors · Standard UI")
            : snap.IsAdministrator
                ? (vi ? "● Ứng dụng: quyền quản trị" : "● Elevated UI")
                : _sensorAccessNotice switch
                {
                    "cancelled" => vi ? "▲ Đã hủy · Mở quyền" : "▲ Cancelled · Retry",
                    "disconnected" => vi ? "▲ Mất kết nối · Mở quyền" : "▲ Disconnected · Retry",
                    "pending" => vi ? "● Đang xin quyền cảm biến…" : "● Requesting sensor access…",
                    _ => vi ? "▲ Bấm để mở quyền cảm biến" : "▲ Click for sensor access"
                };
        _lblStatusAdmin.AccessibleDescription = _sensorAccessNotice=="cancelled" ? (vi ? "Đã hủy UAC; không tự xin lại trong phiên này." : "UAC cancelled; no automatic retry this session.")
            : _sensorAccessNotice=="disconnected" ? (vi ? "Tiến trình cảm biến đã ngắt; bấm để mở lại thủ công." : "Sensor worker disconnected; click to retry manually.") : "";
        _lblStatusAdmin.ForeColor = snap.SensorAccessElevated ? ThemePalette.AccentEmerald : ThemePalette.AccentAmber;
        _lblStatusAdmin.Cursor = snap.SensorAccessElevated ? Cursors.Default : Cursors.Hand;
        RefreshTelemetryAge();

        if (_activeTab == 0)
        {
            bool light = ThemePalette.IsLightMode;
            var gpu = snap.PrimaryGpu;
            _cardCpu.SetData(
                "CPU",
                FormattingHelper.FormatTemp(snap.Cpu.PackageTempC, f),
                $"{(vi ? "Tải" : "Load")}: {FormattingHelper.FormatPercent(snap.Cpu.TotalLoadPercent)} • {FormattingHelper.FormatClock(snap.Cpu.CurrentClockMhz)}",
                snap.Cpu.PackageTempC.HasValue ? snap.Cpu.Name : CpuTemperatureHelp(snap, vi),
                snap.Cpu.TotalLoadPercent,
                ThemePalette.AccentCyan,
                FormattingHelper.GetTemperatureColor(snap.Cpu.PackageTempC, _settings, ThemePalette.TextPrimary, light));

            _cardGpu.SetData(
                "GPU",
                FormattingHelper.FormatTemp(gpu?.CoreTempC, f),
                gpu != null
                    ? $"{(vi ? "Tải" : "Load")}: {FormattingHelper.FormatPercent(gpu.CoreLoadPercent)} • {FormattingHelper.FormatClock(gpu.CoreClockMhz)}"
                    : (vi ? "Không phát hiện GPU" : "No GPU"),
                gpu?.Name ?? "--",
                gpu?.CoreLoadPercent,
                ThemePalette.AccentEmerald,
                FormattingHelper.GetTemperatureColor(gpu?.CoreTempC, _settings, ThemePalette.TextPrimary, light));

            _cardRam.SetData(
                "RAM",
                snap.Memory.TotalGb>0?$"{snap.Memory.LoadPercent:0.#}%":"--",
                snap.Memory.TotalGb>0 ? $"{snap.Memory.UsedGb:0.00} / {snap.Memory.TotalGb:0.00} GB" : (vi?"Chưa đọc được RAM":"RAM data unavailable"),
                snap.Memory.Modules.Count > 0
                    ? $"{snap.Memory.Modules.Count}× {FormattingHelper.HardwareTypeLabel(snap.Memory.Modules[0].MemoryType,vi)}"+(snap.Memory.Modules[0].SpeedMhz>0?$" @ {snap.Memory.Modules[0].SpeedMhz} MHz":"")
                    : (snap.Memory.TotalGb>0 ? (vi ? $"Khả dụng: {snap.Memory.AvailableGb:0.00} GB" : $"Free: {snap.Memory.AvailableGb:0.00} GB") : "--"),
                snap.Memory.TotalGb>0?snap.Memory.LoadPercent:null,
                ThemePalette.AccentPurple);

            var hottestDrive = snap.Drives.OrderByDescending(d => d.TempC ?? -999).FirstOrDefault();
            _cardDisk.SetData(
                vi ? "Ổ CỨNG (HDD/SSD)" : "STORAGE (HDD/SSD)",
                FormattingHelper.FormatTemp(snap.HottestDriveTempC, f),
                hottestDrive != null
                    ? $"{FormattingHelper.HardwareTypeLabel(hottestDrive.MediaType,vi)} • {(vi ? "Sức khỏe" : "Life")}: {FormattingHelper.FormatPercent(hottestDrive.RemainingLifePercent)}"
                    : (vi ? "Không có dữ liệu SMART" : "No SMART data"),
                hottestDrive?.Name ?? (vi ? "Chưa phát hiện ổ đĩa" : "No drives detected"),
                hottestDrive?.UsedSpacePercent,
                ThemePalette.AccentAmber,
                FormattingHelper.GetDiskTemperatureColor(snap.HottestDriveTempC, _settings, ThemePalette.TextPrimary, light));

            if (snap.Battery.Present)
            {
                _cardBat.SetData(
                    vi ? "PIN & ĐỘ CHAI PIN" : "BATTERY & WEAR",
                    $"{FormattingHelper.FormatPercent(snap.Battery.ChargePercent)}",
                    (vi ? "Độ chai pin: " : "Wear Level: ") + FormattingHelper.FormatPercent(snap.Battery.WearLevelPercent) +
                    (snap.Battery.CycleCount.HasValue ? $" • {snap.Battery.CycleCount} {(vi ? "chu kỳ" : "cycles")}" : ""),
                    FormattingHelper.GetWearAssessment(snap.Battery.WearLevelPercent, vi),
                    snap.Battery.ChargePercent,
                    FormattingHelper.GetWearLevelColor(snap.Battery.WearLevelPercent, light),
                    ThemePalette.TextPrimary);
            }
            else
            {
                _cardBat.SetData(
                    vi ? "PIN & ĐỘ CHAI PIN" : "BATTERY & WEAR",
                    "AC / PC",
                    vi ? "Chưa phát hiện pin" : "Battery not detected",
                    "",
                    null,
                    ThemePalette.TextMuted);
            }

            _cardNet.SetData(
                vi ? "MẠNG & QUẠT" : "NETWORK & FANS",
                $"↓ {FormattingHelper.FormatNetSpeed(snap.Network.DownloadBytesPerSec)}",
                $"↑ {FormattingHelper.FormatNetSpeed(snap.Network.UploadBytesPerSec)}" +
                (snap.PrimaryFanRpm.HasValue ? $"  •  {(snap.PrimarySystemFanRpm.HasValue?(vi?"Quạt hệ thống":"System fan"):(vi?"Quạt GPU":"GPU fan"))} {snap.PrimaryFanRpm:0} RPM" : (vi ? "  •  Quạt: chưa đọc được" : "  •  Fan: unavailable")),
                string.IsNullOrWhiteSpace(snap.Network.ActiveAdapter) ? "--" : snap.Network.ActiveAdapter,
                null,
                ThemePalette.AccentCyan);

            _chartCpuTemp.Title = vi ? "Nhiệt độ CPU" : "CPU Temperature";
            _chartCpuTemp.LineColor = ThemePalette.AccentCyan;
            _chartCpuTemp.MaxScale = f ? 220f : 105f;
            _chartCpuTemp.UpdateData(snap.CpuTempHistory.Select(v => FormattingHelper.ToDisplayTemp(v, f)), FormattingHelper.FormatTemp(snap.Cpu.PackageTempC, f));

            _chartCpuLoad.Title = vi ? "Mức tải CPU (%)" : "CPU Load (%)";
            _chartCpuLoad.LineColor = ThemePalette.AccentPurple;
            _chartCpuLoad.UpdateData(snap.CpuLoadHistory, FormattingHelper.FormatPercent(snap.Cpu.TotalLoadPercent));

            _chartGpuTemp.Title = vi ? "Nhiệt độ GPU" : "GPU Temperature";
            _chartGpuTemp.LineColor = ThemePalette.AccentEmerald;
            _chartGpuTemp.MaxScale = f ? 220f : 105f;
            _chartGpuTemp.UpdateData(snap.GpuTempHistory.Select(v => FormattingHelper.ToDisplayTemp(v, f)), FormattingHelper.FormatTemp(gpu?.CoreTempC, f));

            _chartDiskTemp.Title = vi ? "Nhiệt độ Ổ cứng (HDD/SSD)" : "Storage Temperature";
            _chartDiskTemp.LineColor = ThemePalette.AccentAmber;
            _chartDiskTemp.MaxScale = f ? 185f : 85f;
            _chartDiskTemp.UpdateData(snap.DiskTempHistory.Select(v => FormattingHelper.ToDisplayTemp(v, f)), FormattingHelper.FormatTemp(snap.HottestDriveTempC, f));

            ReplaceRows(_dgvTopProcs, snap.TopProcesses.Select(p => new object[]
            {
                p.Name,
                p.CpuSampleKnown ? $"{p.CpuPercent:0.0}%" : "--",
                p.MemoryMb >= 1024 ? $"{p.MemoryMb / 1024.0:0.00} GB" : $"{p.MemoryMb:0} MB"
            }));
        }
        else if (_activeTab == 1)
        {
            PopulateKeyValueGrid(_dgvCpuSpecs, new (string, string)[]
            {
                (vi ? "Tên bộ xử lý" : "Processor Name", snap.Cpu.Name),
                (vi ? "Hãng sản xuất" : "Manufacturer", snap.Cpu.Manufacturer),
                (vi ? "Kiến trúc / đế cắm" : "Architecture / Socket", $"{snap.Cpu.Architecture}  |  {snap.Cpu.Socket}"),
                (vi ? "Số nhân / Số luồng" : "Cores / Threads", snap.Cpu.PhysicalCores > 0 && snap.Cpu.LogicalProcessors > 0 ? $"{snap.Cpu.PhysicalCores} / {snap.Cpu.LogicalProcessors}" : "--"),
                (vi ? "Bộ nhớ đệm L2 / L3" : "Cache L2 / L3", $"L2: {snap.Cpu.L2Cache}  |  L3: {snap.Cpu.L3Cache}"),
                (vi ? "Ảo hóa (VT-x / AMD-V)" : "Virtualization", snap.Cpu.VirtualizationEnabled ? (vi ? "Đã bật" : "Enabled") : (vi ? "Tắt / Không rõ" : "Disabled / Unknown")),
                (vi ? "Nhiệt độ CPU" : "CPU Temperature", FormattingHelper.FormatTemp(snap.Cpu.PackageTempC, f)),
                (vi ? "Nguồn và trạng thái cảm biến" : "Sensor source / status", CpuTemperatureHelp(snap, vi)),
                (vi ? "Tốc độ quạt (RPM)" : "Fan / RPM", snap.DescribeFanTelemetry(vi)),
                (vi ? "Vùng nhiệt ACPI (không phải CPU)" : "ACPI zone (not CPU)", FormattingHelper.FormatTemp(snap.Cpu.AcpiThermalZoneTempC, f)),
                (vi ? "Xung nhịp / cơ sở" : "Current Clock / Bus", $"{FormattingHelper.FormatClock(snap.Cpu.CurrentClockMhz)}  ({(vi?"Cơ sở":"Bus")}: {(snap.Cpu.BusClockMhz.HasValue ? $"{snap.Cpu.BusClockMhz:0.#} MHz" : "--")})"),
                (vi ? "Công suất toàn CPU" : "Package Power", snap.Cpu.PackagePowerW.HasValue ? $"{snap.Cpu.PackagePowerW:0.0} W" : "--"),
                (vi ? "Điện áp lõi (Vcore)" : "Core Voltage", snap.Cpu.CoreVoltageV.HasValue ? $"{snap.Cpu.CoreVoltageV:0.000} V" : "--"),
                (vi ? "Tổng tải CPU" : "Total CPU Load", FormattingHelper.FormatPercent(snap.Cpu.TotalLoadPercent))
            });

            ReplaceRows(_dgvCpuCores, snap.Cpu.Cores.Select(c => new object[]
            {
                FormattingHelper.SensorNameLabel(c.Label,vi),
                FormattingHelper.FormatTemp(c.TempC, f),
                FormattingHelper.FormatClock(c.ClockMhz),
                FormattingHelper.FormatPercent(c.LoadPercent)
            }));
        }
        else if (_activeTab == 2)
        {
            PopulateKeyValueGrid(_dgvBoardSpecs, new (string, string)[]
            {
                (vi ? "Hãng bo mạch chủ" : "Motherboard Vendor", snap.Motherboard.Manufacturer),
                (vi ? "Mẫu máy" : "PC model", $"{snap.Motherboard.SystemManufacturer} {snap.Motherboard.SystemModel}".Trim()),
                (vi ? "Mẫu bo mạch chủ" : "Motherboard Model", $"{snap.Motherboard.Product} {snap.Motherboard.Version}".Trim()),
                ("BIOS", $"{snap.Motherboard.BiosVendor} {snap.Motherboard.BiosVersion} ({snap.Motherboard.BiosDate})"),
                (vi ? "Hệ điều hành" : "Operating System", snap.Motherboard.OsName),
                (vi ? "Phiên bản hệ điều hành" : "OS Version", snap.Motherboard.OsVersion),
                (vi ? "Tên máy tính" : "Computer Name", snap.Motherboard.ComputerName),
                (vi ? "Thời gian hoạt động" : "System Uptime", $"{snap.Motherboard.Uptime:d\\d\\ hh\\h\\ mm\\m\\ ss\\s}"),
                (vi ? "RAM đã dùng / tổng" : "Used / total RAM", snap.Memory.TotalGb>0?$"{snap.Memory.UsedGb:0.00} / {snap.Memory.TotalGb:0.00} GB ({snap.Memory.LoadPercent:0.#}%)":"--")
            });

            ReplaceRows(_dgvRamModules, snap.Memory.Modules.Select(m => new object[]
            {
                m.Slot,
                m.Manufacturer,
                $"{FormattingHelper.HardwareTypeLabel(m.MemoryType,vi)} ({FormattingHelper.HardwareTypeLabel(m.FormFactor,vi)})",
                $"{m.CapacityGb:0.#} GB",
                m.SpeedMhz > 0 ? $"{m.SpeedMhz} MHz" : "--",
                m.Voltage,
                m.PartNumber
            }));
        }
        else if (_activeTab == 3)
        {
            ReplaceRows(_dgvGpus, snap.Gpus.Select(g => new object[]
            {
                g.Name,
                FormattingHelper.FormatTemp(g.CoreTempC, f) + (g.HotSpotTempC.HasValue ? $" (HS {FormattingHelper.FormatTempShort(g.HotSpotTempC, f)})" : ""),
                FormattingHelper.FormatPercent(g.CoreLoadPercent),
                FormattingHelper.FormatClock(g.CoreClockMhz),
                g.VramTotalMb.HasValue ? $"{(g.VramUsedMb ?? 0) / 1024f:0.0} / {g.VramTotalMb / 1024f:0.#} GB" : "--",
                $"{(g.PowerW.HasValue ? $"{g.PowerW:0.#}W" : "--")} / {(g.FanRpm.HasValue ? $"{g.FanRpm:0} RPM" : "--")}",
                g.DriverVersion
            }));

            ReplaceRows(_dgvDrives, snap.Drives.Select(d => new object[]
            {
                d.Name,
                string.IsNullOrWhiteSpace(d.InterfaceType) ? FormattingHelper.HardwareTypeLabel(d.MediaType,vi) : $"{FormattingHelper.HardwareTypeLabel(d.MediaType,vi)} ({FormattingHelper.HardwareTypeLabel(d.InterfaceType,vi)})",
                d.SizeGb > 0 ? $"{d.SizeGb:0.#} GB" : "--",
                FormattingHelper.FormatTemp(d.TempC, f),
                FormattingHelper.FormatPercent(d.RemainingLifePercent) + (d.DataWrittenGb.HasValue ? $" ({d.DataWrittenGb / 1024f:0.0} TBW)" : ""),
                $"{(d.ReadRateMbPerSec.HasValue ? $"R {d.ReadRateMbPerSec:0.0}" : "--")} / {(d.WriteRateMbPerSec.HasValue ? $"W {d.WriteRateMbPerSec:0.0} MB/s" : "--")}",
                FormattingHelper.DriveHealthLabel(d.HealthStatus, vi)
            }));

            ReplaceRows(_dgvPartitions, snap.Partitions.Select(p => new object[]
            {
                p.DriveLetter,
                p.Label,
                p.FileSystem,
                $"{p.TotalGb:0.0} GB",
                $"{p.FreeGb:0.0} GB",
                $"{p.UsedPercent:0.#}%"
            }));
        }
        else if (_activeTab == 4)
        {
            var b = snap.Battery;
            _batteryGauge.UpdateBattery(b.Present, b.WearLevelPercent, b.HealthPercent, vi);

            if (b.Present)
            {
                string rateText = b.ChargeDischargeRateW.HasValue
                    ? ($"{b.ChargeDischargeRateW.Value:+0.00;-0.00;0.00} W")
                    : "--";
                string remTime = b.EstimatedRemaining.HasValue && b.EstimatedRemaining.Value.TotalMinutes > 0
                    ? (vi ? $"{(int)b.EstimatedRemaining.Value.TotalHours} giờ {b.EstimatedRemaining.Value.Minutes} phút" : $"{(int)b.EstimatedRemaining.Value.TotalHours}h {b.EstimatedRemaining.Value.Minutes}m")
                    : "--";

                string batStatus = b.DescribePowerState(vi);

                PopulateKeyValueGrid(_dgvBatteryDetails, new (string, string)[]
                {
                    (vi ? "Tên và hãng pin" : "Battery Name / Vendor", $"{b.Manufacturer} {b.Name}".Trim() is { Length: > 0 } nm ? nm : (vi ? "Pin hệ thống" : "System battery")),
                    (vi ? "Công nghệ pin" : "Chemistry", string.IsNullOrWhiteSpace(b.Chemistry) ? "--" : b.Chemistry),
                    (vi ? "Trạng thái hiện tại" : "Current Status", $"{batStatus} ({FormattingHelper.FormatPercent(b.ChargePercent)})"),
                    (vi ? "Độ chai pin" : "Battery Wear Level", FormattingHelper.FormatPercent(b.WearLevelPercent)),
                    (vi ? "Sức khỏe pin" : "Battery Health", FormattingHelper.FormatPercent(b.HealthPercent)),
                    (vi ? "Đánh giá tình trạng" : "Health Assessment", FormattingHelper.GetWearAssessment(b.WearLevelPercent, vi)),
                    (vi ? "Ngưỡng nhắc khi sạc" : "Charging advisory threshold", _settings.EnableBatteryChargeLimitAlert ? $"{_settings.BatteryChargeLimitPercent}% ({(vi ? "Bật" : "On")})" : (vi ? "Tắt" : "Off")),
                    (vi ? "Giới hạn sạc phần cứng" : "Hardware charge limit", vi ? "Chưa xác minh" : "Not verified"),
                    (vi ? "Dung lượng thiết kế" : "Design Capacity", b.DesignCapacityMwh.HasValue ? $"{b.DesignCapacityMwh:N0} mWh" : "--"),
                    (vi ? "Dung lượng sạc đầy thực tế" : "Full Charge Capacity", b.FullChargeCapacityMwh.HasValue ? $"{b.FullChargeCapacityMwh:N0} mWh" : "--"),
                    (vi ? "Dung lượng hiện còn" : "Remaining Capacity", b.RemainingCapacityMwh.HasValue ? $"{b.RemainingCapacityMwh:N0} mWh" : "--"),
                    (vi ? "Số chu kỳ sạc" : "Cycle Count", b.CycleCount.HasValue ? b.CycleCount.Value.ToString() : "--"),
                    (vi ? "Điện áp pin" : "Battery Voltage", b.VoltageV.HasValue ? $"{b.VoltageV:0.00} V" : "--"),
                    (vi ? "Công suất sạc / xả" : "Charge / Discharge Rate", rateText),
                    (vi ? "Thời gian ước tính" : "Estimated Runtime", remTime)
                });
            }
            else
            {
                PopulateKeyValueGrid(_dgvBatteryDetails, new (string, string)[]
                {
                    (vi ? "Trạng thái" : "Status", vi ? "Không phát hiện pin" : "No battery detected")
                });
            }
        }
        else if (_activeTab == 5)
        {
            PopulateSensorsGrid(snap);
        }
    }

    internal void RefreshTelemetryAge()
    {
        if (_lblStatusInfo is null || !Visible || WindowState == FormWindowState.Minimized) return;
        var snap = _lastSnapshot;
        bool vi = _settings.IsVietnamese;
        bool stale = !SensorBridgeProtocol.IsFreshSample(snap.Timestamp, DateTime.UtcNow);
        string status = snap.Timestamp == DateTime.MinValue
            ? (vi ? "Đang chờ dữ liệu cảm biến…" : "Waiting for sensor data…")
            : stale
            ? (vi ? $"Dữ liệu cũ · {snap.Timestamp:HH:mm:ss}" : $"Stale data · {snap.Timestamp:HH:mm:ss}")
            : (vi ? $"Cảm biến: {snap.AllSensors.Count}  |  Cập nhật: {snap.Timestamp:HH:mm:ss}  |  Hoạt động: {snap.Motherboard.Uptime:d\\.hh\\:mm\\:ss}"
                  : $"Sensors: {snap.AllSensors.Count}  |  Updated: {snap.Timestamp:HH:mm:ss}  |  Uptime: {snap.Motherboard.Uptime:d\\.hh\\:mm\\:ss}");
        if (_lblStatusInfo.Text != status) _lblStatusInfo.Text = status;
        if (_activeTab==6) _diagnosticsPanel?.UpdateThermalHistory(snap);
    }

    internal void ShowSensorBridgePending()
    {
        _sensorAccessNotice = "pending";
        _lblStatusAdmin.Text = _settings.IsVietnamese ? "● Đang xin quyền cảm biến…" : "● Requesting sensor access…";
    }

    internal void ShowSensorBridgeFinished(string reason)
    {
        _sensorAccessNotice=reason=="cancelled" ? "cancelled" : "disconnected";
        bool vi=_settings.IsVietnamese;
        _lblStatusAdmin.Text=reason=="cancelled" ? (vi ? "▲ Đã hủy · Mở quyền" : "▲ Cancelled · Retry")
            : (vi ? "▲ Mất kết nối · Mở quyền" : "▲ Disconnected · Retry");
        _lblStatusAdmin.ForeColor=ThemePalette.AccentAmber;
        _lblStatusAdmin.Cursor=Cursors.Hand;
    }

    private static string CpuTemperatureHelp(HardwareSnapshot snap, bool vi)
    {
        if (snap.Cpu.PackageTempC.HasValue)
            return string.IsNullOrWhiteSpace(snap.Cpu.TemperatureSource) ? (vi ? "Cảm biến CPU" : "CPU sensor") : FormattingHelper.SensorNameLabel(snap.Cpu.TemperatureSource,vi);
        if (snap.Cpu.PawnIoInstalled == false)
            return vi ? "Chưa thấy PawnIO; vào CPU để cài" : "PawnIO not detected; install from CPU tab";
        if (!snap.SensorAccessElevated)
            return vi ? "Chưa đọc được; bấm mở quyền cảm biến" : "Unavailable; enable sensor access";
        return vi ? "Cảm biến CPU chưa trả dữ liệu" : "CPU sensor has no reading";
    }

    private void ToggleCsvLogging()
    {
        bool vi = _settings.IsVietnamese;
        if (_csvLogger.IsLogging)
        {
            string? path = _csvLogger.CurrentFilePath;
            _csvLogger.Stop();
            UpdateCsvButtonState();
            if (!string.IsNullOrEmpty(path))
            {
                _onTestToast(new TriggeredReminder(
                    "csv-stop",
                    vi ? "Đã dừng ghi nhật ký CSV" : "CSV Telemetry Logging Stopped",
                    vi ? $"Đã lưu tệp tại: {path}" : $"Saved to: {path}"));
            }
        }
        else
        {
            try
            {
                string path = _csvLogger.Start();
                UpdateCsvButtonState();
                _onTestToast(new TriggeredReminder(
                    "csv-start",
                    vi ? "Đang ghi nhật ký cảm biến (CSV)" : "CSV Telemetry Logging Started",
                    vi ? $"Ghi liên tục vào: {path}" : $"Recording to: {path}"));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this,
                    vi ? $"Không thể tạo tệp CSV. Kiểm tra quyền ghi vào thư mục Tài liệu:\n{FormattingHelper.OperationErrorLabel(ex,true)}" : $"Could not start CSV logging:\n{FormattingHelper.OperationErrorLabel(ex,false)}",
                    "SysPulse Monitor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    private void PopulateSensorsGrid(HardwareSnapshot snap)
    {
        string filter = (_txtSensorFilter.Text ?? "").Trim();
        bool f = _settings.UseFahrenheit;
        bool vi = _settings.IsVietnamese;

        var rows = snap.AllSensors
            .Where(s => string.IsNullOrEmpty(filter) ||
                        s.HardwareName.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                        s.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                        s.SensorType.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                        FormattingHelper.SensorTypeLabel(s.SensorType, vi).Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                        FormattingHelper.SensorNameLabel(s.Name,vi).Contains(filter,StringComparison.OrdinalIgnoreCase))
            .Select(s =>
            {
                string FormatSensorVal(float? v)
                {
                    if (!TelemetryValues.Finite(v).HasValue) return "--";
                    if (s.Unit == "°C") return FormattingHelper.FormatTemp(v, f);
                    if (s.Unit == "B/s") return FormattingHelper.FormatNetSpeed(v.Value);
                    return $"{v.Value:0.##} {s.Unit}".Trim();
                }
                return new object[]
                {
                    s.HardwareName,
                    FormattingHelper.SensorTypeLabel(s.SensorType, vi),
                    FormattingHelper.SensorNameLabel(s.Name,vi),
                    FormatSensorVal(s.Value),
                    FormatSensorVal(s.Min),
                    FormatSensorVal(s.Max)
                };
            });

        ReplaceRows(_dgvSensors, rows);
    }

    private void ExportReport(bool asJson)
    {
        using var sfd = new SaveFileDialog
        {
            Title = _settings.IsVietnamese ? "Xuất báo cáo phần cứng" : "Export Hardware Report",
            Filter = asJson ? (_settings.IsVietnamese ? "Báo cáo JSON (*.json)|*.json" : "JSON report (*.json)|*.json") : (_settings.IsVietnamese ? "Báo cáo TXT (*.txt)|*.txt" : "Text report (*.txt)|*.txt"),
            FileName = $"SysPulse-Report-{DateTime.Now:yyyyMMdd-HHmmss}.{(asJson ? "json" : "txt")}"
        };
        if (sfd.ShowDialog(this) == DialogResult.OK)
        {
            try
            {
                // Capture one most recent sample after the save dialog, not the old hidden-window snapshot.
                var sample = _monitor.LatestSnapshot;
                if (sample.Timestamp == DateTime.MinValue)
                {
                    MessageBox.Show(this, _settings.IsVietnamese ? "Chưa có dữ liệu cảm biến để xuất báo cáo." : "No sensor sample is available for export.",
                        "SysPulse Monitor", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                if (!SensorBridgeProtocol.IsFreshSample(sample.Timestamp, DateTime.UtcNow) &&
                    MessageBox.Show(this, _settings.IsVietnamese ? "Dữ liệu cảm biến đã cũ. Xuất báo cáo từ lần đọc gần nhất?" : "Sensor data is stale. Export the last available sample?",
                        "SysPulse Monitor", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                string content = asJson
                    ? _monitor.GenerateJsonReport(sample)
                    : _monitor.GenerateTextReport(sample, _settings);
                File.WriteAllText(sfd.FileName, content);
                MessageBox.Show(this,
                    _settings.IsVietnamese ? $"Đã lưu báo cáo tại:\n{sfd.FileName}" : $"Report saved to:\n{sfd.FileName}",
                    "SysPulse Monitor", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, FormattingHelper.OperationErrorLabel(ex,_settings.IsVietnamese), _settings.IsVietnamese ? "Lỗi xuất báo cáo" : "Report export error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    private static void SetHeaders(DataGridView dgv, string[] headers)
    {
        for (int i = 0; i < headers.Length && i < dgv.Columns.Count; i++)
            dgv.Columns[i].HeaderText = headers[i];
    }

    private static DataGridView CreateGrid(params string[] headers)
    {
        var dgv = new DataGridView { Dock = DockStyle.Fill };
        ThemePalette.StyleDataGridView(dgv);
        foreach (string h in headers)
            dgv.Columns.Add(h, h);
        return dgv;
    }

    private static Panel WrapSection(string title, Control child, out Label headerLabel)
    {
        var box = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = ThemePalette.BgCard,
            Tag = "card",
            Padding = new Padding(12, 10, 12, 10),
            Margin = new Padding(0, 0, 0, 10)
        };
        ThemePalette.ApplyCardSurfacePaint(box, 14);
        headerLabel = new Label
        {
            Text = title,
            Dock = DockStyle.Top,
            Height = 26,
            Font = new Font("Segoe UI", 9.6f, FontStyle.Bold),
            ForeColor = ThemePalette.AccentCyan,
            BackColor = Color.Transparent,
            Tag = "accent"
        };
        box.Controls.Add(child);
        box.Controls.Add(headerLabel);
        return box;
    }

    private static void PopulateKeyValueGrid(DataGridView dgv, IEnumerable<(string Key, string Value)> rows) =>
        ReplaceRows(dgv, rows.Select(r => new object[] { r.Key, r.Value }));

    private static void ReplaceRows(DataGridView dgv, IEnumerable<object[]> rows)
    {
        var list = rows.ToList();
        int firstDisplay = dgv.FirstDisplayedScrollingRowIndex;
        int selectedIdx = dgv.SelectedRows.Count > 0 ? dgv.SelectedRows[0].Index : -1;

        dgv.SuspendLayout();
        if (dgv.Rows.Count == list.Count)
        {
            for (int i = 0; i < list.Count; i++)
            {
                var row = dgv.Rows[i];
                for (int c = 0; c < list[i].Length && c < row.Cells.Count; c++)
                {
                    if (!Equals(row.Cells[c].Value, list[i][c]))
                        row.Cells[c].Value = list[i][c];
                }
            }
        }
        else
        {
            dgv.Rows.Clear();
            if (list.Count > 0)
            {
                var newRows = list.Select(values =>
                {
                    var row = new DataGridViewRow();
                    row.CreateCells(dgv, values);
                    return row;
                }).ToArray();
                dgv.Rows.AddRange(newRows);
            }
            if (selectedIdx >= 0 && selectedIdx < dgv.Rows.Count)
                dgv.Rows[selectedIdx].Selected = true;
            if (firstDisplay >= 0 && firstDisplay < dgv.Rows.Count)
            {
                try { dgv.FirstDisplayedScrollingRowIndex = firstDisplay; } catch { }
            }
        }
        dgv.ResumeLayout();
    }

    private static Button CreateMiniButton(string text)
    {
        var btn = new Button
        {
            Text = text,
            Width = 96,
            Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
            Margin = new Padding(6, 4, 0, 4),
            Cursor = Cursors.Hand
        };
        ThemePalette.StyleNeutralButton(btn);
        return btn;
    }
}

internal sealed class CenteredHeaderTitle : Label
{
    protected override void OnPaint(PaintEventArgs e)
    {
        var bounds=Rectangle.FromLTRB(ClientRectangle.Left+Padding.Left,ClientRectangle.Top+Padding.Top,
            ClientRectangle.Right-Padding.Right,ClientRectangle.Bottom-Padding.Bottom);
        if(bounds.Width<=0||bounds.Height<=0)return;
        TextRenderer.DrawText(e.Graphics,Text,Font,bounds,ForeColor,
            TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.Left|TextFormatFlags.EndEllipsis);
    }
}
