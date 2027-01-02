using System.Drawing.Drawing2D;
using SysPulseMonitor.Models;
using SysPulseMonitor.Native;
using SysPulseMonitor.Services;

namespace SysPulseMonitor.UI;

/// <summary>
/// Manages primary System Tray icon plus optional live dynamic numeric badge icons
/// (CPU temp, GPU temp, Disk temp, Battery wear %) with safe Win32 icon handle cleanup.
/// </summary>
internal sealed class TrayIconManager : IDisposable
{
    private readonly AppSettings _settings;
    private readonly Action _onOpenMain;
    private readonly Action _onOpenMiniLunar;
    private readonly Action _onToggleJarvisHud;
    private readonly Action _onToggleJarvisOrb;
    private readonly Action _onToggleFloating;
    private readonly Action _onToggleTaskbar;
    private readonly Action _onExit;
    private readonly Action? _onSystemTools;

    private readonly NotifyIcon _mainTray;
    private readonly NotifyIcon _gpuTray;
    private readonly NotifyIcon _diskTray;
    private readonly NotifyIcon _wearTray;

    private ContextMenuStrip? _currentMenu;
    private Icon? _mainDynamicIcon;
    private Icon? _gpuDynamicIcon;
    private Icon? _diskDynamicIcon;
    private Icon? _wearDynamicIcon;
    private string _mainIconKey = "";
    private string _gpuIconKey = "";
    private string _diskIconKey = "";
    private string _wearIconKey = "";
    private bool _disposed;

    public TrayIconManager(
        AppSettings settings,
        Action onOpenMain,
        Action onOpenMiniLunar,
        Action onToggleJarvisHud,
        Action onToggleJarvisOrb,
        Action onToggleFloating,
        Action onToggleTaskbar,
        Action onExit, Action? onSystemTools=null)
    {
        _settings = settings;
        _onOpenMain = onOpenMain;
        _onOpenMiniLunar = onOpenMiniLunar;
        _onToggleJarvisHud = onToggleJarvisHud;
        _onToggleJarvisOrb = onToggleJarvisOrb;
        _onToggleFloating = onToggleFloating;
        _onToggleTaskbar = onToggleTaskbar;
        _onExit = onExit;
        _onSystemTools=onSystemTools;

        _mainTray = CreateNotifyIcon(visible: true);
        _gpuTray = CreateNotifyIcon(visible: false);
        _diskTray = CreateNotifyIcon(visible: false);
        _wearTray = CreateNotifyIcon(visible: false);

        RebuildMenus();
    }

    private NotifyIcon CreateNotifyIcon(bool visible)
    {
        var ni = new NotifyIcon
        {
            Icon = ThemePalette.LoadAppIcon(),
            Visible = visible,
            Text = "SysPulse Monitor"
        };
        ni.DoubleClick += (_, _) => _onOpenMain();
        return ni;
    }

    public void RebuildMenus()
    {
        bool vi = _settings.IsVietnamese;
        var menu = new ContextMenuStrip();
        menu.Items.Add(vi ? "Mở SysPulse Monitor" : "Open SysPulse Monitor", null, (_, _) => _onOpenMain());
        menu.Items.Add(vi ? "Trợ lý ảo Pulse (Ctrl+Alt+J)" : "Pulse Assistant (Ctrl+Alt+J)", null, (_, _) => _onToggleJarvisHud());
        if(_onSystemTools!=null)menu.Items.Add(vi?"Nguồn điện & hẹn giờ":"Power & timer",null,(_,_)=>_onSystemTools());
        menu.Items.Add(vi ? "Xem nhanh lịch âm" : "Quick Lunar Calendar", null, (_, _) => _onOpenMiniLunar());
        menu.Items.Add(new ToolStripSeparator());

        var jOrbItem = new ToolStripMenuItem(vi ? "Hiện biểu tượng nổi Pulse" : "Show Floating Pulse Orb")
        {
            Checked = _settings.ShowJarvisOrb
        };
        jOrbItem.Click += (_, _) => _onToggleJarvisOrb();
        menu.Items.Add(jOrbItem);

        var fItem = new ToolStripMenuItem(vi ? "Hiển thị cửa sổ nổi (Ctrl+Alt+F)" : "Show Floating Overlay (Ctrl+Alt+F)")
        {
            Checked = _settings.ShowFloatingOverlay
        };
        fItem.Click += (_, _) => _onToggleFloating();
        menu.Items.Add(fItem);

        var tItem = new ToolStripMenuItem(vi ? "Hiển thị trên thanh tác vụ (Ctrl+Alt+T)" : "Show taskbar overlay (Ctrl+Alt+T)")
        {
            Checked = _settings.ShowTaskbarOverlay
        };
        tItem.Click += (_, _) => _onToggleTaskbar();
        menu.Items.Add(tItem);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(vi ? "Thoát hoàn toàn" : "Exit", null, (_, _) => _onExit());

        var old = _currentMenu;
        _currentMenu = menu;
        _mainTray.ContextMenuStrip = menu;
        _gpuTray.ContextMenuStrip = menu;
        _diskTray.ContextMenuStrip = menu;
        _wearTray.ContextMenuStrip = menu;
        old?.Dispose();
    }

    public void UpdateSnapshot(HardwareSnapshot snap)
    {
        if (_disposed) return;

        bool vi = _settings.IsVietnamese;

        // Primary tray icon: either dynamic CPU temperature number or app logo
        if (_settings.ShowTrayCpuTemp && snap.Cpu.PackageTempC.HasValue)
        {
            float val = FormattingHelper.ToDisplayTemp(snap.Cpu.PackageTempC.Value, _settings.UseFahrenheit);
            Color c = FormattingHelper.GetTemperatureColor(snap.Cpu.PackageTempC, _settings, ThemePalette.AccentCyan);
            SetDynamicIcon(_mainTray, ref _mainDynamicIcon, ref _mainIconKey, "C", $"{Math.Round(val):0}", c);
        }
        else if (_mainIconKey != "__APP__")
        {
            _mainIconKey = "__APP__";
            _mainTray.Icon = ThemePalette.LoadAppIcon();
            _mainDynamicIcon?.Dispose();
            _mainDynamicIcon = null;
        }

        // Concise tooltip (safe for WinForms NotifyIcon.Text 127-char limit)
        string cpuStr = FormattingHelper.FormatTempShort(snap.Cpu.PackageTempC, _settings.UseFahrenheit);
        string gpuStr = FormattingHelper.FormatTempShort(snap.PrimaryGpu?.CoreTempC, _settings.UseFahrenheit);
        string dskStr = FormattingHelper.FormatTempShort(snap.HottestDriveTempC, _settings.UseFahrenheit);
        var lunar = VietnameseLunarCalendar.FromSolar(DateTime.Now);
        string batStr = snap.Battery.Present
            ? (vi
                ? $" | Pin {FormattingHelper.FormatPercent(snap.Battery.ChargePercent)} (Chai {FormattingHelper.FormatPercent(snap.Battery.WearLevelPercent)})"
                : $" | Bat {FormattingHelper.FormatPercent(snap.Battery.ChargePercent)} (Wear {FormattingHelper.FormatPercent(snap.Battery.WearLevelPercent)})")
            : "";
        string tip = $"SysPulse: CPU {cpuStr} | GPU {gpuStr} | {FormattingHelper.HottestDriveLabel(snap,vi)} {dskStr}{batStr} | {lunar.ShortLabel(vi)}";
        _mainTray.Text = tip.Truncate(127);

        // Optional GPU temp tray icon
        _gpuTray.Visible = _settings.ShowTrayGpuTemp && snap.PrimaryGpu?.CoreTempC.HasValue == true;
        if (_gpuTray.Visible)
        {
            float v = FormattingHelper.ToDisplayTemp(snap.PrimaryGpu!.CoreTempC!.Value, _settings.UseFahrenheit);
            Color c = FormattingHelper.GetTemperatureColor(snap.PrimaryGpu.CoreTempC, _settings, ThemePalette.AccentEmerald);
            SetDynamicIcon(_gpuTray, ref _gpuDynamicIcon, ref _gpuIconKey, "G", $"{Math.Round(v):0}", c);
            _gpuTray.Text = $"GPU: {FormattingHelper.FormatTemp(snap.PrimaryGpu.CoreTempC, _settings.UseFahrenheit)} ({snap.PrimaryGpu.Name})".Truncate(127);
        }

        // Optional Disk temp tray icon
        _diskTray.Visible = _settings.ShowTrayDiskTemp && snap.HottestDriveTempC.HasValue;
        if (_diskTray.Visible)
        {
            float v = FormattingHelper.ToDisplayTemp(snap.HottestDriveTempC!.Value, _settings.UseFahrenheit);
            Color c = FormattingHelper.GetDiskTemperatureColor(snap.HottestDriveTempC, _settings, ThemePalette.AccentPurple);
            SetDynamicIcon(_diskTray, ref _diskDynamicIcon, ref _diskIconKey, "D", $"{Math.Round(v):0}", c);
            _diskTray.Text = $"{FormattingHelper.HottestDriveLabel(snap,vi)}: {FormattingHelper.FormatTemp(snap.HottestDriveTempC, _settings.UseFahrenheit)}".Truncate(127);
        }

        // Optional Battery wear tray icon
        _wearTray.Visible = _settings.ShowTrayBatteryWear && snap.Battery.Present && snap.Battery.WearLevelPercent.HasValue;
        if (_wearTray.Visible)
        {
            double wear = snap.Battery.WearLevelPercent!.Value;
            Color c = FormattingHelper.GetWearLevelColor(wear);
            SetDynamicIcon(_wearTray, ref _wearDynamicIcon, ref _wearIconKey, "B", $"{Math.Round(wear):0}", c);
            _wearTray.Text = (vi
                ? $"Độ chai pin: {wear:0.#}% (Sức khỏe {FormattingHelper.FormatPercent(snap.Battery.HealthPercent)})"
                : $"Battery Wear: {wear:0.#}% (Health {FormattingHelper.FormatPercent(snap.Battery.HealthPercent)})").Truncate(127);
        }
    }

    private static void SetDynamicIcon(NotifyIcon ni, ref Icon? slot, ref string lastKey, string badge,string text, Color color)
    {
        string key = $"{badge}|{text}|{color.ToArgb()}";
        if (string.Equals(lastKey, key, StringComparison.Ordinal))
            return;
        lastKey = key;

        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);

            using var bg = new SolidBrush(Color.FromArgb(225, 15, 23, 42));
            using var pen = new Pen(color, 2f);
            using var path = ThemePalette.CreateRoundedRect(new Rectangle(1, 1, 29, 29), 6);
            g.FillPath(bg, path);
            g.DrawPath(pen, path);

            float fontSize = text.Length >= 3 ? 11f : 13f;
            using(var badgeFont=new Font("Segoe UI",9f,FontStyle.Bold,GraphicsUnit.Pixel))
            using(var badgeBrush=new SolidBrush(Color.White))
            using(var badgeFormat=new StringFormat{Alignment=StringAlignment.Center})g.DrawString(badge,badgeFont,badgeBrush,new RectangleF(2,1,28,11),badgeFormat);
            using var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(color);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(text, font, brush, new RectangleF(0, 10, 32, 20), sf);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var tempIcon = Icon.FromHandle(hIcon);
            Icon newIcon = (Icon)tempIcon.Clone();
            var old = slot;
            slot = newIcon;
            ni.Icon = newIcon;
            old?.Dispose();
        }
        finally
        {
            Win32Api.DestroyIcon(hIcon);
        }
    }

    public void ShowBalloon(string title, string message, bool isWarning = false)
    {
        if (_disposed) return;
        try
        {
            _mainTray.BalloonTipTitle = title;
            _mainTray.BalloonTipText = message;
            _mainTray.BalloonTipIcon = isWarning ? ToolTipIcon.Warning : ToolTipIcon.Info;
            _mainTray.ShowBalloonTip(8000);
        }
        catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _mainTray.Visible = false;
        _gpuTray.Visible = false;
        _diskTray.Visible = false;
        _wearTray.Visible = false;
        _mainTray.Dispose();
        _gpuTray.Dispose();
        _diskTray.Dispose();
        _wearTray.Dispose();
        _mainDynamicIcon?.Dispose();
        _gpuDynamicIcon?.Dispose();
        _diskDynamicIcon?.Dispose();
        _wearDynamicIcon?.Dispose();
        _currentMenu?.Dispose();
    }
}

internal static class StringExtensions
{
    public static string Truncate(this string s, int maxLen) =>
        s.Length <= maxLen ? s : s[..maxLen];
}
