using System.Drawing.Drawing2D;
using SysPulseMonitor.Models;
using SysPulseMonitor.Native;
using SysPulseMonitor.Services;

namespace SysPulseMonitor.UI;

/// <summary>
/// Compact native popup Lunar Calendar anchored right above the Windows Taskbar.
/// Auto-closes cleanly when the user clicks outside.
/// </summary>
internal sealed class MiniLunarPopupForm : Form
{
    private readonly AppSettings _settings;
    private readonly ReminderService _reminders;
    private readonly Action _onOpenFullCalendar;

    private DateTime _viewMonth;
    private DateTime _selectedDate;
    private Label _lblMonth = null!;
    private CalendarGridControl _grid = null!;
    private Label _lblDetail = null!;
    private Label _lblUpcoming = null!;

    public MiniLunarPopupForm(AppSettings settings, ReminderService reminders, Action onOpenFullCalendar)
    {
        _settings = settings;
        _reminders = reminders;
        _onOpenFullCalendar = onOpenFullCalendar;
        _selectedDate = DateTime.Today;
        _viewMonth = new DateTime(_selectedDate.Year, _selectedDate.Month, 1);

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        Size = new Size(344, 430);
        BackColor = ThemePalette.BgCard;
        Padding = new Padding(12);

        BuildUi();
        RoundedChrome.AttachTree(this);
        Deactivate += (_, _) => Hide();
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

    private void BuildUi()
    {
        var topBar = new Panel { Dock = DockStyle.Top, Height = 32, BackColor = Color.Transparent };

        var btnPrev = MakeBtn("◀", 30);
        btnPrev.Dock = DockStyle.Left;
        btnPrev.Click += (_, _) => { _viewMonth = _viewMonth.AddMonths(-1); RefreshContent(); };

        var btnNext = MakeBtn("▶", 30);
        btnNext.Dock = DockStyle.Right;
        btnNext.Click += (_, _) => { _viewMonth = _viewMonth.AddMonths(1); RefreshContent(); };

        _lblMonth = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            ForeColor = ThemePalette.TextPrimary
        };

        topBar.Controls.Add(_lblMonth);
        topBar.Controls.Add(btnPrev);
        topBar.Controls.Add(btnNext);

        _grid = new CalendarGridControl(_reminders)
        {
            Dock = DockStyle.Top,
            Height = 226
        };
        _grid.DateSelected += d =>
        {
            _selectedDate = d;
            RefreshContent();
        };

        _lblDetail = new Label
        {
            Dock = DockStyle.Top,
            Height = 76,
            Font = new Font("Segoe UI", 8.5f),
            ForeColor = ThemePalette.TextPrimary,
            Padding = new Padding(2, 8, 2, 2)
        };

        _lblUpcoming = new Label
        {
            Dock = DockStyle.Top,
            Height = 36,
            Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
            ForeColor = ThemePalette.AccentAmber,
            Padding = new Padding(2, 2, 2, 2)
        };

        var btnOpen = new Button
        {
            Dock = DockStyle.Bottom,
            Height = 30,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        ThemePalette.StylePrimaryButton(btnOpen);
        btnOpen.Click += (_, _) => { Hide(); _onOpenFullCalendar(); };
        btnOpen.Name = "openFull";

        Controls.Add(_lblUpcoming);
        Controls.Add(_lblDetail);
        Controls.Add(_grid);
        Controls.Add(topBar);
        Controls.Add(btnOpen);
    }

    public void ShowNearTaskbar()
    {
        BackColor = ThemePalette.BgCard;
        _lblMonth.ForeColor = ThemePalette.TextPrimary;
        _lblDetail.ForeColor = ThemePalette.TextPrimary;
        _lblUpcoming.ForeColor = ThemePalette.AccentAmber;
        _grid.BackColor = ThemePalette.BgCard;
        ThemePalette.RefreshControlTree(this);

        Opacity = ThemePalette.IsLiquidGlass ? 0.94 : 1.0;
        if (IsHandleCreated)
            Win32Api.ApplyWindowBackdrop(Handle, dark: !ThemePalette.IsLightMode, liquidGlass: ThemePalette.IsLiquidGlass, transientOverlay: true);

        _selectedDate = DateTime.Today;
        _viewMonth = new DateTime(_selectedDate.Year, _selectedDate.Month, 1);
        RefreshContent();

        var scr = Win32Api.GetTargetScreen(_settings.TaskbarMonitorIndex);
        var wa = scr.WorkingArea;
        int x = _settings.TaskbarAnchor == TaskbarAnchorMode.LeftSide
            ? wa.Left + 12
            : wa.Right - Width - 12;
        int y = wa.Bottom - Height - 10;
        Location = new Point(x, y);

        Show();
        Activate();
    }

    private void RefreshContent()
    {
        bool vi = _settings.IsVietnamese;
        _grid.IsVietnamese = vi;
        _grid.ViewMonth = _viewMonth;
        _grid.SelectedDate = _selectedDate;
        _grid.Invalidate();

        _lblMonth.Text = vi ? $"Tháng {_viewMonth.Month} / {_viewMonth.Year}" : FormattingHelper.MonthTitle(_viewMonth, false);

        var lunar = VietnameseLunarCalendar.FromSolar(_selectedDate);
        string term = vi ? lunar.SolarTermVi : lunar.SolarTermEn;
        string hol = vi ? lunar.HolidayVi : lunar.HolidayEn;
        _lblDetail.Text = vi
            ? $"{_selectedDate:dd/MM/yyyy} • {lunar.FullLabel(true)}\nCan Chi: Ngày {lunar.DayCanChi} • Tiết: {term}\nHoàng đạo: {lunar.AuspiciousHoursVi}"
            : $"{_selectedDate:yyyy-MM-dd} • {lunar.FullLabel(false)}\nDay {lunar.DayCanChi} • Term: {term}\nAuspicious: {lunar.AuspiciousHoursEn}";

        var nextEv = VietnameseLunarCalendar.GetUpcomingEvents(DateTime.Today, 45, vi).FirstOrDefault();
        if (!string.IsNullOrEmpty(hol))
        {
            _lblUpcoming.Text = $"★ {hol}";
        }
        else if (!string.IsNullOrEmpty(nextEv.Name))
        {
            _lblUpcoming.Text = nextEv.DaysRemaining == 0
                ? (vi ? $"★ Hôm nay: {nextEv.Name}" : $"★ Today: {nextEv.Name}")
                : (vi ? $"⏳ Còn {nextEv.DaysRemaining} ngày: {nextEv.Name} ({nextEv.SolarDate:dd/MM})"
                      : $"⏳ In {nextEv.DaysRemaining}d: {nextEv.Name} ({nextEv.SolarDate:MM/dd})");
        }
        else
        {
            _lblUpcoming.Text = "";
        }

        if (Controls["openFull"] is Button openBtn)
            openBtn.Text = vi ? "Mở lịch âm và nhắc nhở" : "Open Full Calendar & Reminders";
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (ThemePalette.IsLiquidGlass)
        {
            ThemePalette.DrawGlassOverlaySurface(e.Graphics, ClientRectangle, 14, ThemePalette.IsLiquidGlassLight);
        }
        else
        {
            base.OnPaint(e);
            using var pen = new Pen(ThemePalette.BorderAccent, 1.2f);
            e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
    }

    private static Button MakeBtn(string text, int w)
    {
        var b = new Button
        {
            Text = text,
            Width = w,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        ThemePalette.StyleNeutralButton(b);
        return b;
    }
}
