using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using SysPulseMonitor.Models;
using SysPulseMonitor.Native;
using SysPulseMonitor.Services;

namespace SysPulseMonitor.UI;

/// <summary>
/// Pure Win32/GDI+ floating Iron Man J.A.R.V.I.S. Arc-Reactor Orb with true per-pixel alpha transparency
/// via UpdateLayeredWindow (ZERO WebView, ZERO jagged rectangle edges).
/// Dynamically shifts glow color based on live PC health, speaking/listening state, and unread alerts.
/// </summary>
internal sealed class JarvisFloatingOrbForm : Form
{
    private readonly AppSettings _settings;
    private readonly Action _onToggleHud;
    private readonly Action _onQuickVoiceBrief;
    private readonly Action _onSettingsChanged;

    private readonly System.Windows.Forms.Timer _animTimer;
    private float _outerAngle;
    private float _innerAngle;
    private float _pulsePhase;
    private bool _isHovered;
    private bool _isSpeaking;
    private bool _isListening;
    private int _audioLevel;
    private bool _hasUnreadAlert;
    private JarvisSeverity _severity = JarvisSeverity.Nominal;
    private string _centerLabel = "AI";

    private bool _mouseDown;
    private bool _dragged;
    private Point _dragStartMouse;
    private Point _dragStartForm;

    public JarvisFloatingOrbForm(
        AppSettings settings,
        Action onToggleHud,
        Action onQuickVoiceBrief,
        Action onSettingsChanged)
    {
        _settings = settings;
        _onToggleHud = onToggleHud;
        _onQuickVoiceBrief = onQuickVoiceBrief;
        _onSettingsChanged = onSettingsChanged;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        Cursor = Cursors.Hand;

        int sz = Math.Clamp(_settings.JarvisOrbSize, 56, 96);
        Size = new Size(sz, sz);
        PositionFromSettings();
        ContextMenuStrip = BuildContextMenu();

        MouseEnter += (_, _) => { _isHovered = true; RenderFrame(); };
        MouseLeave += (_, _) => { _isHovered = false; RenderFrame(); };
        MouseDown += OnOrbMouseDown;
        MouseMove += OnOrbMouseMove;
        MouseUp += OnOrbMouseUp;

        _animTimer = new System.Windows.Forms.Timer { Interval = 50 }; // Smooth 20 FPS, minimal CPU
        _animTimer.Tick += (_, _) =>
        {
            if (!Visible || !IsHandleCreated) return;
            float speed = _isSpeaking || _isListening ? 2.4f : _severity == JarvisSeverity.Critical ? 2.0f : 1.0f;
            _outerAngle = (_outerAngle + 1.8f * speed) % 360f;
            _innerAngle = (_innerAngle - 2.6f * speed + 360f) % 360f;
            _pulsePhase = (_pulsePhase + 0.14f * speed) % (float)(Math.PI * 2.0);
            RenderFrame();
        };
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Win32Api.WS_EX_LAYERED | Win32Api.WS_EX_TOOLWINDOW | Win32Api.WS_EX_TOPMOST | Win32Api.WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    public void SetVoiceState(bool speaking, bool listening, int audioLevel = 0)
    {
        _isSpeaking = speaking;
        _isListening = listening;
        _audioLevel = Math.Clamp(audioLevel, 0, 100);
        if (Visible && IsHandleCreated) RenderFrame();
    }

    public void SetUnreadAlert(bool hasUnread)
    {
        _hasUnreadAlert = hasUnread;
        if (Visible && IsHandleCreated) RenderFrame();
    }

    public void ApplySettings()
    {
        int sz = Math.Clamp(_settings.JarvisOrbSize, 56, 96);
        if (Width != sz || Height != sz)
            Size = new Size(sz, sz);

        var old = ContextMenuStrip;
        ContextMenuStrip = BuildContextMenu();
        old?.Dispose();

        EnsureOnScreen();

        if (!_settings.ShowJarvisOrb)
        {
            _animTimer.Stop();
            if (Visible) Hide();
            return;
        }

        if (!Visible) Show();
        _animTimer.Start();
        RenderFrame();
    }

    public void ApplyThemeOnly()
    {
        if (Visible && IsHandleCreated)
            RenderFrame();
    }

    public void UpdateTelemetry(HardwareSnapshot snap, JarvisSeverity severity)
    {
        _severity = severity;
        _centerLabel = snap.Cpu.PackageTempC.HasValue
            ? $"{Math.Round(FormattingHelper.ToDisplayTemp(snap.Cpu.PackageTempC.Value, _settings.UseFahrenheit)):0}°"
            : "AI";

        if (!_settings.ShowJarvisOrb)
        {
            _animTimer.Stop();
            if (Visible) Hide();
            return;
        }

        if (_settings.JarvisHideInFullscreen && Win32Api.IsForegroundFullscreen(Screen.FromControl(this)))
        {
            _animTimer.Stop();
            if (Visible) Hide();
            return;
        }

        if (!Visible)
        {
            EnsureOnScreen();
            Show();
        }
        if (!_animTimer.Enabled)
            _animTimer.Start();

        RenderFrame();
    }

    private void RenderFrame()
    {
        if (!IsHandleCreated || !OperatingSystem.IsWindows() || Width < 32 || Height < 32) return;

        int s = Width;
        using var bmp = new Bitmap(s, s, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);

            Color primary = (_isListening || _isSpeaking)
                ? Color.FromArgb(45, 212, 191)   // Emerald active voice
                : _severity switch
                {
                    JarvisSeverity.Critical => Color.FromArgb(248, 113, 113), // Crimson alert
                    JarvisSeverity.Warning => Color.FromArgb(251, 191, 36),   // Amber caution
                    _ => Color.FromArgb(56, 189, 248)                          // Iron Man Cyan
                };

            float pulse = (float)(0.5 + 0.5 * Math.Sin(_pulsePhase));
            float cx = s / 2f;
            float cy = s / 2f;

            // 1. Soft holographic outer glow halo
            int haloPad = 2;
            using (var haloPath = new GraphicsPath())
            {
                haloPath.AddEllipse(haloPad, haloPad, s - haloPad * 2, s - haloPad * 2);
                using var pgb = new PathGradientBrush(haloPath)
                {
                    CenterColor = Color.FromArgb((int)(85 + pulse * 55 + (_isHovered ? 35 : 0)), primary),
                    SurroundColors = new[] { Color.FromArgb(0, primary) }
                };
                g.FillPath(pgb, haloPath);
            }

            // 2. Dark obsidian glass core circle
            float corePad = s * 0.14f;
            var coreRect = new RectangleF(corePad, corePad, s - corePad * 2, s - corePad * 2);
            using (var coreGrad = new LinearGradientBrush(coreRect, Color.FromArgb(238, 11, 20, 42), Color.FromArgb(242, 18, 34, 62), 45f))
            {
                g.FillEllipse(coreGrad, coreRect);
            }

            // 3. Rotating outer segmented Arc-Reactor ring (3 futuristic arcs)
            float outerPad = s * 0.09f;
            var outerRect = new RectangleF(outerPad, outerPad, s - outerPad * 2, s - outerPad * 2);
            using (var outerPen = new Pen(Color.FromArgb(230, primary), Math.Max(2f, s * 0.036f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                for (int i = 0; i < 3; i++)
                    g.DrawArc(outerPen, outerRect, _outerAngle + i * 120f, 76f);
            }

            // 4. Counter-rotating inner precision segmented ring
            float innerPad = s * 0.20f;
            var innerRect = new RectangleF(innerPad, innerPad, s - innerPad * 2, s - innerPad * 2);
            using (var innerPen = new Pen(Color.FromArgb(165, primary), Math.Max(1.3f, s * 0.022f)))
            {
                for (int i = 0; i < 6; i++)
                    g.DrawArc(innerPen, innerRect, _innerAngle + i * 60f, 34f);
            }

            // 5. Inner luminous ring border + Liquid Glass crystal specular lens reflection
            using (var rimPen = new Pen(Color.FromArgb((int)(120 + pulse * 90), Color.White), 1f))
            {
                float rimPad = s * 0.26f;
                g.DrawEllipse(rimPen, rimPad, rimPad, s - rimPad * 2, s - rimPad * 2);
            }
            if (ThemePalette.IsLiquidGlass)
            {
                var specRect = new RectangleF(coreRect.X + s * 0.12f, coreRect.Y + s * 0.05f, coreRect.Width - s * 0.24f, coreRect.Height * 0.34f);
                using var specBrush = new LinearGradientBrush(
                    specRect,
                    Color.FromArgb(ThemePalette.IsLiquidGlassLight ? 150 : 95, Color.White),
                    Color.FromArgb(0, Color.White),
                    90f);
                g.FillEllipse(specBrush, specRect);
            }

            // 6. Center Content: Animated Waveform Equalizer (when speaking/listening) OR Crisp Temp/AI badge
            if (_isSpeaking || _isListening)
            {
                int bars = 5;
                float barW = Math.Max(2.2f, s * 0.042f);
                float gap = barW * 0.85f;
                float totalW = bars * barW + (bars - 1) * gap;
                float startX = cx - totalW / 2f;
                float maxH = s * 0.30f;

                using var barBrush = new SolidBrush(Color.White);
                for (int i = 0; i < bars; i++)
                {
                    float wave = (float)(0.35 + 0.65 * Math.Abs(Math.Sin(_pulsePhase * 1.8f + i * 0.9f)));
                    float levelBoost = _isListening ? Math.Max(0.35f, _audioLevel / 70f) : 1.0f;
                    float bh = Math.Clamp(maxH * wave * levelBoost, 4f, maxH);
                    g.FillRectangle(barBrush, startX + i * (barW + gap), cy - bh / 2f, barW, bh);
                }
            }
            else
            {
                using var font = new Font("Segoe UI", Math.Max(8.5f, s * 0.165f), FontStyle.Bold, GraphicsUnit.Pixel);
                using var subFont = new Font("Segoe UI", Math.Max(6.5f, s * 0.105f), FontStyle.Bold, GraphicsUnit.Pixel);
                using var txtBrush = new SolidBrush(Color.FromArgb(245, 248, 255));
                using var subBrush = new SolidBrush(primary);
                using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

                g.DrawString(_centerLabel, font, txtBrush, new RectangleF(0, cy - s * 0.15f, s, s * 0.22f), sf);
                g.DrawString("HUD", subFont, subBrush, new RectangleF(0, cy + s * 0.06f, s, s * 0.14f), sf);
            }

            // 7. Unread Alert Notification Beacon (top-right pulsing dot)
            if (_hasUnreadAlert)
            {
                float dotR = Math.Max(6f, s * 0.11f);
                float dx = s - dotR - s * 0.10f;
                float dy = s * 0.10f;
                using var dotBg = new SolidBrush(Color.FromArgb(255, 239, 68, 68));
                using var dotBorder = new Pen(Color.White, 1.5f);
                g.FillEllipse(dotBg, dx, dy, dotR, dotR);
                g.DrawEllipse(dotBorder, dx, dy, dotR, dotR);
            }
        }

        Win32Api.SetLayeredBitmap(Handle, bmp, Location, 255);
    }

    private void OnOrbMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            _mouseDown = true;
            _dragged = false;
            _dragStartMouse = Cursor.Position;
            _dragStartForm = Location;
        }
    }

    private void OnOrbMouseMove(object? sender, MouseEventArgs e)
    {
        if (!_mouseDown || _settings.JarvisLockPosition) return;
        Point cur = Cursor.Position;
        int dx = cur.X - _dragStartMouse.X;
        int dy = cur.Y - _dragStartMouse.Y;
        if (!_dragged && (Math.Abs(dx) > 5 || Math.Abs(dy) > 5))
            _dragged = true;

        if (!_dragged) return;

        int nx = _dragStartForm.X + dx;
        int ny = _dragStartForm.Y + dy;

        var wa = Screen.FromPoint(cur).WorkingArea;
        if (Math.Abs(nx - wa.Left) < 14) nx = wa.Left + 4;
        if (Math.Abs((nx + Width) - wa.Right) < 14) nx = wa.Right - Width - 4;
        if (Math.Abs(ny - wa.Top) < 14) ny = wa.Top + 4;
        if (Math.Abs((ny + Height) - wa.Bottom) < 14) ny = wa.Bottom - Height - 4;

        Location = new Point(nx, ny);
        RenderFrame();
    }

    private void OnOrbMouseUp(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || !_mouseDown) return;
        _mouseDown = false;

        if (_dragged)
        {
            _settings.JarvisOrbX = Location.X;
            _settings.JarvisOrbY = Location.Y;
            SettingsService.Save(_settings);
        }
        else
        {
            _hasUnreadAlert = false;
            RenderFrame();
            _onToggleHud();
        }
    }

    private void PositionFromSettings()
    {
        if (_settings.JarvisOrbX >= 0 && _settings.JarvisOrbY >= 0)
        {
            Location = new Point(_settings.JarvisOrbX, _settings.JarvisOrbY);
            EnsureOnScreen();
        }
        else
        {
            var wa = Win32Api.GetTargetScreen(_settings.TaskbarMonitorIndex).WorkingArea;
            Location = new Point(wa.Right - Width - 22, wa.Bottom - Height - 26);
        }
    }

    private void EnsureOnScreen()
    {
        var rect = new Rectangle(Location, Size);
        if (!Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(rect)))
        {
            var wa = Win32Api.GetTargetScreen(_settings.TaskbarMonitorIndex).WorkingArea;
            Location = new Point(wa.Right - Width - 22, wa.Bottom - Height - 26);
            _settings.JarvisOrbX = Location.X;
            _settings.JarvisOrbY = Location.Y;
        }
    }

    private ContextMenuStrip BuildContextMenu()
    {
        bool vi = _settings.UseJarvisVietnamese;
        var menu = new ContextMenuStrip();

        menu.Items.Add(vi ? "Mở Trợ lý J.A.R.V.I.S. (Ctrl+Alt+J)" : "Open J.A.R.V.I.S. HUD (Ctrl+Alt+J)", null, (_, _) => _onToggleHud());
        menu.Items.Add(vi ? "Đọc báo cáo sức khỏe máy ngay" : "Speak Live System Briefing", null, (_, _) => _onQuickVoiceBrief());
        menu.Items.Add(new ToolStripSeparator());

        var langItem = new ToolStripMenuItem(vi ? "Ngôn ngữ J.A.R.V.I.S.: Tiếng Việt (bấm đổi EN)" : "J.A.R.V.I.S. Language: English (click for VI)")
        {
            Checked = vi
        };
        langItem.Click += (_, _) =>
        {
            _settings.JarvisVoiceLanguage = _settings.UseJarvisVietnamese ? "en" : "vi";
            SettingsService.SaveAsync(_settings);
            _onSettingsChanged();
        };
        menu.Items.Add(langItem);

        var voiceItem = new ToolStripMenuItem(vi ? "Bật giọng nói phản hồi" : "Enable Voice Output") { Checked = _settings.JarvisVoiceEnabled };
        voiceItem.Click += (_, _) =>
        {
            _settings.JarvisVoiceEnabled = !_settings.JarvisVoiceEnabled;
            SettingsService.SaveAsync(_settings);
            _onSettingsChanged();
        };
        menu.Items.Add(voiceItem);

        menu.Items.Add(
            vi ? "Cài gói giọng Tiếng Việt (Windows Speech)..." : "Install Vietnamese Voice Pack (Windows)...",
            null,
            (_, _) => JarvisVoiceService.OpenWindowsVietnameseVoiceSettings());

        var lockItem = new ToolStripMenuItem(vi ? "Khóa vị trí quả cầu nổi" : "Lock Orb Position") { Checked = _settings.JarvisLockPosition };
        lockItem.Click += (_, _) =>
        {
            _settings.JarvisLockPosition = !_settings.JarvisLockPosition;
            SettingsService.SaveAsync(_settings);
            _onSettingsChanged();
        };
        menu.Items.Add(lockItem);

        menu.Items.Add(new ToolStripSeparator());

        var hideItem = new ToolStripMenuItem(vi ? "Ẩn quả cầu trợ lý nổi" : "Hide Floating J.A.R.V.I.S. Orb");
        hideItem.Click += (_, _) =>
        {
            _settings.ShowJarvisOrb = false;
            SettingsService.SaveAsync(_settings);
            _onSettingsChanged();
        };
        menu.Items.Add(hideItem);

        return menu;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _animTimer.Stop();
            _animTimer.Dispose();
            ContextMenuStrip?.Dispose();
            ContextMenuStrip = null;
        }
        base.Dispose(disposing);
    }
}
