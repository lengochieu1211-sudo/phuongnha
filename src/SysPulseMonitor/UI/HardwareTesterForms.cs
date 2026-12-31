using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Media;
using SysPulseMonitor.Native;
using SysPulseMonitor.Services;

namespace SysPulseMonitor.UI;

// =========================================================================
// 1. FULL-SCREEN DEAD PIXEL / BACKLIGHT BLEED TESTER
// =========================================================================
internal sealed class DeadPixelTestForm : Form
{
    private readonly bool _vi;
    private int _modeIndex;
    private bool _showHint = true;

    private static readonly (string NameVi, string NameEn, Color? SolidColor)[] Modes =
    {
        ("Đỏ thuần (Red) — Soi điểm chết xanh/đen", "Pure Red — Check dead/stuck subpixels", Color.FromArgb(255, 0, 0)),
        ("Xanh lá (Green) — Soi điểm chết", "Pure Green — Check dead/stuck subpixels", Color.FromArgb(0, 255, 0)),
        ("Xanh dương (Blue) — Soi điểm chết", "Pure Blue — Check dead/stuck subpixels", Color.FromArgb(0, 0, 255)),
        ("Trắng thuần (White) — Soi đốm ố / bụi", "Pure White — Check dead pixels & tint", Color.FromArgb(255, 255, 255)),
        ("Đen thuần (Black) — Soi hở sáng / điểm sáng", "Pure Black — Check backlight bleed & hot pixels", Color.FromArgb(0, 0, 0)),
        ("Xám 50% (Gray) — Kiểm tra độ đều màu", "50% Gray — Check panel uniformity / banding", Color.FromArgb(128, 128, 128)),
        ("Dải màu Gradient — Kiểm tra banding 8-bit/10-bit", "Color Gradient — Check color banding", null),
        ("Lưới căn chỉnh — Kiểm tra độ sắc nét", "Alignment Grid — Check sharpness & geometry", null),
    };

    public DeadPixelTestForm(bool vi)
    {
        _vi = vi;
        FormBorderStyle = FormBorderStyle.None;
        WindowState = FormWindowState.Maximized;
        TopMost = true;
        DoubleBuffered = true;
        KeyPreview = true;
        Cursor = Cursors.Hand;

        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) Close();
            else if (e.KeyCode is Keys.Space or Keys.Right or Keys.Enter) NextMode();
            else if (e.KeyCode == Keys.Left) PrevMode();
            else if (e.KeyCode == Keys.H) { _showHint = !_showHint; Invalidate(); }
        };
        MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) NextMode();
            else if (e.Button == MouseButtons.Right) Close();
        };
    }

    private void NextMode()
    {
        _modeIndex = (_modeIndex + 1) % Modes.Length;
        Invalidate();
    }

    private void PrevMode()
    {
        _modeIndex = (_modeIndex - 1 + Modes.Length) % Modes.Length;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var mode = Modes[_modeIndex];

        if (mode.SolidColor.HasValue)
        {
            g.Clear(mode.SolidColor.Value);
        }
        else if (_modeIndex == 6)
        {
            if (ClientRectangle.Width > 0 && ClientRectangle.Height > 0)
            {
                using var lgb = new LinearGradientBrush(ClientRectangle, Color.Black, Color.White, LinearGradientMode.Horizontal);
                var cb = new ColorBlend(6)
                {
                    Colors = new[] { Color.Black, Color.Red, Color.Yellow, Color.Lime, Color.Cyan, Color.White },
                    Positions = new[] { 0f, 0.2f, 0.4f, 0.6f, 0.8f, 1f }
                };
                lgb.InterpolationColors = cb;
                g.FillRectangle(lgb, ClientRectangle);
            }
        }
        else
        {
            g.Clear(Color.FromArgb(18, 18, 18));
            using var pen = new Pen(Color.FromArgb(75, 255, 255, 255), 1f);
            for (int x = 0; x < Width; x += 48) g.DrawLine(pen, x, 0, x, Height);
            for (int y = 0; y < Height; y += 48) g.DrawLine(pen, 0, y, Width, y);
            using var accent = new Pen(Color.Cyan, 2f);
            g.DrawRectangle(accent, 1, 1, Width - 3, Height - 3);
        }

        if (_showHint)
        {
            string title = _vi ? mode.NameVi : mode.NameEn;
            string hint = _vi
                ? $"[{_modeIndex + 1}/{Modes.Length}] {title}   •   Click / Space: Màu tiếp   •   H: Ẩn/Hiện chữ   •   ESC / Chuột phải: Thoát"
                : $"[{_modeIndex + 1}/{Modes.Length}] {title}   •   Click / Space: Next   •   H: Toggle hint   •   ESC / Right-Click: Exit";

            using var f = new Font("Segoe UI", 10f, FontStyle.Bold);
            var sz = g.MeasureString(hint, f);
            int pw = (int)sz.Width + 28;
            int ph = (int)sz.Height + 16;
            var pill = new Rectangle((Width - pw) / 2, 24, pw, ph);
            using var bg = new SolidBrush(Color.FromArgb(190, 12, 18, 32));
            using var bd = new Pen(Color.FromArgb(160, 56, 189, 248), 1.2f);
            using var tb = new SolidBrush(Color.White);
            using var path = ThemePalette.CreateRoundedRect(pill, 8);
            g.FillPath(bg, path);
            g.DrawPath(bd, path);
            g.DrawString(hint, f, tb, pill.X + 14, pill.Y + 8);
        }
    }
}

// =========================================================================
// 2. VISUAL KEYBOARD MATRIX & CHATTER TESTER
// =========================================================================
internal sealed class KeyboardTestForm : Form
{
    private sealed record KeyDef(Keys Key, string Label, float WidthUnits = 1f);

    private readonly bool _vi;
    private readonly HashSet<Keys> _pressedNow = new();
    private readonly HashSet<Keys> _testedKeys = new();
    private readonly Dictionary<Keys, long> _lastKeyUpTicks = new();
    private readonly Panel _canvas;
    private readonly Label _lblStatus;
    private int _totalPresses;
    private int _chatterWarnings;
    private string _lastKeyInfo = "--";

    private static readonly KeyDef[][] Rows =
    {
        new[]
        {
            new KeyDef(Keys.Escape, "Esc", 1.2f), new KeyDef(Keys.F1, "F1"), new KeyDef(Keys.F2, "F2"), new KeyDef(Keys.F3, "F3"), new KeyDef(Keys.F4, "F4"),
            new KeyDef(Keys.F5, "F5"), new KeyDef(Keys.F6, "F6"), new KeyDef(Keys.F7, "F7"), new KeyDef(Keys.F8, "F8"),
            new KeyDef(Keys.F9, "F9"), new KeyDef(Keys.F10, "F10"), new KeyDef(Keys.F11, "F11"), new KeyDef(Keys.F12, "F12"),
            new KeyDef(Keys.Delete, "Del", 1.3f)
        },
        new[]
        {
            new KeyDef(Keys.Oemtilde, "`"), new KeyDef(Keys.D1, "1"), new KeyDef(Keys.D2, "2"), new KeyDef(Keys.D3, "3"), new KeyDef(Keys.D4, "4"),
            new KeyDef(Keys.D5, "5"), new KeyDef(Keys.D6, "6"), new KeyDef(Keys.D7, "7"), new KeyDef(Keys.D8, "8"), new KeyDef(Keys.D9, "9"),
            new KeyDef(Keys.D0, "0"), new KeyDef(Keys.OemMinus, "-"), new KeyDef(Keys.Oemplus, "="), new KeyDef(Keys.Back, "Backspace", 2.0f)
        },
        new[]
        {
            new KeyDef(Keys.Tab, "Tab", 1.5f), new KeyDef(Keys.Q, "Q"), new KeyDef(Keys.W, "W"), new KeyDef(Keys.E, "E"), new KeyDef(Keys.R, "R"),
            new KeyDef(Keys.T, "T"), new KeyDef(Keys.Y, "Y"), new KeyDef(Keys.U, "U"), new KeyDef(Keys.I, "I"), new KeyDef(Keys.O, "O"),
            new KeyDef(Keys.P, "P"), new KeyDef(Keys.OemOpenBrackets, "["), new KeyDef(Keys.OemCloseBrackets, "]"), new KeyDef(Keys.OemPipe, "\\", 1.5f)
        },
        new[]
        {
            new KeyDef(Keys.Capital, "Caps", 1.8f), new KeyDef(Keys.A, "A"), new KeyDef(Keys.S, "S"), new KeyDef(Keys.D, "D"), new KeyDef(Keys.F, "F"),
            new KeyDef(Keys.G, "G"), new KeyDef(Keys.H, "H"), new KeyDef(Keys.J, "J"), new KeyDef(Keys.K, "K"), new KeyDef(Keys.L, "L"),
            new KeyDef(Keys.OemSemicolon, ";"), new KeyDef(Keys.OemQuotes, "'"), new KeyDef(Keys.Enter, "Enter", 2.2f)
        },
        new[]
        {
            new KeyDef(Keys.ShiftKey, "Shift", 2.3f), new KeyDef(Keys.Z, "Z"), new KeyDef(Keys.X, "X"), new KeyDef(Keys.C, "C"), new KeyDef(Keys.V, "V"),
            new KeyDef(Keys.B, "B"), new KeyDef(Keys.N, "N"), new KeyDef(Keys.M, "M"), new KeyDef(Keys.Oemcomma, ","), new KeyDef(Keys.OemPeriod, "."),
            new KeyDef(Keys.OemQuestion, "/"), new KeyDef(Keys.Up, "▲", 1.2f), new KeyDef(Keys.RShiftKey, "Shift", 1.5f)
        },
        new[]
        {
            new KeyDef(Keys.ControlKey, "Ctrl", 1.4f), new KeyDef(Keys.LWin, "Win", 1.2f), new KeyDef(Keys.Menu, "Alt", 1.3f),
            new KeyDef(Keys.Space, "Space", 5.6f), new KeyDef(Keys.Apps, "Menu", 1.2f),
            new KeyDef(Keys.Left, "◀", 1.1f), new KeyDef(Keys.Down, "▼", 1.1f), new KeyDef(Keys.Right, "▶", 1.1f)
        }
    };

    public KeyboardTestForm(bool vi)
    {
        _vi = vi;
        Text = vi ? "Kiểm tra Bàn phím (Keyboard & Chatter Test)" : "Keyboard Matrix & Chatter Tester";
        Icon = ThemePalette.LoadAppIcon();
        BackColor = ThemePalette.BgWindow;
        ForeColor = ThemePalette.TextPrimary;
        Size = new Size(920, 480);
        MinimumSize = new Size(780, 420);
        StartPosition = FormStartPosition.CenterParent;
        KeyPreview = true;
        DoubleBuffered = true;

        _canvas = new BufferedPanel { Dock = DockStyle.Fill, BackColor = ThemePalette.BgWindow };
        _canvas.Paint += OnCanvasPaint;

        var topBar = new Panel { Dock = DockStyle.Top, Height = 56, BackColor = ThemePalette.BgHeader, Padding = new Padding(16, 10, 16, 10) };
        _lblStatus = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            ForeColor = ThemePalette.TextPrimary
        };
        var btnReset = new Button
        {
            Text = vi ? "Đặt lại" : "Reset",
            Dock = DockStyle.Right,
            Width = 96,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            TabStop = false,
            Cursor = Cursors.Hand
        };
        ThemePalette.StyleNeutralButton(btnReset);
        btnReset.Click += (_, _) =>
        {
            _pressedNow.Clear();
            _testedKeys.Clear();
            _lastKeyUpTicks.Clear();
            _totalPresses = 0;
            _chatterWarnings = 0;
            _lastKeyInfo = "--";
            UpdateStatus();
            _canvas.Invalidate();
        };

        topBar.Controls.Add(_lblStatus);
        topBar.Controls.Add(btnReset);

        Controls.Add(_canvas);
        Controls.Add(topBar);
        RoundedChrome.AttachTree(this);
        UpdateStatus();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Win32Api.ApplyTitleBarTheme(Handle, dark: !ThemePalette.IsLightMode, rounded: true);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        Keys key = keyData & Keys.KeyCode;
        RegisterKeyDown(key);
        return true; // Capture Tab, Arrows, Alt, etc. so focus never leaves the tester
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        RegisterKeyDown(e.KeyCode);
        e.Handled = true;
        e.SuppressKeyPress = true;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        _pressedNow.Remove(e.KeyCode);
        _lastKeyUpTicks[e.KeyCode] = Stopwatch.GetTimestamp();
        _canvas.Invalidate();
        e.Handled = true;
    }

    private void RegisterKeyDown(Keys key)
    {
        if (!_pressedNow.Contains(key))
        {
            _totalPresses++;
            if (_lastKeyUpTicks.TryGetValue(key, out long prevTicks))
            {
                double deltaMs = (Stopwatch.GetTimestamp() - prevTicks) * 1000.0 / Stopwatch.Frequency;
                if (deltaMs < 25.0) _chatterWarnings++;
            }
        }
        _pressedNow.Add(key);
        _testedKeys.Add(key);
        _lastKeyInfo = $"{key} (0x{(int)key:X2})";
        UpdateStatus();
        _canvas.Invalidate();
    }

    private void UpdateStatus()
    {
        _lblStatus.Text = _vi
            ? $"Phím vừa bấm: {_lastKeyInfo}   •   Đã test: {_testedKeys.Count} phím   •   Tổng lần bấm: {_totalPresses}   •   Cảnh báo lặp phím (<25ms): {_chatterWarnings}"
            : $"Last key: {_lastKeyInfo}   •   Tested: {_testedKeys.Count} keys   •   Presses: {_totalPresses}   •   Chatter alerts (<25ms): {_chatterWarnings}";
    }

    private void OnCanvasPaint(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(ThemePalette.BgWindow);

        int padX = 20, padY = 18, gap = 6;
        int availW = _canvas.Width - padX * 2;
        int availH = _canvas.Height - padY * 2 - 28;
        int rowH = Math.Max(38, (availH - gap * (Rows.Length - 1)) / Rows.Length);

        using var keyFont = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

        for (int r = 0; r < Rows.Length; r++)
        {
            var row = Rows[r];
            float totalUnits = row.Sum(k => k.WidthUnits);
            float unitW = (availW - gap * (row.Length - 1)) / totalUnits;
            float x = padX;
            int y = padY + r * (rowH + gap);

            foreach (var k in row)
            {
                int w = (int)Math.Round(k.WidthUnits * unitW);
                var rect = new Rectangle((int)Math.Round(x), y, Math.Max(24, w), rowH);

                bool isDown = _pressedNow.Contains(k.Key);
                bool isTested = _testedKeys.Contains(k.Key);
                Color bg = isDown
                    ? ThemePalette.AccentCyan
                    : isTested
                        ? ThemePalette.AccentSuccessBg
                        : ThemePalette.BgCard;
                Color border = isDown ? Color.White : isTested ? ThemePalette.AccentEmerald : ThemePalette.BorderSubtle;
                Color fg = (isDown || isTested) ? Color.White : ThemePalette.TextPrimary;

                using var path = ThemePalette.CreateRoundedRect(rect, 7);
                using var bgBrush = new SolidBrush(bg);
                using var bdPen = new Pen(border, isDown ? 2f : 1f);
                using var fgBrush = new SolidBrush(fg);
                g.FillPath(bgBrush, path);
                g.DrawPath(bdPen, path);
                g.DrawString(k.Label, keyFont, fgBrush, rect, sf);

                x += w + gap;
            }
        }

        string legend = _vi
            ? "Màu xanh lam: Đang nhấn giữ   •   Màu xanh ngọc: Phím hoạt động tốt   •   Màu xám: Chưa kiểm tra"
            : "Cyan: Currently pressed   •   Emerald: Verified working   •   Neutral: Not yet pressed";
        using var lf = new Font("Segoe UI", 8.5f);
        using var lb = new SolidBrush(ThemePalette.TextSecondary);
        g.DrawString(legend, lf, lb, padX, _canvas.Height - 24);
    }

    private sealed class BufferedPanel : Panel
    {
        public BufferedPanel() => DoubleBuffered = true;
    }
}

// =========================================================================
// 3. MOUSE BUTTONS, DOUBLE-CLICK FAULT & POLLING RATE (HZ) TESTER
// =========================================================================
internal sealed class MouseTestForm : Form
{
    private readonly bool _vi;
    private readonly Queue<long> _moveTimestamps = new();
    private readonly Dictionary<MouseButtons, int> _clickCounts = new();
    private readonly Dictionary<MouseButtons, long> _lastClickTicks = new();
    private readonly HashSet<MouseButtons> _downButtons = new();
    private int _scrollUp, _scrollDown, _doubleClickFaults;
    private int _currentHz, _peakHz;

    public MouseTestForm(bool vi)
    {
        _vi = vi;
        Text = vi ? "Kiểm tra Chuột & Tần số Polling Rate (Hz) — Nhấn R để đặt lại" : "Mouse Buttons, Double-Click & Polling Rate (Hz) — Press R to Reset";
        Icon = ThemePalette.LoadAppIcon();
        BackColor = ThemePalette.BgWindow;
        ForeColor = ThemePalette.TextPrimary;
        Size = new Size(680, 440);
        MinimumSize = new Size(600, 380);
        StartPosition = FormStartPosition.CenterParent;
        DoubleBuffered = true;
        KeyPreview = true;

        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.R)
            {
                _moveTimestamps.Clear();
                _clickCounts.Clear();
                _lastClickTicks.Clear();
                _downButtons.Clear();
                _scrollUp = _scrollDown = _doubleClickFaults = _currentHz = _peakHz = 0;
                Invalidate();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                Close();
            }
        };

        MouseMove += (_, _) =>
        {
            long now = Stopwatch.GetTimestamp();
            _moveTimestamps.Enqueue(now);
            long window = Stopwatch.Frequency / 2; // 500ms sliding window
            while (_moveTimestamps.Count > 0 && now - _moveTimestamps.Peek() > window)
                _moveTimestamps.Dequeue();
            _currentHz = _moveTimestamps.Count * 2;
            if (_currentHz > _peakHz) _peakHz = _currentHz;
            Invalidate();
        };

        MouseDown += (_, e) =>
        {
            _downButtons.Add(e.Button);
            _clickCounts[e.Button] = _clickCounts.GetValueOrDefault(e.Button) + 1;
            long now = Stopwatch.GetTimestamp();
            if (_lastClickTicks.TryGetValue(e.Button, out long prev))
            {
                double dtMs = (now - prev) * 1000.0 / Stopwatch.Frequency;
                if (dtMs > 1.0 && dtMs < 75.0) _doubleClickFaults++;
            }
            _lastClickTicks[e.Button] = now;
            Invalidate();
        };

        MouseUp += (_, e) =>
        {
            _downButtons.Remove(e.Button);
            Invalidate();
        };

        MouseWheel += (_, e) =>
        {
            if (e.Delta > 0) _scrollUp++;
            else if (e.Delta < 0) _scrollDown++;
            Invalidate();
        };
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Win32Api.ApplyTitleBarTheme(Handle, dark: !ThemePalette.IsLightMode, rounded: true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(ThemePalette.BgWindow);

        using var hdrFont = new Font("Segoe UI", 12f, FontStyle.Bold);
        using var bigFont = new Font("Segoe UI", 24f, FontStyle.Bold);
        using var regFont = new Font("Segoe UI", 9.5f);
        using var boldFont = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        using var pBrush = new SolidBrush(ThemePalette.TextPrimary);
        using var sBrush = new SolidBrush(ThemePalette.TextSecondary);
        using var cBrush = new SolidBrush(ThemePalette.AccentCyan);
        using var eBrush = new SolidBrush(ThemePalette.AccentEmerald);
        using var rBrush = new SolidBrush(_doubleClickFaults > 0 ? ThemePalette.AccentRose : ThemePalette.AccentEmerald);

        string tip = _vi
            ? "Di chuyển chuột nhanh trong cửa sổ này để đo Hz; bấm các nút Trái/Phải/Giữa/Bên hông & cuộn con lăn."
            : "Move mouse rapidly inside this window to measure Hz; click Left/Right/Middle/Side buttons & scroll.";
        g.DrawString(tip, regFont, sBrush, 20, 16);

        // Visual Mouse Silhouette (Left)
        var body = new Rectangle(36, 62, 200, 290);
        using (var bp = ThemePalette.CreateRoundedRect(body, 64))
        using (var bg = new SolidBrush(ThemePalette.BgCard))
        using (var pen = new Pen(ThemePalette.BorderSubtle, 2f))
        {
            g.FillPath(bg, bp);
            g.DrawPath(pen, bp);
        }

        DrawMouseZone(g, new Rectangle(46, 74, 84, 110), MouseButtons.Left, _vi ? "Trái" : "Left");
        DrawMouseZone(g, new Rectangle(142, 74, 84, 110), MouseButtons.Right, _vi ? "Phải" : "Right");
        DrawMouseZone(g, new Rectangle(121, 92, 30, 68), MouseButtons.Middle, "M");
        DrawMouseZone(g, new Rectangle(24, 195, 22, 42), MouseButtons.XButton2, "X2");
        DrawMouseZone(g, new Rectangle(24, 245, 22, 42), MouseButtons.XButton1, "X1");

        // Stats Card (Right)
        var card = new Rectangle(270, 62, Width - 300, 290);
        using (var cp = ThemePalette.CreateRoundedRect(card, 12))
        using (var cbg = new SolidBrush(ThemePalette.BgCard))
        using (var cpen = new Pen(ThemePalette.BorderSubtle, 1f))
        {
            g.FillPath(cbg, cp);
            g.DrawPath(cpen, cp);
        }

        int sx = card.X + 18, sy = card.Y + 16;
        g.DrawString(_vi ? "Tần số phản hồi (Polling Rate)" : "Mouse Polling Rate", boldFont, sBrush, sx, sy);
        g.DrawString($"{_currentHz} Hz", bigFont, cBrush, sx, sy + 20);
        g.DrawString(_vi ? $"Đỉnh tối đa: {_peakHz} Hz" : $"Peak recorded: {_peakHz} Hz", boldFont, eBrush, sx, sy + 64);

        int ly = sy + 102;
        string[] lines =
        {
            (_vi ? "Nút Trái / Phải / Giữa: " : "Left / Right / Middle: ") +
                $"{_clickCounts.GetValueOrDefault(MouseButtons.Left)}  /  {_clickCounts.GetValueOrDefault(MouseButtons.Right)}  /  {_clickCounts.GetValueOrDefault(MouseButtons.Middle)}",
            (_vi ? "Nút hông (Back / Forward): " : "Side buttons (X1 / X2): ") +
                $"{_clickCounts.GetValueOrDefault(MouseButtons.XButton1)}  /  {_clickCounts.GetValueOrDefault(MouseButtons.XButton2)}",
            (_vi ? "Cuộn Lên / Xuống: " : "Scroll Up / Down: ") + $"{_scrollUp}  /  {_scrollDown}",
        };
        foreach (var ln in lines)
        {
            g.DrawString(ln, regFont, pBrush, sx, ly);
            ly += 26;
        }

        string faultText = _vi
            ? $"Cảnh báo lỗi double-click (<75ms): {_doubleClickFaults}"
            : $"Double-click fault alerts (<75ms): {_doubleClickFaults}";
        g.DrawString(faultText, boldFont, rBrush, sx, ly + 10);
    }

    private void DrawMouseZone(Graphics g, Rectangle r, MouseButtons btn, string label)
    {
        bool down = _downButtons.Contains(btn);
        bool tested = _clickCounts.GetValueOrDefault(btn) > 0;
        Color fill = down ? ThemePalette.AccentCyan : tested ? ThemePalette.AccentSuccessBg : ThemePalette.BgButton;
        Color fg = (down || tested) ? Color.White : ThemePalette.TextPrimary;

        using var p = ThemePalette.CreateRoundedRect(r, 10);
        using var b = new SolidBrush(fill);
        using var pen = new Pen(down ? Color.White : ThemePalette.BorderSubtle, 1.5f);
        using var fb = new SolidBrush(fg);
        using var f = new Font("Segoe UI", 8.5f, FontStyle.Bold);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.FillPath(b, p);
        g.DrawPath(pen, p);
        g.DrawString(label, f, fb, r, sf);
    }
}

// =========================================================================
// 4. NATIVE STEREO AUDIO PLAYER HELPER (ZERO EXTERNAL FILES)
// =========================================================================
internal static class AudioTestHelper
{
    public static Task PlayChannelAsync(bool left, bool right, bool sweep = false)
    {
        return Task.Run(() =>
        {
            if (!OperatingSystem.IsWindows()) return;
            try
            {
                double freq = left && !right ? 440.0 : (!left && right ? 523.25 : 440.0);
                byte[] wav = DiagnosticsService.GenerateStereoToneWav(freq, sweep ? 1.8 : 1.1, left, right, sweep);
                using var ms = new MemoryStream(wav);
                using var player = new SoundPlayer(ms);
                player.PlaySync();
            }
            catch { }
        });
    }
}
