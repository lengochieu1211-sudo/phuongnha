using System.Drawing.Drawing2D;
using SysPulseMonitor.Models;
using SysPulseMonitor.Native;
using SysPulseMonitor.Services;

namespace SysPulseMonitor.UI;

internal sealed class FloatingOverlayForm : Form
{
    private readonly AppSettings _settings;
    private readonly Action _onOpenMain;
    private readonly Action _onOpenMiniLunar;
    private readonly Action _onSettingsChanged;
    private HardwareSnapshot _snapshot = new();
    private bool _isDragging;
    private Point _dragStartMouse;
    private Point _dragStartForm;

    public FloatingOverlayForm(AppSettings settings, Action onOpenMain, Action onOpenMiniLunar, Action onSettingsChanged)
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
        BackColor = ThemePalette.BgSidebar;
        Location = new Point(_settings.FloatingX, _settings.FloatingY);
        Size = new Size(340, 34);
        ContextMenuStrip = BuildContextMenu();

        MouseDown += OnOverlayMouseDown;
        MouseMove += OnOverlayMouseMove;
        MouseUp += OnOverlayMouseUp;
        DoubleClick += (_, _) => _onOpenMain();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Win32Api.WS_EX_TOOLWINDOW | Win32Api.WS_EX_TOPMOST;
            if (_settings?.FloatingClickThrough == true)
                cp.ExStyle |= Win32Api.WS_EX_TRANSPARENT | Win32Api.WS_EX_LAYERED;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    public void ApplySettings()
    {
        double baseOpacity = Math.Clamp(_settings.FloatingOpacity, 0.30, 1.0);
        Opacity = ThemePalette.IsLiquidGlass ? Math.Min(baseOpacity, 0.90) : baseOpacity;
        BackColor = ThemePalette.IsLiquidGlass
            ? (ThemePalette.IsLiquidGlassLight ? Color.FromArgb(238, 247, 255) : Color.FromArgb(14, 24, 46))
            : ThemePalette.IsLightMode
                ? Color.FromArgb(248, 250, 252)
                : FormattingHelper.ParseHexColor(_settings.FloatingBgHex, ThemePalette.BgSidebar);

        if (IsHandleCreated)
        {
            Win32Api.SetClickThrough(Handle, _settings.FloatingClickThrough);
            Win32Api.ApplyWindowBackdrop(Handle, dark: !ThemePalette.IsLightMode, liquidGlass: ThemePalette.IsLiquidGlass, transientOverlay: true);
        }

        var oldMenu = ContextMenuStrip;
        ContextMenuStrip = BuildContextMenu();
        oldMenu?.Dispose();

        RecalculateSize();
        EnsureOnScreen();
        Invalidate();
    }

    public void ApplyThemeOnly()
    {
        double baseOpacity = Math.Clamp(_settings.FloatingOpacity, 0.30, 1.0);
        Opacity = ThemePalette.IsLiquidGlass ? Math.Min(baseOpacity, 0.90) : baseOpacity;
        BackColor = ThemePalette.IsLiquidGlass
            ? (ThemePalette.IsLiquidGlassLight ? Color.FromArgb(238, 247, 255) : Color.FromArgb(14, 24, 46))
            : ThemePalette.IsLightMode
                ? Color.FromArgb(248, 250, 252)
                : FormattingHelper.ParseHexColor(_settings.FloatingBgHex, ThemePalette.BgSidebar);
        if (IsHandleCreated)
            Win32Api.ApplyWindowBackdrop(Handle, dark: !ThemePalette.IsLightMode, liquidGlass: ThemePalette.IsLiquidGlass, transientOverlay: true);
        if (Visible) Invalidate();
    }

    public void UpdateSnapshot(HardwareSnapshot snap, bool suppressForMain = false)
    {
        _snapshot = snap;

        if (!_settings.ShowFloatingOverlay || suppressForMain)
        {
            if (Visible) Hide();
            return;
        }

        if (_settings.FloatingHideInFullscreen && Win32Api.IsForegroundFullscreen(Screen.FromControl(this)))
        {
            if (Visible) Hide();
            return;
        }

        if (!Visible)
        {
            Show();
            ApplySettings();
        }

        RecalculateSize();
        EnsureOnScreen();
        Invalidate();
    }

    private void RecalculateSize()
    {
        bool light = ThemePalette.IsLightMode;
        var tokens = FormattingHelper.BuildMetricTokens(_snapshot, _settings.FloatingMetrics, _settings, compactLabels: _settings.FloatingLayout == OverlayLayoutMode.HorizontalBar, lightTheme: light);
        using var g = CreateGraphics();
        using var labelFont = new Font("Segoe UI", Math.Max(7.5f, _settings.FloatingFontSize - 1f), FontStyle.Regular);
        using var valueFont = new Font("Segoe UI", _settings.FloatingFontSize, FontStyle.Bold);

        if (_settings.FloatingLayout == OverlayLayoutMode.HorizontalBar)
        {
            float totalW = 16;
            float maxH = 0;
            foreach (var t in tokens)
            {
                float lw = string.IsNullOrEmpty(t.Label) ? 0 : g.MeasureString(t.Label, labelFont).Width;
                var vs = g.MeasureString(t.Value, valueFont);
                totalW += lw + vs.Width + 13;
                maxH = Math.Max(maxH, vs.Height);
            }
            int w = Math.Clamp((int)Math.Ceiling(totalW), 110, 1400);
            int h = Math.Clamp((int)Math.Ceiling(maxH + 12), 28, 60);
            if (Width != w || Height != h)
                Size = new Size(w, h);
        }
        else
        {
            float maxRowW = 160;
            float rowH = g.MeasureString("Ag", valueFont).Height + 6;
            foreach (var t in tokens)
            {
                float lw = string.IsNullOrEmpty(t.Label) ? 0 : g.MeasureString(t.Label, labelFont).Width;
                var vs = g.MeasureString(t.Value, valueFont);
                maxRowW = Math.Max(maxRowW, lw + vs.Width + 36);
            }
            int w = Math.Clamp((int)Math.Ceiling(maxRowW), 170, 380);
            int h = Math.Clamp((int)Math.Ceiling(26 + tokens.Count * rowH + 10), 64, 740);
            if (Width != w || Height != h)
                Size = new Size(w, h);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_settings == null || Width < 4 || Height < 4) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        bool light = ThemePalette.IsLightMode;
        Color textCol = light
            ? Color.FromArgb(12, 24, 44)
            : FormattingHelper.ParseHexColor(_settings.FloatingTextHex, ThemePalette.TextPrimary);
        Color labelCol = Color.FromArgb(180, textCol.R, textCol.G, textCol.B);

        if (ThemePalette.IsLiquidGlass)
        {
            int radius = _settings.FloatingLayout == OverlayLayoutMode.HorizontalBar ? Math.Min(14, Height / 2) : 14;
            ThemePalette.DrawGlassOverlaySurface(g, ClientRectangle, radius, ThemePalette.IsLiquidGlassLight);
        }
        else
        {
            Color bg = light
                ? Color.FromArgb(248, 250, 252)
                : FormattingHelper.ParseHexColor(_settings.FloatingBgHex, ThemePalette.BgSidebar);
            Color borderCol = light ? Color.FromArgb(160, 2, 132, 199) : Color.FromArgb(95, 56, 189, 248);

            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using var bgBrush = new SolidBrush(bg);
            using var borderPen = new Pen(borderCol, 1.2f);
            g.FillRectangle(bgBrush, ClientRectangle);
            g.DrawRectangle(borderPen, rect);
        }

        var tokens = FormattingHelper.BuildMetricTokens(_snapshot, _settings.FloatingMetrics, _settings, compactLabels: _settings.FloatingLayout == OverlayLayoutMode.HorizontalBar, lightTheme: light);
        using var labelFont = new Font("Segoe UI", Math.Max(7.5f, _settings.FloatingFontSize - 1f), FontStyle.Regular);
        using var valueFont = new Font("Segoe UI", _settings.FloatingFontSize, FontStyle.Bold);
        using var labelBrush = new SolidBrush(labelCol);

        if (_settings.FloatingLayout == OverlayLayoutMode.HorizontalBar)
        {
            float x = 10;
            for (int i = 0; i < tokens.Count; i++)
            {
                var t = tokens[i];
                if (!string.IsNullOrEmpty(t.Label))
                {
                    var ls = g.MeasureString(t.Label, labelFont);
                    float ly = (Height - ls.Height) / 2f;
                    g.DrawString(t.Label, labelFont, labelBrush, x, ly);
                    x += ls.Width - 1;
                }

                var vs = g.MeasureString(t.Value, valueFont);
                float vy = (Height - vs.Height) / 2f;
                using var vb = new SolidBrush(t.ValueColor);
                g.DrawString(t.Value, valueFont, vb, x, vy);
                x += vs.Width + 6;

                if (i < tokens.Count - 1)
                {
                    using var sepPen = new Pen(Color.FromArgb(55, 148, 163, 184), 1f);
                    g.DrawLine(sepPen, x, 7, x, Height - 7);
                    x += 6;
                }
            }
        }
        else
        {
            using var hdrFont = new Font("Segoe UI", 8f, FontStyle.Bold);
            using var hdrBrush = new SolidBrush(ThemePalette.AccentCyan);
            g.DrawString("SysPulse", hdrFont, hdrBrush, 10, 5);

            using var linePen = new Pen(Color.FromArgb(55, 148, 163, 184), 1f);
            g.DrawLine(linePen, 8, 22, Width - 8, 22);

            float rowH = g.MeasureString("Ag", valueFont).Height + 6;
            float y = 26;
            foreach (var t in tokens)
            {
                var vs = g.MeasureString(t.Value, valueFont);
                string lbl = string.IsNullOrEmpty(t.Label) ? (_settings.IsVietnamese ? "Giờ" : "Time") : t.Label;
                g.DrawString(lbl, labelFont, labelBrush, 10, y + 1);
                using var vb = new SolidBrush(t.ValueColor);
                g.DrawString(t.Value, valueFont, vb, Width - vs.Width - 10, y);
                y += rowH;
            }
        }
    }

    private void OnOverlayMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && !_settings.FloatingLockPosition)
        {
            _isDragging = true;
            _dragStartMouse = Cursor.Position;
            _dragStartForm = Location;
        }
    }

    private void OnOverlayMouseMove(object? sender, MouseEventArgs e)
    {
        if (!_isDragging) return;
        Point cur = Cursor.Position;
        int nx = _dragStartForm.X + (cur.X - _dragStartMouse.X);
        int ny = _dragStartForm.Y + (cur.Y - _dragStartMouse.Y);

        var wa = Screen.FromPoint(cur).WorkingArea;
        if (Math.Abs(nx - wa.Left) < 12) nx = wa.Left;
        if (Math.Abs((nx + Width) - wa.Right) < 12) nx = wa.Right - Width;
        if (Math.Abs(ny - wa.Top) < 12) ny = wa.Top;
        if (Math.Abs((ny + Height) - wa.Bottom) < 12) ny = wa.Bottom - Height;

        Location = new Point(nx, ny);
    }

    private void OnOverlayMouseUp(object? sender, MouseEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        EnsureOnScreen();
        _settings.FloatingX = Location.X;
        _settings.FloatingY = Location.Y;
        SettingsService.Save(_settings);
    }

    private void EnsureOnScreen()
    {
        if (_isDragging) return;
        var rect = new Rectangle(Location, Size);
        var screen = Screen.AllScreens.FirstOrDefault(x => x.WorkingArea.Contains(rect))
            ?? Screen.AllScreens.OrderByDescending(x => {
                var overlap = Rectangle.Intersect(x.WorkingArea, rect);
                return (long)overlap.Width * overlap.Height;
            }).FirstOrDefault(x => x.WorkingArea.IntersectsWith(rect))
            ?? Win32Api.GetTargetScreen(_settings.TaskbarMonitorIndex);
        var wa = screen.WorkingArea;
        var safe = new Point(Math.Clamp(Left, wa.Left, Math.Max(wa.Left, wa.Right - Width)),
                             Math.Clamp(Top, wa.Top, Math.Max(wa.Top, wa.Bottom - Height)));
        if (safe != Location)
        {
            Location = safe;
            _settings.FloatingX = safe.X;
            _settings.FloatingY = safe.Y;
            SettingsService.SaveAsync(_settings);
        }
    }

    private ContextMenuStrip BuildContextMenu()
    {
        bool vi = _settings.IsVietnamese;
        var menu = new ContextMenuStrip();

        menu.Items.Add(vi ? "Mở bảng điều khiển chính" : "Open Main Dashboard", null, (_, _) => _onOpenMain());
        menu.Items.Add(vi ? "Xem nhanh Lịch Âm" : "Quick Lunar Calendar", null, (_, _) => _onOpenMiniLunar());
        menu.Items.Add(new ToolStripSeparator());

        var layoutItem = new ToolStripMenuItem(
            _settings.FloatingLayout == OverlayLayoutMode.HorizontalBar
                ? (vi ? "Chuyển sang dạng dọc (Thẻ)" : "Switch to Vertical Card")
                : (vi ? "Chuyển sang dạng ngang (Thanh)" : "Switch to Horizontal Bar"));
        layoutItem.Click += (_, _) =>
        {
            _settings.FloatingLayout = _settings.FloatingLayout == OverlayLayoutMode.HorizontalBar
                ? OverlayLayoutMode.VerticalCard
                : OverlayLayoutMode.HorizontalBar;
            SettingsService.Save(_settings);
            _onSettingsChanged();
        };
        menu.Items.Add(layoutItem);

        var lockItem = new ToolStripMenuItem(vi ? "Khóa vị trí" : "Lock Position") { Checked = _settings.FloatingLockPosition };
        lockItem.Click += (_, _) =>
        {
            _settings.FloatingLockPosition = !_settings.FloatingLockPosition;
            SettingsService.Save(_settings);
            _onSettingsChanged();
        };
        menu.Items.Add(lockItem);

        var clickThroughItem = new ToolStripMenuItem(vi ? "Xuyên chuột (Ctrl+Alt+X)" : "Click-through (Ctrl+Alt+X)") { Checked = _settings.FloatingClickThrough };
        clickThroughItem.Click += (_, _) =>
        {
            _settings.FloatingClickThrough = !_settings.FloatingClickThrough;
            SettingsService.Save(_settings);
            _onSettingsChanged();
        };
        menu.Items.Add(clickThroughItem);

        menu.Items.Add(new ToolStripSeparator());

        var hideItem = new ToolStripMenuItem(vi ? "Ẩn cửa sổ nổi (Ctrl+Alt+F)" : "Hide Floating Overlay (Ctrl+Alt+F)");
        hideItem.Click += (_, _) =>
        {
            _settings.ShowFloatingOverlay = false;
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
            ContextMenuStrip?.Dispose();
            ContextMenuStrip = null;
        }
        base.Dispose(disposing);
    }
}
