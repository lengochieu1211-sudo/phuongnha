using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using SysPulseMonitor.Models;
using SysPulseMonitor.Native;
using SysPulseMonitor.Services;

namespace SysPulseMonitor.UI;

/// <summary>
/// Holographic Iron Man Pulse Interactive Console (pure native WinForms + GDI+, ZERO WebView).
/// Supports text & voice commands, live telemetry strip, animated voice waveform,
/// proactive Sentinel warning cards, and 1-click guided actions.
/// </summary>
internal sealed class JarvisHudForm : Form
{
    private const int MaxMessages = 30;

    private readonly AppSettings _settings;
    private readonly JarvisAssistantService _brain;
    private readonly JarvisVoiceService _voice;
    private readonly Func<HardwareSnapshot> _getSnapshot;
    private readonly ReminderService _reminders;
    private readonly Action<JarvisActionType, int> _executeAction;
    private readonly Action _onSettingsChanged;

    private readonly List<string> _commandHistory = new();
    private int _historyCursor = -1;
    private bool _hasGreeted;

    private Panel _headerPanel = null!;
    private Panel _bottomArea = null!;
    private Panel _wavePanel = null!;
    private Label _lblTitle = null!;
    private Label _lblSubtitle = null!;
    private Label _lblTelemetryStrip = null!;
    private Button _btnLang = null!;
    private Button _btnMute = null!;
    private Button _btnBrief = null!;
    private Button _btnCloudAi = null!;
    private Button _btnClose = null!;
    private FlowLayoutPanel _chatFlow = null!;
    private FlowLayoutPanel _chipsFlow = null!;
    private bool _resizingChips;
    private ChatInputBox _txtInput = null!;
    private Button _btnMic = null!;
    private Button _btnSend = null!;
    private Label _lblMicStatus = null!;
    private readonly ToolTip _tips = new() { AutoPopDelay = 5000, InitialDelay = 450 };
    private readonly System.Windows.Forms.Timer _waveTimer;

    private bool _dragging;
    private Point _dragMouse;
    private Point _dragForm;
    private float _wavePhase;
    private bool _isSpeaking;
    private bool _isListening;
    private int _audioLevel;

    public JarvisHudForm(
        AppSettings settings,
        JarvisAssistantService brain,
        JarvisVoiceService voice,
        Func<HardwareSnapshot> getSnapshot,
        ReminderService reminders,
        Action<JarvisActionType, int> executeAction,
        Action onSettingsChanged)
    {
        _settings = settings;
        _brain = brain;
        _voice = voice;
        _getSnapshot = getSnapshot;
        _reminders = reminders;
        _executeAction = executeAction;
        _onSettingsChanged = onSettingsChanged;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        Size = new Size(476, 594);
        BackColor = ThemePalette.BgWindow;
        ForeColor = ThemePalette.TextPrimary;
        KeyPreview = true;

        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape)
            {
                _voice.StopListening();
                Hide();
            }
        };

        _waveTimer = new System.Windows.Forms.Timer { Interval = 60 };
        _waveTimer.Tick += (_, _) =>
        {
            if (!Visible || IsDisposed) return;
            _wavePhase = (_wavePhase + 0.25f) % (float)(Math.PI * 2.0);
            _wavePanel?.Invalidate();
        };

        BuildUi();
        RoundedChrome.AttachTree(this);
        HookVoiceEvents();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Win32Api.WS_EX_TOOLWINDOW | Win32Api.WS_EX_TOPMOST;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Win32Api.ApplyWindowBackdrop(Handle, dark: !ThemePalette.IsLightMode, liquidGlass: ThemePalette.IsLiquidGlass, transientOverlay: true);
    }

    private void HookVoiceEvents()
    {
        _voice.SpeakingStateChanged += speaking => SafeUi(() =>
        {
            _isSpeaking = speaking;
            UpdateSubtitle();
            _wavePanel.Invalidate();
        });
        _voice.ListeningStateChanged += listening => SafeUi(() =>
        {
            _isListening = listening;
            UpdateMicButtonStyle();
            UpdateSubtitle();
            _wavePanel.Invalidate();
        });
        _voice.AudioLevelChanged += level => SafeUi(() =>
        {
            _audioLevel = level;
            if (_isListening) _wavePanel.Invalidate();
        });
        _voice.VoiceError += error => SafeUi(() => { _lblMicStatus.Text = FormattingHelper.VoiceStatusLabel(error,_settings.UseJarvisVietnamese); });
        _voice.CommandRecognized += cmd => SafeUi(() => PlaceRecognizedText(cmd));
    }

    // Preserve existing draft and require a separate Send action even for exact control commands.
    internal void PlaceRecognizedText(string command)
    {
        if (string.IsNullOrWhiteSpace(command)) return;
        bool vi = _settings.UseJarvisVietnamese;
        if (_txtInput.IsComposing)
        {
            _lblMicStatus.Text = vi ? "Đang nhập chữ; kết thúc bộ gõ trước khi nói lại." : "Finish text composition before speaking again.";
            return;
        }
        _txtInput.SelectionStart = _txtInput.TextLength;
        _txtInput.SelectionLength = 0;
        _txtInput.SelectedText = (_txtInput.TextLength == 0 ? "" : Environment.NewLine) + command.Trim();
        _txtInput.Focus();
        _lblMicStatus.Text = vi ? "Đã nhận chữ. Kiểm tra rồi nhấn Gửi." : "Text recognized. Review and press Send.";
    }

    private void BuildUi()
    {
        // 1. Top HUD Header (Draggable)
        _headerPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 58,
            BackColor = ThemePalette.BgHeader,
            Tag = "header",
            Padding = new Padding(14, 8, 10, 8),
            Cursor = Cursors.SizeAll
        };
        _headerPanel.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(90, ThemePalette.AccentCyan), 1f);
            e.Graphics.DrawLine(pen, 0, _headerPanel.Height - 1, _headerPanel.Width, _headerPanel.Height - 1);
        };
        _headerPanel.MouseDown += OnHeaderMouseDown;
        _headerPanel.MouseMove += OnHeaderMouseMove;
        _headerPanel.MouseUp += (_, _) => _dragging = false;

        _wavePanel = new BufferedPanel { Dock = DockStyle.Left, Width = 42, BackColor = Color.Transparent };
        _wavePanel.Paint += OnWavePanelPaint;
        _wavePanel.MouseDown += OnHeaderMouseDown;
        _wavePanel.MouseMove += OnHeaderMouseMove;
        _wavePanel.MouseUp += (_, _) => _dragging = false;

        var titleStack = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Padding = new Padding(8, 0, 4, 0) };
        _lblTitle = new Label
        {
            Text = "PULSE",
            Dock = DockStyle.Top,
            Height = 22,
            Font = new Font("Segoe UI", 10.2f, FontStyle.Bold),
            ForeColor = ThemePalette.AccentCyan,
            Tag = "accent"
        };
        _lblSubtitle = new Label
        {
            AutoEllipsis = true,
            Dock = DockStyle.Top,
            Height = 18,
            Font = new Font("Segoe UI", 8.0f),
            ForeColor = ThemePalette.TextSecondary
        };
        _lblTitle.MouseDown += OnHeaderMouseDown;
        _lblTitle.MouseMove += OnHeaderMouseMove;
        _lblTitle.MouseUp += (_, _) => _dragging = false;
        _lblSubtitle.MouseDown += OnHeaderMouseDown;
        _lblSubtitle.MouseMove += OnHeaderMouseMove;
        _lblSubtitle.MouseUp += (_, _) => _dragging = false;
        titleStack.Controls.Add(_lblSubtitle);
        titleStack.Controls.Add(_lblTitle);

        var rightBtns = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 6, 0, 0)
        };

        _btnLang = MakeHeaderBtn("VI", 38);
        _btnLang.Click += (_, _) => ToggleJarvisLanguage();

        _btnBrief = MakeHeaderBtn("", 32);
        VectorIcons.Set(_btnBrief,"report",18);
        _btnBrief.Click += (_, _) => SubmitUserQuery(_settings.UseJarvisVietnamese ? "Tình trạng máy" : "System status");

        _btnMute = MakeHeaderBtn("", 32);
        VectorIcons.Set(_btnMute,"volume",18);
        _btnMute.Click += (_, _) =>
        {
            _settings.JarvisVoiceEnabled = !_settings.JarvisVoiceEnabled;
            if (!_settings.JarvisVoiceEnabled) _voice.StopSpeaking();
            SettingsService.SaveAsync(_settings);
            UpdateMuteButton();
            _onSettingsChanged();
        };

        _btnCloudAi = MakeHeaderBtn("", 34);
        VectorIcons.Set(_btnCloudAi,"cloud",18);
        _btnCloudAi.Click += (_, _) => { _voice.StopListening(); using var cloud = new CloudAiForm(_settings.UseJarvisVietnamese,_getSnapshot); if(cloud.ShowDialog(this)==DialogResult.OK&&LocalAiActionPlan.IsAllowed(cloud.ConfirmedPlan)) { var plan=cloud.ConfirmedPlan!; Hide(); _executeAction(plan.Action,plan.TabIndex); } };
        
        _btnClose = MakeHeaderBtn("", 32);
        VectorIcons.Set(_btnClose,"close",18);
        _btnClose.Click += (_, _) =>
        {
            _voice.StopListening();
            Hide();
        };

        rightBtns.Controls.AddRange(new Control[] { _btnLang, _btnBrief, _btnCloudAi, _btnMute, _btnClose });
        _headerPanel.Controls.Add(titleStack);
        _headerPanel.Controls.Add(_wavePanel);
        _headerPanel.Controls.Add(rightBtns);

        // 2. Live Telemetry Status Strip
        _lblTelemetryStrip = new Label
        {
            Dock = DockStyle.Top,
            Height = 26,
            BackColor = ThemePalette.BgAltRow,
            ForeColor = ThemePalette.AccentCyan,
            Font = new Font("Consolas", 8.2f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(14, 0, 12, 0)
        };

        // 3. Bottom Input & Quick Chips Dock
        _bottomArea = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 140,
            BackColor = ThemePalette.BgSidebar,
            Tag = "sidebar",
            Padding = new Padding(12, 6, 12, 10)
        };
        _bottomArea.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(80, ThemePalette.AccentCyan), 1f);
            e.Graphics.DrawLine(pen, 0, 0, _bottomArea.Width, 0);
        };

        _chipsFlow = new FlowLayoutPanel
        {
            Name="PulseQuickActions",
            Dock = DockStyle.Top,
            Height = 64,
            WrapContents = true,
            AutoScroll = false,
            BackColor = Color.Transparent
        };

        _lblMicStatus = new Label
        {
            Dock = DockStyle.Top,
            Height = 18,
            Font = new Font("Segoe UI", 7.8f, FontStyle.Italic),
            ForeColor = ThemePalette.TextSecondary,
            Tag = "secondary",
            TextAlign = ContentAlignment.MiddleLeft
        };

        var inputRow = new Panel { Dock = DockStyle.Bottom, Height = 42, BackColor = Color.Transparent };
        _txtInput = new ChatInputBox
        {
            Dock = DockStyle.Fill,
            BackColor = ThemePalette.BgInput,
            ForeColor = ThemePalette.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle,
            Multiline = true,
            WordWrap = true,
            AcceptsReturn = true,
            ShortcutsEnabled = true,
            ImeMode = ImeMode.NoControl,
            Font = new Font("Segoe UI", 10f)
        };
        _txtInput.KeyDown += OnInputKeyDown;

        var rightInputFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            Width = 136,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(6, 0, 0, 0)
        };
        _btnMic = new Button
        {
            Text = "",
            Width = 42,
            Height = 42,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 6, 0)
        };
        ThemePalette.StyleNeutralButton(_btnMic, accentText: true);
        VectorIcons.Set(_btnMic,"mic",18);
        _btnMic.Click += (_, _) => ToggleMicListening();

        _btnSend = new Button
        {
            Text = "Gửi",
            Width = 78,
            Height = 42,
            Margin = Padding.Empty,
            Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        ThemePalette.StylePrimaryButton(_btnSend);
        VectorIcons.Set(_btnSend,"send",16);
        _btnSend.Click += (_, _) => SubmitCurrentInput();
        
        

        rightInputFlow.Controls.Add(_btnMic);
        rightInputFlow.Controls.Add(_btnSend);
        inputRow.Controls.Add(_txtInput);
        inputRow.Controls.Add(rightInputFlow);

        _bottomArea.Controls.Add(inputRow);
        _bottomArea.Controls.Add(_lblMicStatus);
        _bottomArea.Controls.Add(_chipsFlow);
        _chipsFlow.Layout+=(_,_)=>ResizeQuickChips();

        // 4. Scrollable Conversation Feed
        _chatFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = ThemePalette.BgWindow,
            Tag = "window",
            Padding = new Padding(12, 10, 12, 10)
        };

        Controls.Add(_chatFlow);
        Controls.Add(_bottomArea);
        Controls.Add(_lblTelemetryStrip);
        Controls.Add(_headerPanel);

        _chatFlow.SizeChanged += (_, _) => ReflowChatCards();
        RefreshLocalizedChrome();
    }

    private int ChatCardWidth => Math.Max(100, _chatFlow.ClientSize.Width - _chatFlow.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth - 4);

    private void ReflowChatCards()
    {
        if (_chatFlow == null || _chatFlow.IsDisposed) return;
        _chatFlow.SuspendLayout();
        try
        {
            foreach (Control item in _chatFlow.Controls)
                if (item is Panel panel) LayoutChatCard(panel, ChatCardWidth);
        }
        finally { _chatFlow.ResumeLayout(true); }
    }

    private static void LayoutChatCard(Panel card, int width)
    {
        card.SuspendLayout();
        try
        {
            card.Width = width;
            if (card.Tag is string tag && tag == "user-row")
            {
                var bubble = (Panel)card.Controls[0];
                var label = (Label)bubble.Controls[0];
                int maxWidth = Math.Max(60, width - 32);
                label.MaximumSize = new Size(Math.Max(20, maxWidth - bubble.Padding.Horizontal), 0);
                label.AutoSize = true;
                label.Location = new Point(bubble.Padding.Left, bubble.Padding.Top);
                bubble.Size = new Size(Math.Min(maxWidth, label.PreferredWidth + bubble.Padding.Horizontal), label.Height + bubble.Padding.Vertical);
                bubble.Location = new Point(width - bubble.Width, 0);
                card.Height = bubble.Height;
            }
            else if (card.Controls.Count > 0 && card.Controls[0] is FlowLayoutPanel stack)
            {
                int innerWidth = Math.Max(40, width - card.Padding.Horizontal);
                stack.MaximumSize = new Size(innerWidth, 0);
                stack.Width = innerWidth;
                foreach (Control child in stack.Controls)
                {
                    child.MaximumSize = new Size(innerWidth - child.Margin.Horizontal, 0);
                    if (child is FlowLayoutPanel actions)
                    {
                        actions.Width = innerWidth;
                        actions.PerformLayout();
                    }
                }
                stack.Location = new Point(card.Padding.Left, card.Padding.Top);
                stack.PerformLayout();
                card.Height = stack.GetPreferredSize(new Size(innerWidth, 0)).Height + card.Padding.Vertical;
            }
        }
        finally { card.ResumeLayout(true); }
    }

    public void RefreshLocalizedChrome()
    {
        bool vi = _settings.UseJarvisVietnamese;
        _btnSend.Text = vi ? "Gửi" : "Send";
        _txtInput.PlaceholderText = vi
            ? "Hỏi Pulse về máy tính bằng tiếng Việt..."
            : "Ask Pulse about your computer...";
        _lblMicStatus.Text = vi
            ? "Enter: gửi · Shift+Enter: xuống dòng"
            : "Enter: send · Shift+Enter: new line";
        _tips.SetToolTip(_btnLang, vi ? "Chuyển sang tiếng Anh" : "Switch to Vietnamese");
        _tips.SetToolTip(_btnCloudAi, vi ? "AI nâng cao" : "Advanced AI");
        _tips.SetToolTip(_btnBrief, vi ? "Báo cáo nhanh tình trạng máy" : "Quick system report");
        _tips.SetToolTip(_btnClose, vi ? "Thu gọn Pulse" : "Hide Pulse");
        _tips.SetToolTip(_btnMic, vi ? "Nhận dạng giọng nói" : "Speech recognition");
        _tips.SetToolTip(_btnSend, vi ? "Enter: gửi · Shift+Enter: xuống dòng" : "Enter: send · Shift+Enter: new line");
        _btnLang.AccessibleName = _tips.GetToolTip(_btnLang);
        _btnCloudAi.AccessibleName = _tips.GetToolTip(_btnCloudAi);
        _btnBrief.AccessibleName = _tips.GetToolTip(_btnBrief);
        _btnClose.AccessibleName = _tips.GetToolTip(_btnClose);
        _btnMic.AccessibleName = _tips.GetToolTip(_btnMic);
        _btnSend.AccessibleName = _btnSend.Text;

        ApplyThemeOnly();
        RebuildQuickChips();
    }

    private void ToggleJarvisLanguage()
    {
        bool nextVi = !_settings.UseJarvisVietnamese;
        _settings.JarvisVoiceLanguage = nextVi ? "vi" : "en";
        SettingsService.SaveAsync(_settings);
        _voice.RefreshInstalledVoices();
        RefreshLocalizedChrome();
        UpdateTelemetry(_getSnapshot());
        _onSettingsChanged();

        var actions = new List<JarvisQuickAction>();
        bool local = _settings.JarvisVietnameseVoiceMode == "local";
        bool bundled = _settings.JarvisVietnameseVoiceMode == "bundled";
        if (nextVi && bundled) _voice.PrepareBundledVoice();
        if (nextVi && bundled && !_voice.BundledVoiceFilesPresent)
            actions.Add(new("Kiểm tra giọng Việt R2", JarvisActionType.OpenTab,9));
        else if (nextVi && local && !_voice.LocalVoiceFilesPresent)
            actions.Add(new("Kiểm tra giọng Việt R1", JarvisActionType.OpenTab,9));
        else if (nextVi && !local && !bundled && !_voice.HasVietnameseVoice)
            actions.Add(new("Cài gói giọng Tiếng Việt (Windows)", JarvisActionType.OpenWindowsSpeechSettings));
        actions.Add(new(nextVi ? "Báo cáo nhanh" : "System Brief", JarvisActionType.SendFollowUp, -1, nextVi ? "Tình trạng máy" : "System status"));

        string voiceNoteVi = bundled ? (_voice.IsCompactVoiceUpdate ? (_voice.BundledVoiceFilesPresent ? "Giọng Việt R2 đã cài; xác minh khi phát." : "Bản cập nhật gọn chưa có R2; cần bộ cài đầy đủ cùng phiên bản hoặc mới hơn.") : "Giọng Việt AI R2 đã được tích hợp trong bộ cài; không cần mạng.") : local ? (_voice.LocalVoiceFilesPresent ? "Giọng Việt AI cũ (VAIS1000/Piper)." : "Gói giọng cũ chưa có; chọn giọng Windows hoặc R2 đã cài trong Tùy chọn.") : _voice.HasVietnameseVoice
            ? $"Đang dùng giọng Tiếng Việt bản địa: {_voice.ActiveVietnameseVoiceDisplayName}."
            : "Máy chưa cài gói giọng Microsoft An (vi-VN) — bạn có thể bấm nút bên dưới để cài nhanh trong Windows Settings.";

        var msg = new JarvisResponse(
            nextVi
                ? $"🇻🇳 Đã chuyển Pulse sang Tiếng Việt.\n• {voiceNoteVi}"
                : "Switched Pulse to English. Select EN to switch back to Vietnamese.",
            "Đã chuyển trợ lý ảo sang Tiếng Việt. Tôi sẵn sàng hỗ trợ bạn.",
            "Pulse is now using English.",
            JarvisSeverity.Nominal,
            actions);
        AppendJarvisMessage(msg);

        if (_settings.JarvisVoiceEnabled)
            _voice.Speak(msg.SpokenTextVi, msg.SpokenTextEn, nextVi, _settings.JarvisVoiceRate, _settings.JarvisVoiceVolume, _settings.JarvisVietnameseVoiceMode == "local", _settings.JarvisVietnameseVoiceMode == "bundled");
    }

    private void UpdateLangButton()
    {
        if (_btnLang == null || _btnLang.IsDisposed) return;
        bool vi = _settings.UseJarvisVietnamese;
        _btnLang.Text = vi ? "VI" : "EN";
        if (vi)
            ThemePalette.StylePrimaryButton(_btnLang);
        else
            ThemePalette.StyleNeutralButton(_btnLang, accentText: true);
    }

    public void ApplyThemeOnly()
    {
        BackColor = ThemePalette.BgWindow;
        ForeColor = ThemePalette.TextPrimary;
        _headerPanel.BackColor = ThemePalette.BgHeader;
        _bottomArea.BackColor = ThemePalette.BgSidebar;
        _chatFlow.BackColor = ThemePalette.BgWindow;
        _lblTelemetryStrip.BackColor = ThemePalette.BgAltRow;
        _lblTelemetryStrip.ForeColor = ThemePalette.AccentCyan;
        _lblTitle.ForeColor = ThemePalette.AccentCyan;
        _lblMicStatus.ForeColor = ThemePalette.TextSecondary;
        _txtInput.BackColor = ThemePalette.BgInput;
        _txtInput.ForeColor = ThemePalette.TextPrimary;

        ThemePalette.RefreshControlTree(this, invalidate: false);
        ThemePalette.StyleNeutralButton(_btnBrief);
        ThemePalette.StyleNeutralButton(_btnCloudAi);
        ThemePalette.StyleNeutralButton(_btnClose);
        ThemePalette.StylePrimaryButton(_btnSend);
        UpdateLangButton();
        UpdateMuteButton();
        UpdateMicButtonStyle();
        UpdateSubtitle();

        Opacity = ThemePalette.IsLiquidGlass ? 0.94 : 1.0;
        if (IsHandleCreated)
            Win32Api.ApplyWindowBackdrop(Handle, dark: !ThemePalette.IsLightMode, liquidGlass: ThemePalette.IsLiquidGlass, transientOverlay: true);
        if (Visible) Invalidate(true);
    }

    private void RebuildQuickChips()
    {
        _chipsFlow.SuspendLayout();
        var old = _chipsFlow.Controls.Cast<Control>().ToList();
        _chipsFlow.Controls.Clear();
        foreach (var c in old) c.Dispose();

        bool vi = _settings.UseJarvisVietnamese;
        var chips = vi
            ? new[]
            {
                ("Tổng quan", "Tình trạng máy"),
                ("Nhiệt độ", "Nhiệt độ máy"),
                ("Pin", "Kiểm tra pin"),
                ("Máy chậm", "Vì sao máy chậm?"),
                ("Âm lịch", "Âm lịch hôm nay"),
                ("Kiểm tra", "Kiểm tra máy")
            }
            : new[]
            {
                ("Status", "System status"),
                ("Temps", "Temperatures"),
                ("Battery", "Battery wear"),
                ("Lag?", "Why is PC slow"),
                ("Lunar", "Lunar calendar"),
                ("Check PC", "PC Diagnostics")
            };

        int chipIndex=0;
        string[] chipIcons={"grid","temp","battery","process","calendar","health"};
        foreach (var (label, query) in chips)
        {
            var b = new Button
            {
                Text = label,
                AutoSize = false,
                Width = 76,
                Height = 26,
                Font = new Font("Segoe UI", 7.8f, FontStyle.Bold),
                Padding = new Padding(4, 0, 4, 0),
                Margin = new Padding(0, 3, 8, 3),
                Cursor = Cursors.Hand
            };
            b.Width = Math.Max(68, TextRenderer.MeasureText(label, b.Font).Width + b.Padding.Horizontal + 22);
            ThemePalette.StyleNeutralButton(b, accentText: true);
            VectorIcons.Set(b,chipIcons[chipIndex++],16);
            b.Width=Math.Max(b.Width,TextRenderer.MeasureText(label,b.Font).Width+b.Padding.Horizontal+VectorIcons.ExtraWidth(b)+12);
            b.AccessibleName=label;
            string qCopy = query;
            b.Click += (_, _) => SubmitUserQuery(qCopy);
            _chipsFlow.Controls.Add(b);
        }
        _chipsFlow.ResumeLayout(true);
        ActionRowLayout.Apply(_chipsFlow,26);
        ResizeQuickChips();
    }
    private void ResizeQuickChips()
    {
        if(_resizingChips||_chipsFlow==null||_chipsFlow.IsDisposed||_lblMicStatus==null||_btnSend==null||_chipsFlow.ClientSize.Width<20)return;
        int needed=ActionRowLayout.RequiredHeight(_chipsFlow,_chipsFlow.ClientSize.Width);
        int total=needed+_lblMicStatus.Height+_btnSend.Height+_bottomArea.Padding.Vertical;
        if(_chipsFlow.Height==needed&&_bottomArea.Height==total)return;
        _resizingChips=true;
        try{_chipsFlow.Height=needed;_bottomArea.Height=total;}finally{_resizingChips=false;}
    }

    public void UpdateTelemetry(HardwareSnapshot snap)
    {
        if (IsDisposed) return;
        bool vi = _settings.UseJarvisVietnamese;
        bool f = _settings.UseFahrenheit;
        var lunar = VietnameseLunarCalendar.FromSolar(DateTime.Now);

        string cpu = FormattingHelper.FormatTempShort(snap.Cpu.PackageTempC, f);
        string gpu = FormattingHelper.FormatTempShort(snap.PrimaryGpu?.CoreTempC, f);
        string ssd = FormattingHelper.FormatTempShort(snap.HottestDriveTempC, f);
        string bat = snap.Battery.Present ? $" • {(vi ? "PIN" : "BAT")} {FormattingHelper.FormatPercent(snap.Battery.ChargePercent)}" : "";
        _lblTelemetryStrip.Text = $"CPU {cpu} • GPU {gpu} • RAM {(snap.Memory.TotalGb > 0 ? FormattingHelper.FormatPercent(snap.Memory.LoadPercent) : "--")} • {FormattingHelper.HottestDriveLabel(snap,vi)} {ssd}{bat} • {lunar.ShortLabel(vi)}";
    }

    public void ShowAnchoredNear(Point orbLocation, Size orbSize)
    {
        _voice.RefreshInstalledVoices();
        RefreshLocalizedChrome();
        UpdateTelemetry(_getSnapshot());

        if (!_hasGreeted)
        {
            _hasGreeted = true;
            var greeting = _brain.BuildStartupGreeting(_getSnapshot(), _settings);
            AppendJarvisMessage(greeting);
            if (_settings.JarvisVoiceEnabled && _settings.JarvisStartupGreeting)
                _voice.Speak(greeting.SpokenTextVi, greeting.SpokenTextEn, _settings.UseJarvisVietnamese, _settings.JarvisVoiceRate, _settings.JarvisVoiceVolume, _settings.JarvisVietnameseVoiceMode == "local", _settings.JarvisVietnameseVoiceMode == "bundled");
        }

        var wa = Screen.FromPoint(orbLocation).WorkingArea;
        int x = orbLocation.X + orbSize.Width - Width;
        if (x < wa.Left + 10) x = orbLocation.X;
        x = Math.Clamp(x, wa.Left + 10, Math.Max(wa.Left + 10, wa.Right - Width - 10));

        int y = orbLocation.Y - Height - 10;
        if (y < wa.Top + 10) y = orbLocation.Y + orbSize.Height + 10;
        y = Math.Clamp(y, wa.Top + 10, Math.Max(wa.Top + 10, wa.Bottom - Height - 10));

        Location = new Point(x, y);
        Show();
        BringToFront();
        Activate();
        _waveTimer.Start();
        _txtInput.Focus();
    }

    public void ToggleAnchoredNear(Point orbLocation, Size orbSize)
    {
        if (Visible)
        {
            _voice.StopListening();
            _waveTimer.Stop();
            Hide();
        }
        else
        {
            ShowAnchoredNear(orbLocation, orbSize);
        }
    }

    public void PushSentinelAlert(JarvisSentinelAlert alert, bool speakNow)
    {
        if (IsDisposed) return;
        _hasGreeted = true;
        var resp = new JarvisResponse(
            $"⚠ {alert.Title}\n{alert.Message}",
            alert.SpokenTextVi,
            alert.SpokenTextEn,
            alert.Severity,
            alert.Actions);
        AppendJarvisMessage(resp);

        if (speakNow && _settings.JarvisVoiceEnabled)
            _voice.Speak(alert.SpokenTextVi, alert.SpokenTextEn, _settings.UseJarvisVietnamese, _settings.JarvisVoiceRate, _settings.JarvisVoiceVolume, _settings.JarvisVietnameseVoiceMode == "local", _settings.JarvisVietnameseVoiceMode == "bundled");
    }

    public void SpeakQuickBriefing()
    {
        var brief = _brain.ProcessQuery(_settings.UseJarvisVietnamese ? "Tình trạng máy" : "System status", _getSnapshot(), _settings, _reminders.Items);
        _hasGreeted = true;
        AppendJarvisMessage(brief);
        if (_settings.JarvisVoiceEnabled)
            _voice.Speak(brief.SpokenTextVi, brief.SpokenTextEn, _settings.UseJarvisVietnamese, _settings.JarvisVoiceRate, _settings.JarvisVoiceVolume, _settings.JarvisVietnameseVoiceMode == "local", _settings.JarvisVietnameseVoiceMode == "bundled");
    }

    private void ToggleMicListening()
    {
        if (_isListening)
        {
            _voice.StopListening();
            _lblMicStatus.Text = _settings.UseJarvisVietnamese ? "Đã dừng lắng nghe." : "Listening stopped.";
            return;
        }
        var (_, msg) = _voice.StartListening(_settings.UseJarvisVietnamese);
        _lblMicStatus.Text = msg;
    }

    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        // Leave composition/keyboard input to the native Unicode editor.
        // In particular, Enter can commit an IME candidate rather than send.
        if (_txtInput.IsComposing) return;
        if (e.KeyCode == Keys.Enter && !e.Shift && !e.Alt)
        {
            e.SuppressKeyPress = true;
            SubmitCurrentInput();
        }
        else if (e.KeyCode == Keys.Up && e.Control && _commandHistory.Count > 0)
        {
            e.SuppressKeyPress = true;
            _historyCursor = _historyCursor <= 0 ? _commandHistory.Count - 1 : _historyCursor - 1;
            _txtInput.Text = _commandHistory[_historyCursor];
            _txtInput.SelectionStart = _txtInput.Text.Length;
        }
        else if (e.KeyCode == Keys.Down && e.Control && _commandHistory.Count > 0)
        {
            e.SuppressKeyPress = true;
            _historyCursor = (_historyCursor + 1) % _commandHistory.Count;
            _txtInput.Text = _commandHistory[_historyCursor];
            _txtInput.SelectionStart = _txtInput.Text.Length;
        }
    }

    private void SubmitCurrentInput()
    {
        if (_txtInput.IsComposing) return;
        string text = (_txtInput.Text ?? "").Trim();
        if (string.IsNullOrEmpty(text)) return;
        _txtInput.Clear();
        _commandHistory.Add(text);
        if (_commandHistory.Count > 40) _commandHistory.RemoveAt(0);
        _historyCursor = -1;
        SubmitUserQuery(text);
    }

    private void SubmitUserQuery(string text)
    {
        AppendUserMessage(text);
        var resp = _brain.ProcessQuery(text, _getSnapshot(), _settings, _reminders.Items);
        AppendJarvisMessage(resp);

        if (resp.DirectAction != JarvisActionType.None)
            _executeAction(resp.DirectAction, resp.DirectTabIndex);

        if (_settings.JarvisVoiceEnabled && (!string.IsNullOrWhiteSpace(resp.SpokenTextVi) || !string.IsNullOrWhiteSpace(resp.SpokenTextEn)))
            _voice.Speak(resp.SpokenTextVi, resp.SpokenTextEn, _settings.UseJarvisVietnamese, _settings.JarvisVoiceRate, _settings.JarvisVoiceVolume, _settings.JarvisVietnameseVoiceMode == "local", _settings.JarvisVietnameseVoiceMode == "bundled");
    }

    private void AppendUserMessage(string text)
    {
        TrimOldMessages();
        int cardW = ChatCardWidth;
        var wrap = new Panel
        {
            Width = cardW,
            AutoSize = false,
            Tag = "user-row",
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 8)
        };
        var bubble = new Panel
        {
            AutoSize = false,
            BackColor = ThemePalette.AccentPrimaryBg,
            Tag = "user-bubble",
            Padding = new Padding(10, 7, 10, 7),
            Dock = DockStyle.None
        };
        var lbl = new Label
        {
            Text = text,
            AutoSize = true,
            MaximumSize = new Size(cardW - 60, 0),
            Font = new Font("Segoe UI", 9.0f, FontStyle.Bold),
            ForeColor = Color.White,
            Tag = "on-accent"
        };
        bubble.Controls.Add(lbl);
        AddCopyMenu(bubble, text);
        lbl.ContextMenuStrip = bubble.ContextMenuStrip;
        wrap.Controls.Add(bubble);
        LayoutChatCard(wrap, cardW);
        _chatFlow.Controls.Add(wrap);
        ReflowChatCards();
        ScrollChatToBottom();
    }

    private void AppendJarvisMessage(JarvisResponse resp)
    {
        TrimOldMessages();
        int cardW = ChatCardWidth;
        Color accent = resp.Severity switch
        {
            JarvisSeverity.Critical => ThemePalette.AccentRose,
            JarvisSeverity.Warning => ThemePalette.AccentAmber,
            JarvisSeverity.Info => ThemePalette.AccentEmerald,
            _ => ThemePalette.AccentCyan
        };

        var card = new Panel
        {
            Width = cardW,
            AutoSize = false,
            BackColor = ThemePalette.BgCard,
            Tag = "card",
            Padding = new Padding(12, 8, 10, 8),
            Margin = new Padding(0, 0, 0, 10)
        };
        var sevCopy = resp.Severity;
        card.Paint += (_, e) =>
        {
            Color a = sevCopy switch
            {
                JarvisSeverity.Critical => ThemePalette.AccentRose,
                JarvisSeverity.Warning => ThemePalette.AccentAmber,
                JarvisSeverity.Info => ThemePalette.AccentEmerald,
                _ => ThemePalette.AccentCyan
            };
            using var stripe = new SolidBrush(a);
            using var bd = new Pen(Color.FromArgb(80, a), 1f);
            e.Graphics.FillRectangle(stripe, 0, 0, 4, card.Height);
            e.Graphics.DrawRectangle(bd, 0, 0, card.Width - 1, card.Height - 1);
        };

        var stack = new FlowLayoutPanel
        {
            Dock = DockStyle.None,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Width = cardW - 22,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Color.Transparent,
            MaximumSize = new Size(cardW - 24, 0)
        };

        var hdr = new Label
        {
            Text = $"Pulse  •  {DateTime.Now:HH:mm}",
            AutoSize = true,
            Font = new Font("Consolas", 7.6f, FontStyle.Bold),
            ForeColor = accent,
            Tag = resp.Severity switch
            {
                JarvisSeverity.Critical => "rose",
                JarvisSeverity.Warning => "amber",
                JarvisSeverity.Info => "emerald",
                _ => "accent"
            },
            Margin = new Padding(0, 0, 0, 4)
        };
        var body = new Label
        {
            Text = resp.Text,
            AutoSize = true,
            MaximumSize = new Size(cardW - 28, 0),
            Font = new Font("Segoe UI", 8.8f),
            ForeColor = ThemePalette.TextPrimary,
            Tag = "primary",
            Margin = new Padding(0, 0, 0, resp.Actions.Count > 0 ? 7 : 2)
        };
        stack.Controls.Add(hdr);
        stack.Controls.Add(body);
        AddCopyMenu(card, resp.Text);
        body.ContextMenuStrip = card.ContextMenuStrip;

        if (resp.Actions.Count > 0)
        {
            var actFlow = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                MaximumSize = new Size(cardW - 26, 0),
                BackColor = Color.Transparent,
                Margin = Padding.Empty
            };
            foreach (var act in resp.Actions)
            {
                var btn = new Button
                {
                    Text = VectorIcons.Clean(act.Label),
                    AutoSize = false,
                    Height = 27,
                    Font = new Font("Segoe UI", 7.9f, FontStyle.Bold),
                    Padding = new Padding(6, 0, 6, 0),
                    Margin = new Padding(0, 3, 8, 3),
                    Cursor = Cursors.Hand
                };
                ThemePalette.StyleNeutralButton(btn, accentText: true);
                VectorIcons.Set(btn,VectorIcons.Action(act),16);
                btn.AccessibleName=btn.Text;
                btn.AutoEllipsis=true;
                btn.Width = Math.Min(cardW - 28, Math.Max(70, TextRenderer.MeasureText(btn.Text,btn.Font).Width + btn.Padding.Horizontal + VectorIcons.ExtraWidth(btn)+12));
                _tips.SetToolTip(btn, btn.Text);
                var captured = act;
                btn.Click += (_, _) =>
                {
                    if (captured.Action == JarvisActionType.SendFollowUp && !string.IsNullOrWhiteSpace(captured.FollowUpPrompt))
                        SubmitUserQuery(captured.FollowUpPrompt);
                    else
                        _executeAction(captured.Action, captured.TabIndex);
                };
                actFlow.Controls.Add(btn);
            }
            stack.Controls.Add(actFlow);
        }

        card.Controls.Add(stack);
        LayoutChatCard(card, cardW);
        _chatFlow.Controls.Add(card);
        ReflowChatCards();
        ScrollChatToBottom();
    }

    private void AddCopyMenu(Control target, string text)
    {
        var menu = new ContextMenuStrip();
        var copy = new ToolStripMenuItem(_settings.UseJarvisVietnamese ? "Sao chép nội dung" : "Copy text");
        copy.Click += (_, _) =>
        {
            try { if (!string.IsNullOrWhiteSpace(text)) Clipboard.SetText(text, TextDataFormat.UnicodeText); }
            catch (ExternalException) { _lblMicStatus.Text = _settings.UseJarvisVietnamese ? "Bộ nhớ tạm đang bận. Vui lòng thử lại." : "Clipboard busy, try again."; }
        };
        menu.Items.Add(copy);
        target.ContextMenuStrip = menu;
        target.Disposed += (_, _) => menu.Dispose();
    }

    private void TrimOldMessages()
    {
        while (_chatFlow.Controls.Count >= MaxMessages)
        {
            var first = _chatFlow.Controls[0];
            _chatFlow.Controls.RemoveAt(0);
            first.Dispose();
        }
    }

    private void ScrollChatToBottom()
    {
        if (_chatFlow.Controls.Count > 0)
            _chatFlow.ScrollControlIntoView(_chatFlow.Controls[_chatFlow.Controls.Count - 1]);
    }

    private void UpdateSubtitle()
    {
        bool vi = _settings.UseJarvisVietnamese;
        if (_isListening)
            _lblSubtitle.Text = vi ? "● Đang nghe lệnh giọng nói..." : "● Listening for voice command...";
        else if (_isSpeaking)
            _lblSubtitle.Text = vi ? "● Đang phản hồi bằng giọng nói..." : "● Speaking…";
        else if (vi)
        {
            string voiceTag = _settings.JarvisVietnameseVoiceMode == "bundled" ? (_voice.BundledVoiceFilesPresent ? "AI Việt R2 cục bộ" : "R2 chưa có") : _settings.JarvisVietnameseVoiceMode == "local" ? (_voice.LocalVoiceFilesPresent ? "AI cục bộ (R1)" : "Gói cũ chưa có") : _voice.HasVietnameseVoice
                ? _voice.ActiveVietnameseVoiceDisplayName.Replace("Microsoft ", "", StringComparison.OrdinalIgnoreCase)
                : "Chưa có giọng đọc";
            _lblSubtitle.Text = $"● Tiếng Việt • {voiceTag}";
        }
        else
            _lblSubtitle.Text = "● English • Local assistant";

        _lblSubtitle.ForeColor = (_isListening || _isSpeaking)
            ? ThemePalette.AccentEmerald
            : ThemePalette.TextSecondary;
    }

    private void UpdateMuteButton()
    {
        ThemePalette.StyleNeutralButton(_btnMute, accentText: _settings.JarvisVoiceEnabled);
        _btnMute.Text = "";
        VectorIcons.Set(_btnMute,_settings.JarvisVoiceEnabled?"volume":"mute",18);
        bool vi = _settings.UseJarvisVietnamese;
        string tip = _settings.JarvisVoiceEnabled ? (vi ? "Tắt giọng nói" : "Mute speech") : (vi ? "Bật giọng nói" : "Enable speech");
        _tips.SetToolTip(_btnMute, tip);
        _btnMute.AccessibleName = tip;
        if (!_settings.JarvisVoiceEnabled)
            _btnMute.ForeColor = ThemePalette.TextSecondary;
    }

    private void UpdateMicButtonStyle()
    {
        if (_isListening)
        {
            _btnMic.Tag = null;
            _btnMic.BackColor = ThemePalette.AccentSuccessBg;
            _btnMic.ForeColor = Color.White;
            _btnMic.FlatAppearance.BorderSize = 0;
        }
        else
        {
            ThemePalette.StyleNeutralButton(_btnMic, accentText: true);
        }
        VectorIcons.Set(_btnMic,_isListening?"stop":"mic",18);
    }

    private void OnWavePanelPaint(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int w = _wavePanel.Width, h = _wavePanel.Height;
        int cx = w / 2, cy = h / 2;
        Color col = (_isListening || _isSpeaking) ? ThemePalette.AccentEmerald : ThemePalette.AccentCyan;

        using var ringPen = new Pen(col, 2f);
        g.DrawArc(ringPen, cx - 15, cy - 15, 30, 30, _wavePhase * 57.3f, 220f);
        using var innerPen = new Pen(Color.FromArgb(140, col), 1.3f);
        g.DrawEllipse(innerPen, cx - 10, cy - 10, 20, 20);

        int bars = 5;
        float bw = 2.4f, gap = 1.6f;
        float sx = cx - (bars * bw + (bars - 1) * gap) / 2f;
        using var br = new SolidBrush(ThemePalette.IsLightMode ? ThemePalette.TextPrimary : Color.White);
        for (int i = 0; i < bars; i++)
        {
            float amp = (_isSpeaking || _isListening)
                ? (float)(0.3 + 0.7 * Math.Abs(Math.Sin(_wavePhase * 2f + i * 0.9f))) * (_isListening ? Math.Max(0.35f, _audioLevel / 65f) : 1f)
                : (float)(0.25 + 0.25 * Math.Abs(Math.Sin(_wavePhase + i * 0.7f)));
            float bh = Math.Clamp(14f * amp, 3f, 14f);
            g.FillRectangle(br, sx + i * (bw + gap), cy - bh / 2f, bw, bh);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        if (ThemePalette.IsLiquidGlass)
        {
            ThemePalette.DrawGlassOverlaySurface(g, ClientRectangle, 14, lightGlass: ThemePalette.IsLiquidGlassLight, accentBorder: Color.FromArgb(175, ThemePalette.AccentCyan));
        }
        else
        {
            using var border = new Pen(Color.FromArgb(120, ThemePalette.AccentCyan), 1.2f);
            g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        }

        using var corner = new Pen(Color.FromArgb(ThemePalette.IsLiquidGlass ? 235 : 210, ThemePalette.AccentCyan), 2.2f);
        int L = 16;
        g.DrawLine(corner, 1, 1, L, 1); g.DrawLine(corner, 1, 1, 1, L);
        g.DrawLine(corner, Width - L, 1, Width - 2, 1); g.DrawLine(corner, Width - 2, 1, Width - 2, L);
        g.DrawLine(corner, 1, Height - 2, L, Height - 2); g.DrawLine(corner, 1, Height - L, 1, Height - 2);
        g.DrawLine(corner, Width - L, Height - 2, Width - 2, Height - 2); g.DrawLine(corner, Width - 2, Height - L, Width - 2, Height - 2);
    }

    private void OnHeaderMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            _dragging = true;
            _dragMouse = Cursor.Position;
            _dragForm = Location;
        }
    }

    private void OnHeaderMouseMove(object? sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        Point cur = Cursor.Position;
        Location = new Point(_dragForm.X + (cur.X - _dragMouse.X), _dragForm.Y + (cur.Y - _dragMouse.Y));
    }

    private static Button MakeHeaderBtn(string text, int w)
    {
        var b = new Button
        {
            Text = text,
            Width = w,
            Height = 28,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Margin = new Padding(4, 0, 0, 0)
        };
        ThemePalette.StyleNeutralButton(b);
        return b;
    }

    private void SafeUi(Action action)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try
        {
            if (InvokeRequired) BeginInvoke(action);
            else action();
        }
        catch { }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _waveTimer.Stop();
            _waveTimer.Dispose();
            _tips.Dispose();
        }
        base.Dispose(disposing);
    }

    // Native WinForms Unicode text entry; no substitute keyboard or forced
    // transliteration. Respect Windows/third-party IME composition.
    private sealed class ChatInputBox : TextBox
    {
        public bool IsComposing { get; private set; }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x010D) IsComposing = true; // WM_IME_STARTCOMPOSITION
            base.WndProc(ref m);
            if (m.Msg == 0x010E) IsComposing = false; // WM_IME_ENDCOMPOSITION
        }
        protected override void OnLostFocus(EventArgs e)
        {
            IsComposing = false;
            base.OnLostFocus(e);
        }
    }

    private sealed class BufferedPanel : Panel
    {
        public BufferedPanel() => DoubleBuffered = true;
    }
}
