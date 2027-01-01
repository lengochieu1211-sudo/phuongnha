using System.Drawing.Drawing2D;
using SysPulseMonitor.Models;
using SysPulseMonitor.Native;
using SysPulseMonitor.Services;

namespace SysPulseMonitor.UI;

/// <summary>
/// Native Win32 Taskbar Overlay Bar compatible with Windows 10 & Windows 11 across single & multi-monitor setups.
/// Clicking the Lunar token pops up MiniLunarPopupForm; clicking telemetry metrics opens MainForm.
/// </summary>
internal sealed class TaskbarOverlayForm : Form
{
    private readonly AppSettings _settings;
    private readonly Action _onOpenMain;
    private readonly Action _onOpenMiniLunar;
    private readonly Action _onSettingsChanged;
    private HardwareSnapshot _snapshot = new();
    private bool _isLightTaskbar;
    private readonly System.Windows.Forms.Timer _layoutTimer = new() { Interval = 600 };
    private Task<Rectangle[]?>? _occupancyTask;
    private Rectangle _requestedBar, _observedBar;
    private Rectangle[]? _occupied;
    private DateTime _observedUtc = DateTime.MinValue, _requestedUtc;
    private RectangleF _lunarHitRect = RectangleF.Empty;

    public TaskbarOverlayForm(AppSettings settings, Action onOpenMain, Action onOpenMiniLunar, Action onSettingsChanged)
    {
        _settings = settings;
        _onOpenMain = onOpenMain;
        _onOpenMiniLunar = onOpenMiniLunar;
        _onSettingsChanged = onSettingsChanged;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        Cursor = Cursors.Hand;
        ContextMenuStrip = BuildContextMenu();
        _layoutTimer.Tick += (_, _) => { if (_settings.ShowTaskbarOverlay) RepositionOnTaskbar(true); else if (Visible) Hide(); };
        _layoutTimer.Start();
        MouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            if (!_lunarHitRect.IsEmpty && _lunarHitRect.Contains(e.Location))
                _onOpenMiniLunar();
            else
                _onOpenMain();
        };
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Win32Api.WS_EX_TOOLWINDOW | Win32Api.WS_EX_TOPMOST | Win32Api.WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    public void ApplySettings()
    {
        _isLightTaskbar = _settings.TaskbarAutoTheme
            ? SettingsService.IsWindowsLightTaskbar()
            : ThemePalette.IsLightMode;

        Opacity = ThemePalette.IsLiquidGlass ? 0.92 : 1.0;
        if (IsHandleCreated)
            Win32Api.ApplyWindowBackdrop(Handle, dark: !ThemePalette.IsLightMode, liquidGlass: ThemePalette.IsLiquidGlass, transientOverlay: true);

        var oldMenu = ContextMenuStrip;
        ContextMenuStrip = BuildContextMenu();
        oldMenu?.Dispose();

        RepositionOnTaskbar();
        Invalidate();
    }

    public void ApplyThemeOnly()
    {
        _isLightTaskbar = _settings.TaskbarAutoTheme
            ? SettingsService.IsWindowsLightTaskbar()
            : ThemePalette.IsLightMode;
        Opacity = ThemePalette.IsLiquidGlass ? 0.92 : 1.0;
        if (IsHandleCreated)
            Win32Api.ApplyWindowBackdrop(Handle, dark: !ThemePalette.IsLightMode, liquidGlass: ThemePalette.IsLiquidGlass, transientOverlay: true);
        if (Visible) Invalidate();
    }

    public void UpdateSnapshot(HardwareSnapshot snap)
    {
        _snapshot = snap;

        if (!_settings.ShowTaskbarOverlay)
        {
            if (Visible) Hide();
            return;
        }

        var targetScreen = Win32Api.GetTargetScreen(_settings.TaskbarMonitorIndex);
        if (_settings.TaskbarHideInFullscreen && Win32Api.IsForegroundFullscreen(targetScreen))
        {
            if (Visible) Hide();
            return;
        }

        _isLightTaskbar = _settings.TaskbarAutoTheme
            ? SettingsService.IsWindowsLightTaskbar()
            : ThemePalette.IsLightMode;

        if (!RepositionOnTaskbar(allowShow: true))
            return;

        Invalidate();
    }

    private bool RepositionOnTaskbar(bool allowShow = false)
    {
        bool HideUnsafe() { if (Visible) Hide(); return false; }
        if (!OperatingSystem.IsWindows() || !_settings.ShowTaskbarOverlay) return HideUnsafe();
        if (!Win32Api.TryGetTaskbarRects(_settings.TaskbarMonitorIndex, out var tb, out var trayNotify, out var screen))
            return HideUnsafe();
        if (_settings.TaskbarHideInFullscreen && Win32Api.IsForegroundFullscreen(screen)) return HideUnsafe();
        bool isHorizontal = tb.Width >= tb.Height;
        // Vertical/auto-hidden taskbars and missing tray bounds are not provably safe.
        if (!isHorizontal || tb.Height < 20 || tb.Top >= screen.Bounds.Bottom - 6 || tb.Bottom <= screen.Bounds.Top + 6)
            return HideUnsafe();
        var bar = tb.ToRectangle();
        if (_occupancyTask is { IsCompleted: true })
        {
            _occupied = _occupancyTask.Status == TaskStatus.RanToCompletion ? _occupancyTask.Result : null;
            _observedBar = _requestedBar;
            _observedUtc = _requestedUtc;
            _occupancyTask = null;
        }
        if (_occupancyTask == null)
        {
            _requestedBar = bar;
            _requestedUtc = DateTime.UtcNow;
            _occupancyTask = Task.Run(() => TaskbarOccupancyReader.Read(bar));
        }
        if (_occupied == null || _observedBar != bar || DateTime.UtcNow - _observedUtc > TimeSpan.FromMilliseconds(1400))
            return HideUnsafe();
        int barHeight = Math.Clamp(tb.Height - 4, 24, 54);
        int barWidth = MeasureNeededWidth(barHeight);
        var blocked = _occupied.ToList();
        var tray = trayNotify.ToRectangle();
        if (tray.Width > 0 && tray.IntersectsWith(bar)) blocked.Add(tray);
        else return HideUnsafe();
        int rightBound = tray.Left;
        int requestedX = _settings.TaskbarAnchor switch
        {
            TaskbarAnchorMode.LeftSide => tb.Left + Math.Max(8,_settings.TaskbarOffsetX),
            TaskbarAnchorMode.CustomOffset => tb.Left + Math.Max(0,_settings.TaskbarOffsetX),
            _ => rightBound - barWidth - Math.Max(4,_settings.TaskbarOffsetX)
        };
        var placement = TaskbarGapSelector.Find(bar,blocked,barWidth,barHeight,requestedX,8);
        if (placement is not Rectangle position) return HideUnsafe();
        int x=position.X, y=position.Y;
        if (allowShow && !Visible) { Bounds=position; Show(); }
        if (Left != x || Top != y || Width != barWidth || Height != barHeight)
            Bounds = new Rectangle(x, y, barWidth, barHeight);

        if (IsHandleCreated && Visible)
        {
            Win32Api.SetWindowPos(
                Handle,
                Win32Api.HWND_TOPMOST,
                x, y, barWidth, barHeight,
                Win32Api.SWP_NOACTIVATE | Win32Api.SWP_SHOWWINDOW);
        }
        return true;
    }

    private int MeasureNeededWidth(int barHeight)
    {
        var tokens = FormattingHelper.BuildMetricTokens(_snapshot, _settings.TaskbarMetrics, _settings, compactLabels: true, lightTheme: _isLightTaskbar);
        using var g = CreateGraphics();
        using var labelFont = new Font("Segoe UI", Math.Max(7f, _settings.TaskbarFontSize - 0.8f), FontStyle.Regular);
        using var valFont = new Font("Segoe UI", _settings.TaskbarFontSize, FontStyle.Bold);

        bool twoRows = _settings.TaskbarTwoRows && tokens.Count >= 4 && barHeight >= 32;
        if (!twoRows)
        {
            float w = 14 + MeasureRow(g, tokens, labelFont, valFont);
            return Math.Clamp((int)Math.Ceiling(w), 90, 820);
        }
        else
        {
            int split = (int)Math.Ceiling(tokens.Count / 2.0);
            float row1 = MeasureRow(g, tokens.Take(split), labelFont, valFont);
            float row2 = MeasureRow(g, tokens.Skip(split), labelFont, valFont);
            return Math.Clamp((int)Math.Ceiling(Math.Max(row1, row2) + 16), 100, 680);
        }
    }

    private static float MeasureRow(Graphics g, IEnumerable<(string Label, string Value, Color ValueColor)> row, Font lf, Font vf)
    {
        float w = 0;
        foreach (var t in row)
        {
            float lw = string.IsNullOrEmpty(t.Label) ? 0 : g.MeasureString(t.Label, lf).Width;
            w += lw + g.MeasureString(t.Value, vf).Width + 8;
        }
        return w;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_settings == null || Width < 4 || Height < 4) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        bool light = ThemePalette.IsLiquidGlass ? ThemePalette.IsLiquidGlassLight : _isLightTaskbar;
        Color labelCol = light ? Color.FromArgb(56, 78, 108) : Color.FromArgb(168, 194, 224);

        if (ThemePalette.IsLiquidGlass)
        {
            ThemePalette.DrawGlassOverlaySurface(g, ClientRectangle, Math.Min(10, Height / 3), ThemePalette.IsLiquidGlassLight);
        }
        else
        {
            Color bg = _isLightTaskbar ? Color.FromArgb(238, 242, 247) : Color.FromArgb(24, 28, 38);
            Color borderCol = _isLightTaskbar ? Color.FromArgb(203, 213, 225) : Color.FromArgb(46, 56, 76);
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using var bgBrush = new SolidBrush(bg);
            using var borderPen = new Pen(borderCol, 1f);
            g.FillRectangle(bgBrush, ClientRectangle);
            g.DrawRectangle(borderPen, rect);
        }

        _lunarHitRect = RectangleF.Empty;
        var tokens = FormattingHelper.BuildMetricTokens(_snapshot, _settings.TaskbarMetrics, _settings, compactLabels: true, lightTheme: light);
        using var labelFont = new Font("Segoe UI", Math.Max(7f, _settings.TaskbarFontSize - 0.8f), FontStyle.Regular);
        using var valFont = new Font("Segoe UI", _settings.TaskbarFontSize, FontStyle.Bold);
        using var labelBrush = new SolidBrush(labelCol);

        bool twoRows = _settings.TaskbarTwoRows && tokens.Count >= 4 && Height >= 32;
        if (!twoRows)
        {
            DrawTokenRow(g, tokens, 8, 0, Height, labelFont, valFont, labelBrush);
        }
        else
        {
            int split = (int)Math.Ceiling(tokens.Count / 2.0);
            int halfH = Height / 2;
            DrawTokenRow(g, tokens.Take(split).ToList(), 8, 1, halfH, labelFont, valFont, labelBrush);
            DrawTokenRow(g, tokens.Skip(split).ToList(), 8, halfH, Height - halfH - 1, labelFont, valFont, labelBrush);
        }
    }

    private void DrawTokenRow(
        Graphics g,
        IReadOnlyList<(string Label, string Value, Color ValueColor)> row,
        float startX,
        float topY,
        float rowHeight,
        Font lf,
        Font vf,
        Brush labelBrush)
    {
        float x = startX;
        foreach (var t in row)
        {
            float tokenStart = x;
            if (!string.IsNullOrEmpty(t.Label))
            {
                var ls = g.MeasureString(t.Label, lf);
                float ly = topY + (rowHeight - ls.Height) / 2f;
                g.DrawString(t.Label, lf, labelBrush, x, ly);
                x += ls.Width - 2;
            }

            var vs = g.MeasureString(t.Value, vf);
            float vy = topY + (rowHeight - vs.Height) / 2f;
            using var vb = new SolidBrush(t.ValueColor);
            g.DrawString(t.Value, vf, vb, x, vy);
            x += vs.Width + 6;

            if (t.Label is "ÂL" or "LUN")
                _lunarHitRect = new RectangleF(tokenStart - 2, topY, (x - tokenStart) + 2, rowHeight);
        }
    }

    private ContextMenuStrip BuildContextMenu()
    {
        bool vi = _settings.IsVietnamese;
        var menu = new ContextMenuStrip();

        menu.Items.Add(vi ? "Mở SysPulse Monitor" : "Open SysPulse Monitor", null, (_, _) => _onOpenMain());
        menu.Items.Add(vi ? "Xem nhanh lịch âm" : "Quick Lunar Calendar", null, (_, _) => _onOpenMiniLunar());
        menu.Items.Add(new ToolStripSeparator());

        var rowsItem = new ToolStripMenuItem(vi ? "Hiển thị 2 dòng gọn" : "Compact 2-Row Mode") { Checked = _settings.TaskbarTwoRows };
        rowsItem.Click += (_, _) =>
        {
            _settings.TaskbarTwoRows = !_settings.TaskbarTwoRows;
            SettingsService.Save(_settings);
            _onSettingsChanged();
        };
        menu.Items.Add(rowsItem);

        var posRight = new ToolStripMenuItem(vi ? "Vị trí: Cạnh khay hệ thống (Phải)" : "Anchor: Near System Tray (Right)")
        {
            Checked = _settings.TaskbarAnchor == TaskbarAnchorMode.NearTrayRight
        };
        posRight.Click += (_, _) =>
        {
            _settings.TaskbarAnchor = TaskbarAnchorMode.NearTrayRight;
            SettingsService.Save(_settings);
            _onSettingsChanged();
        };
        menu.Items.Add(posRight);

        var posLeft = new ToolStripMenuItem(vi ? "Vị trí: bên trái thanh tác vụ (Windows 11)" : "Anchor: Left Side (Win 11)")
        {
            Checked = _settings.TaskbarAnchor == TaskbarAnchorMode.LeftSide
        };
        posLeft.Click += (_, _) =>
        {
            _settings.TaskbarAnchor = TaskbarAnchorMode.LeftSide;
            SettingsService.Save(_settings);
            _onSettingsChanged();
        };
        menu.Items.Add(posLeft);

        menu.Items.Add(new ToolStripSeparator());

        var hideItem = new ToolStripMenuItem(vi ? "Ẩn thông số thanh tác vụ (Ctrl+Alt+T)" : "Hide taskbar overlay (Ctrl+Alt+T)");
        hideItem.Click += (_, _) =>
        {
            _settings.ShowTaskbarOverlay = false;
            SettingsService.Save(_settings);
            _onSettingsChanged();
        };
        menu.Items.Add(hideItem);

        return menu;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _layoutTimer.Stop();
            _layoutTimer.Dispose();
            ContextMenuStrip?.Dispose();
            ContextMenuStrip = null;
        }
        base.Dispose(disposing);
    }
}
