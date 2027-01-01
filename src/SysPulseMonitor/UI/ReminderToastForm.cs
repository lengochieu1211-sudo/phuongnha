using System.Drawing.Drawing2D;
using System.Media;
using SysPulseMonitor.Models;
using SysPulseMonitor.Native;

namespace SysPulseMonitor.UI;

/// <summary>
/// Sleek native Win32/GDI+ toast notification popup (zero WebView) anchored at bottom-right above taskbar.
/// Automatically stacks multiple concurrent toasts vertically without overlapping and follows target monitor & theme.
/// </summary>
internal sealed class ReminderToastForm : Form
{
    private static readonly List<ReminderToastForm> ActiveToasts = new();

    private readonly TriggeredReminder _reminder;
    private readonly bool _vi;
    private readonly int _monitorIndex;
    private readonly Action<string, int>? _onSnooze;
    private readonly System.Windows.Forms.Timer _autoCloseTimer;

    public ReminderToastForm(
        TriggeredReminder reminder,
        bool isVietnamese,
        bool playSound,
        int monitorIndex,
        Action<string, int>? onSnooze)
    {
        _reminder = reminder;
        _vi = isVietnamese;
        _monitorIndex = monitorIndex;
        _onSnooze = onSnooze;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        Size = new Size(364, 118);
        BackColor = ThemePalette.BgCard;

        BuildControls();
        RoundedChrome.AttachTree(this);

        while (ActiveToasts.Count >= 5)
        {
            var oldest = ActiveToasts[0];
            ActiveToasts.RemoveAt(0);
            try { if (!oldest.IsDisposed) oldest.Close(); } catch { }
        }

        ActiveToasts.Add(this);
        RepositionAllToasts();

        _autoCloseTimer = new System.Windows.Forms.Timer { Interval = 18000 };
        _autoCloseTimer.Tick += (_, _) => Close();
        _autoCloseTimer.Start();

        void OnAnyEnter(object? _, EventArgs __) => _autoCloseTimer.Stop();
        void OnAnyLeave(object? _, EventArgs __)
        {
            if (!IsDisposed && !ClientRectangle.Contains(PointToClient(Cursor.Position)))
                _autoCloseTimer.Start();
        }
        MouseEnter += OnAnyEnter;
        MouseLeave += OnAnyLeave;
        foreach (Control child in Controls)
        {
            child.MouseEnter += OnAnyEnter;
            child.MouseLeave += OnAnyLeave;
        }
        FormClosed += (_, _) =>
        {
            ActiveToasts.Remove(this);
            RepositionAllToasts();
        };

        if (playSound)
        {
            try
            {
                if (reminder.IsHardwareAlert) SystemSounds.Exclamation.Play();
                else SystemSounds.Asterisk.Play();
            }
            catch { }
        }
    }

    private static void RepositionAllToasts()
    {
        for (int i = 0; i < ActiveToasts.Count; i++)
        {
            var toast = ActiveToasts[i];
            if (toast.IsDisposed) continue;
            var wa = Win32Api.GetTargetScreen(toast._monitorIndex).WorkingArea;
            int x = wa.Right - toast.Width - 16;
            int y = wa.Bottom - ((i + 1) * toast.Height) - (i * 10) - 16;
            if (y < wa.Top + 16) y = wa.Top + 16;
            toast.Location = new Point(x, y);
        }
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

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Win32Api.ApplyWindowBackdrop(Handle, dark: !ThemePalette.IsLightMode, liquidGlass: ThemePalette.IsLiquidGlass, transientOverlay: true);
    }

    private void BuildControls()
    {
        Color accent = _reminder.IsHardwareAlert ? ThemePalette.AccentAmber : ThemePalette.AccentCyan;

        var lblTitle = new Label
        {
            Text = _reminder.Title,
            Location = new Point(54, 14),
            Size = new Size(296, 22),
            Font = new Font("Segoe UI", 9.6f, FontStyle.Bold),
            ForeColor = accent,
            BackColor = Color.Transparent
        };

        var lblMsg = new Label
        {
            Text = _reminder.Message,
            Location = new Point(54, 38),
            Size = new Size(296, 36),
            Font = new Font("Segoe UI", 8.8f),
            ForeColor = ThemePalette.TextPrimary,
            BackColor = Color.Transparent
        };

        var btnDismiss = new Button
        {
            Text = _vi ? "Đã xem" : "Dismiss",
            Location = new Point(260, 80),
            Size = new Size(88, 26),
            Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        ThemePalette.StyleNeutralButton(btnDismiss);
        btnDismiss.Click += (_, _) => Close();
        Controls.Add(btnDismiss);

        if (!_reminder.IsHardwareAlert && _onSnooze != null && !_reminder.Id.StartsWith("auto-") && !_reminder.Id.StartsWith("hk-") && !_reminder.Id.StartsWith("csv-"))
        {
            var btnSnooze = new Button
            {
                Text = _vi ? "Nhắc lại 10 phút" : "Snooze 10 min",
                Location = new Point(154, 80),
                Size = new Size(114, 26),
                Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            ThemePalette.StyleNeutralButton(btnSnooze, accentText: true);
            btnSnooze.Click += (_, _) =>
            {
                _onSnooze(_reminder.Id, 10);
                Close();
            };
            Controls.Add(btnSnooze);
        }

        Controls.Add(lblTitle);
        Controls.Add(lblMsg);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_reminder == null || Width < 4 || Height < 4) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        Color accent = _reminder.IsHardwareAlert ? ThemePalette.AccentAmber : ThemePalette.AccentCyan;
        if (ThemePalette.IsLiquidGlass)
        {
            ThemePalette.DrawGlassOverlaySurface(g, ClientRectangle, 14, ThemePalette.IsLiquidGlassLight, Color.FromArgb(180, accent));
        }
        else
        {
            using var bg = new SolidBrush(ThemePalette.BgCard);
            using var border = new Pen(Color.FromArgb(145, accent), 1.4f);
            g.FillRectangle(bg, ClientRectangle);
            g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        }

        using (var stripe = new SolidBrush(accent))
        using (var stripePath = ThemePalette.CreateRoundedRect(new Rectangle(2, 10, 4, Math.Max(12, Height - 20)), 2))
        {
            g.FillPath(stripe, stripePath);
        }

        var logo = ThemePalette.LoadLogoImage();
        if (logo != null)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(logo, 14, 16, 30, 30);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ActiveToasts.Remove(this);
            _autoCloseTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
