using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using SysPulseMonitor.Models;
using SysPulseMonitor.Services;
using SysPulseMonitor.UI;

internal static class Program
{
    [STAThread]
    public static int Main()
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        var settings = new AppSettings { Language = "vi", EnableGlobalHotkeys = false, JarvisVoiceEnabled = false, ThemeMode = AppThemeMode.Dark };
        ThemePalette.ApplyTheme(settings.ThemeMode);
        using var monitor = new HardwareMonitorService(); // Do not open hardware or drivers.
        using var logger = new CsvLoggerService();
        using var voice = new JarvisVoiceService();
        var reminders = new ReminderService(Path.Combine(Path.GetTempPath(), "syspulse-smoke-" + Guid.NewGuid() + ".json"));
        using var form = new MainForm(settings, monitor, reminders, logger, voice, () => {}, () => {}, _ => {}, () => {}, () => {}, () => {});
        form.Show();
        Application.DoEvents();
        form.Size = new Size(1200, 750);
        var pages = (Panel[])typeof(MainForm).GetField("_pages", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
        var switchTab = typeof(MainForm).GetMethod("SwitchTab", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var snap = new HardwareSnapshot { IsAdministrator = true, Cpu = new CpuInfo
            { Name = "Synthetic CPU (UI test)", PackageTempC = 58, TemperatureSource = "CPU Package", TotalLoadPercent = 32,
              CurrentClockMhz = 3200, PhysicalCores = 4, LogicalProcessors = 8 } };
        for (int i = 0; i < 500; i++) snap.AllSensors.Add(new SensorEntry { HardwareName = "Synthetic", Name = "Sensor " + i,
            HardwareType = "Cpu", SensorType = "Temperature", Unit = "°C", Value = 58, Min = 45, Max = 64 });
        form.UpdateSnapshot(snap);
        var durations = new List<double>();
        foreach (var mode in new[] { AppThemeMode.Dark, AppThemeMode.Light, AppThemeMode.LiquidGlass, AppThemeMode.LiquidGlassDark, AppThemeMode.Light })
        {
            settings.ThemeMode = mode;
            ThemePalette.ApplyTheme(mode);
            form.ApplyCurrentTheme();
            Application.DoEvents();
            for (int i = 0; i < pages.Length; i++)
            {
                var sw = Stopwatch.StartNew();
                switchTab.Invoke(form, new object[] { i });
                Application.DoEvents();
                sw.Stop();
                durations.Add(sw.Elapsed.TotalMilliseconds);
                if (!pages[i].Visible || pages.Where((p, j) => j != i).Any(p => p.Visible))
                    throw new Exception("Incorrect visible page " + i);
                if (ThemePalette.IsLightMode)
                {
                    foreach (var nav in Descendants(form).OfType<NavItemControl>())
                    {
                        using var navBitmap = new Bitmap(nav.Width, nav.Height);
                        nav.DrawToBitmap(navBitmap, new Rectangle(Point.Empty, nav.Size));
                        var pixel = navBitmap.GetPixel(nav.Width - 4, nav.Height / 2);
                        if ((pixel.R + pixel.G + pixel.B) / 3 < 170)
                            throw new Exception("Dark rendered navigation background in Light mode");
                    }
                    foreach (var control in Descendants(pages[i]).Where(c => c.Visible))
                    {
                        if (control is DataGridView grid && grid.BackgroundColor != ThemePalette.BgCard)
                            throw new Exception($"Stale grid color on tab {i}");
                        if (control is Panel && control.Tag is string role && new[] { "window", "card", "header", "sidebar", "altrow" }.Contains(role)
                            && control.BackColor.A == 255 && (control.BackColor.R + control.BackColor.G + control.BackColor.B) / 3 < 125)
                            throw new Exception($"Dark tagged panel on light tab {i}: {role}");
                    }
                }
                Console.WriteLine($"{mode} tab {i}: {sw.Elapsed.TotalMilliseconds:F1} ms");
            }
        }
        // Repeated paint of alternating bounds should reuse cached raster backgrounds.
        ThemePalette.ApplyTheme(AppThemeMode.LiquidGlass);
        using var bmp = new Bitmap(620, 420);
        using var g = Graphics.FromImage(bmp);
        var first = new Rectangle(0, 0, 600, 400);
        var second = new Rectangle(0, 0, 500, 300);
        ThemePalette.DrawLiquidBackdrop(g, first);
        ThemePalette.DrawLiquidBackdrop(g, second);
        int before = ThemePalette.BackdropBuildCount;
        for (int i = 0; i < 8; i++) { ThemePalette.DrawLiquidBackdrop(g, first); ThemePalette.DrawLiquidBackdrop(g, second); }
        if (ThemePalette.BackdropBuildCount != before) throw new Exception("Backdrop cache rebuilt warm sizes");
        settings.ThemeMode = AppThemeMode.Light;
        ThemePalette.ApplyTheme(AppThemeMode.Light);
        form.ApplyCurrentTheme();
        switchTab.Invoke(form, new object[] { 0 });
        Application.DoEvents();
        Directory.CreateDirectory("ui-evidence");
        using var screenshot = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(screenshot, new Rectangle(Point.Empty, form.Size));
        screenshot.Save(Path.Combine("ui-evidence", "light-overview-synthetic.png"));
        var settingsPanel = pages[9] as SettingsPanel ?? throw new Exception("Settings tab not found");
        switchTab.Invoke(form, new object[] { 9 });
        Application.DoEvents();
        for (int i = 0; i < 7; i++)
        {
            settingsPanel.ExpandSection(i);
            Application.DoEvents();
            Console.WriteLine($"Settings group {i}: reachable");
        }
        settingsPanel.ExpandSection(0);
        Application.DoEvents();
        using (var settingsScreenshot = new Bitmap(form.Width, form.Height))
        {
            form.DrawToBitmap(settingsScreenshot, new Rectangle(Point.Empty, form.Size));
            settingsScreenshot.Save(Path.Combine("ui-evidence", "light-settings-synthetic.png"));
        }
        // Settings used to take 1-2 seconds even warm. Measure a separate warm
        // cycle after all native controls are instantiated, without screenshots.
        var settingsTimes = new List<double>();
        for (int i = 0; i < 5; i++)
        {
            switchTab.Invoke(form, new object[] { 0 });
            Application.DoEvents();
            var sw = Stopwatch.StartNew();
            switchTab.Invoke(form, new object[] { 9 });
            Application.DoEvents();
            sw.Stop();
            settingsTimes.Add(sw.Elapsed.TotalMilliseconds);
        }
        Console.WriteLine($"Settings warm median: {settingsTimes.OrderBy(x => x).ElementAt(2):F1}ms; samples={string.Join(", ", settingsTimes.Select(x => x.ToString("F1")))}");
        durations.Sort();
        Console.WriteLine($"UI PASS: {durations.Count} real tab transitions, p95={durations[(int)Math.Ceiling(durations.Count * .95) - 1]:F1}ms (CI synthetic, includes event pump).");
        form.ForceClose();
        return 0;
    }

    private static IEnumerable<Control> Descendants(Control c)
    {
        yield return c;
        foreach (Control child in c.Controls)
            foreach (var item in Descendants(child)) yield return item;
    }
}
