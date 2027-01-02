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
        foreach(var name in VectorIcons.Names)foreach(int sz in new[]{16,20,24,32})
        {
            using var icon=VectorIcons.Render(name,sz,Color.White,Color.Black);
            int visible=0;for(int y=0;y<sz;y++)for(int x=0;x<sz;x++)if(icon.GetPixel(x,y).A>32)visible++;
            if(visible<4||visible>sz*sz*.95)throw new Exception("Invalid vector rendering: "+name+" "+sz);
        }
        Console.WriteLine("Approved native vector icon render at 16/20/24/32px PASS");

        using var monitor = new HardwareMonitorService(); // Do not open hardware or drivers.
        using var logger = new CsvLoggerService();
        using var voice = new JarvisVoiceService();
        var reminders = new ReminderService(Path.Combine(Path.GetTempPath(), "syspulse-smoke-" + Guid.NewGuid() + ".json"));
        int pulseOpens=0,settingsChanges=0;
        var oldIdentityUi=new HardwareIdentity("RAM","DIMM0","Fixture original","Fixture vendor",8L*1024*1024*1024,"ABC123HASH");
        var baselinePathUi=Path.Combine(Path.GetTempPath(),"syspulse-baseline-ui-"+Guid.NewGuid()+".json");
        var baselineResponseUi=new HardwareInventoryScan{Items=new(){oldIdentityUi},CompleteKinds=new(){"RAM"}};
        var baselineUi=new HardwareBaselineMonitor(baselinePathUi,()=>baselineResponseUi);
        var scanClockUi=DateTime.UtcNow;
        void FinishBaselineUi(DateTime at){for(int k=0;k<200;k++){baselineUi.Tick(at);if(!baselineUi.Busy)return;Thread.Sleep(5);}throw new Exception("Baseline fixture timeout");}
        baselineUi.RequestScan();baselineUi.Tick(scanClockUi);FinishBaselineUi(scanClockUi);
        if(!baselineUi.SaveCurrentBaseline())throw new Exception("Baseline fixture save failed");
        baselineResponseUi=new HardwareInventoryScan{Items=new(){oldIdentityUi with{Model="Fixture replacement",SerialDigest="DEF456HASH"}},CompleteKinds=new(){"RAM"}};
        baselineUi.RequestScan();baselineUi.Tick(scanClockUi.AddSeconds(1));FinishBaselineUi(scanClockUi.AddSeconds(1));
        baselineUi.Tick(scanClockUi.AddSeconds(13));FinishBaselineUi(scanClockUi.AddSeconds(13));
        using var form = new MainForm(settings, monitor, reminders, logger, voice, () => settingsChanges++, () => {}, _ => {}, () => pulseOpens++, () => {}, () => {}, baselineUi);
        form.Show();
        Application.DoEvents();
        form.Size = new Size(1200, 750);
        var pulseButton=(Button)typeof(MainForm).GetField("_btnHeaderJarvis",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(form)!;
        if(!pulseButton.Visible || !pulseButton.Enabled || !pulseButton.Text.Contains("Pulse")||VectorIcons.Kind(pulseButton)!="pulse"||pulseButton.Image==null)throw new Exception("Pulse header button is not usable");
        pulseButton.PerformClick();Application.DoEvents();
        if(pulseOpens!=1)throw new Exception("Pulse button click did not invoke its action");
        Console.WriteLine("Pulse header button click PASS");
        var pages = (Panel[])typeof(MainForm).GetField("_pages", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
        var switchTab = typeof(MainForm).GetMethod("SwitchTab", BindingFlags.Instance | BindingFlags.NonPublic)!;
        if(form.Text!="SysPulse Monitor 1.4.51 TEST · Bản cập nhật gọn") throw new Exception("Stale native title: "+form.Text);
        if(!PawnIoInstaller.VerifyEmbedded()) throw new Exception("Official offline PawnIO package missing or corrupt");
        if(PawnIoInstaller.InstallAsync(false).GetAwaiter().GetResult().Status!=PawnIoInstallStatus.Declined)
            throw new Exception("Declining PawnIO unexpectedly requested installation");
        switchTab.Invoke(form,new object[]{1});Application.DoEvents();
        var driverButton=(Button)typeof(MainForm).GetField("_btnCpuDriver",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(form)!;
        if(!driverButton.Visible||!driverButton.Enabled||!driverButton.Text.Contains("Cài PawnIO ngoại tuyến"))
            throw new Exception("Offline CPU driver button missing");
        Directory.CreateDirectory("ui-evidence");
        using(var driverShot=new Bitmap(form.Width,form.Height))
        {
            form.DrawToBitmap(driverShot,new Rectangle(Point.Empty,form.Size));
            driverShot.Save(Path.Combine("ui-evidence","cpu-offline-pawnio.png"));
        }
        Console.WriteLine("Version title, embedded PawnIO SHA, default decline and actual CPU button: PASS (no driver installed)");
        var snap = new HardwareSnapshot { IsAdministrator = true, Cpu = new CpuInfo
            { Name = "Synthetic CPU (UI test)", PackageTempC = 58, TemperatureSource = "CPU Package", TotalLoadPercent = 32,
              CurrentClockMhz = 3200, PhysicalCores = 4, LogicalProcessors = 8 } };
        for (int i = 0; i < 500; i++) snap.AllSensors.Add(new SensorEntry { HardwareName = "Synthetic", Name = "Sensor " + i,
            HardwareType = "Cpu", SensorType = "Temperature", Unit = "°C", Value = 58, Min = 45, Max = 64 });
        form.UpdateSnapshot(snap);
        var statusInfo=(Label)typeof(MainForm).GetField("_lblStatusInfo",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(form)!;
        form.UpdateSnapshot(new HardwareSnapshot { Timestamp=DateTime.MinValue });
        form.RefreshTelemetryAge();
        if(!statusInfo.Text.Contains("Đang chờ dữ liệu"))throw new Exception("No initial sample must not look freshly updated");
        using(var waiting=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(waiting,new Rectangle(Point.Empty,form.Size));waiting.Save(Path.Combine("ui-evidence","telemetry-waiting.png"));}
        snap.Timestamp=DateTime.Now.AddMinutes(-2);
        form.UpdateSnapshot(snap);
        form.RefreshTelemetryAge();
        if(!statusInfo.Text.Contains("Dữ liệu cũ"))throw new Exception("Stale sensor footer not shown");
        snap.Timestamp=DateTime.Now;
        form.RefreshTelemetryAge();
        if(!statusInfo.Text.Contains("Cập nhật")||statusInfo.Text.Contains("Dữ liệu cũ"))throw new Exception("Fresh sensor footer not restored");
        Console.WriteLine("Native stale/fresh telemetry footer PASS");
        snap.TopProcesses.Add(new TopProcessInfo{Name="UI fixture CAD",Pid=4200,CpuPercent=35.4f,MemoryMb=1800,HasWindow=true});
        snap.TopMemoryProcesses.Add(new TopProcessInfo{Name="UI fixture browser",Pid=4201,CpuPercent=2.1f,MemoryMb=2200,HasWindow=true});
        using(var tools=new SystemToolsForm(settings,()=>snap,(_,_,_)=>{}))
        {
            tools.OpenTools(0,30);Application.DoEvents();CheckRoundedControls(tools);
            if(!tools.Visible||!Descendants(tools).OfType<Button>().Any(b=>b.Text.Contains("Đặt hẹn giờ")))throw new Exception("Power timer unavailable");
            using(var shot=new Bitmap(tools.Width,tools.Height)){tools.DrawToBitmap(shot,new Rectangle(Point.Empty,tools.Size));shot.Save(Path.Combine("ui-evidence","system-power-timer.png"));}
            tools.OpenTools(1);Application.DoEvents();CheckRoundedControls(tools);
            using(var shot=new Bitmap(tools.Width,tools.Height)){tools.DrawToBitmap(shot,new Rectangle(Point.Empty,tools.Size));shot.Save(Path.Combine("ui-evidence","system-process-review.png"));}
            tools.OpenTools(2);Application.DoEvents();CheckRoundedControls(tools);
            using(var shot=new Bitmap(tools.Width,tools.Height)){tools.DrawToBitmap(shot,new Rectangle(Point.Empty,tools.Size));shot.Save(Path.Combine("ui-evidence","system-workload-advice.png"));}
            // Native screen exercises the actual habits button and privacy-safe fixture.
            snap.UsageHabit=new UsageHabitView(true,true,true,3900,new[]{new UsageDay(DateTime.Today,14400,1800,900,12000,3900,2)},false);
            var habitButton=Descendants(tools).OfType<Button>().Single(b=>b.Text=="Thói quen");
            habitButton.PerformClick();Application.DoEvents();CheckRoundedControls(tools);
            if(!Descendants(tools).OfType<TextBox>().Any(t=>t.Text.Contains("THÓI QUEN SỬ DỤNG")&&t.Text.Contains("4h 0m")))
                throw new Exception("Usage habit panel content unavailable");
            using(var shot=new Bitmap(tools.Width,tools.Height)){tools.DrawToBitmap(shot,new Rectangle(Point.Empty,tools.Size));shot.Save(Path.Combine("ui-evidence","system-usage-habits-vi.png"));}
            settings.Language="en";tools.RefreshLanguage();tools.ShowUsageHabits();Application.DoEvents();
            if(!Descendants(tools).OfType<TextBox>().Any(t=>t.Text.Contains("USAGE HABITS")))throw new Exception("Usage habits localization unavailable");
            using(var shot=new Bitmap(tools.Width,tools.Height)){tools.DrawToBitmap(shot,new Rectangle(Point.Empty,tools.Size));shot.Save(Path.Combine("ui-evidence","system-usage-habits-en.png"));}
            settings.Language="vi";tools.RefreshLanguage();
            Console.WriteLine("Native usage habits VI/EN panel PASS (synthetic usage totals)");
            // Language toggle on the existing window preserves the selected time and active test-only schedule.
            var minutesControl=(NumericUpDown)typeof(SystemToolsForm).GetField("_minutes",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(tools)!;
            var activePlan=(PowerScheduleState)typeof(SystemToolsForm).GetField("_plan",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(tools)!;
            minutesControl.Value=45;
            if(!activePlan.TrySchedule(LocalPowerAction.Shutdown,120,DateTimeOffset.UtcNow))throw new Exception("Fixture timer setup failed");
            var due=activePlan.DueUtc;
            foreach(var theme in new[]{AppThemeMode.Dark,AppThemeMode.Light,AppThemeMode.LiquidGlass,AppThemeMode.LiquidGlassDark})
            {
                ThemePalette.ApplyTheme(theme);tools.ApplyThemeColors();
                foreach(var lang in new[]{"en","vi"})
                {
                    settings.Language=lang;tools.RefreshLanguage();tools.OpenTools(0);Application.DoEvents();
                    string expected=lang=="vi"?"Đặt hẹn giờ":"Schedule";
                    if(!Descendants(tools).OfType<Button>().Any(b=>b.Text==expected)||minutesControl.Value!=45||activePlan.DueUtc!=due)
                        throw new Exception("Persistent power window language or timer state regressed");
                    using var shot=new Bitmap(tools.Width,tools.Height);tools.DrawToBitmap(shot,new Rectangle(Point.Empty,tools.Size));
                    shot.Save(Path.Combine("ui-evidence",$"system-power-localized-{theme}-{lang}.png"));
                }
            }
            activePlan.Cancel();
            ThemePalette.ApplyTheme(settings.ThemeMode);
            tools.Hide();
        }
        Console.WriteLine("System tools timer/process/advice actual WinForms: PASS (no power or process action executed)");
        var durations = new List<double>();
        var capturedThemes = new HashSet<AppThemeMode>();
        foreach (var mode in new[] { AppThemeMode.Dark, AppThemeMode.Light, AppThemeMode.LiquidGlass, AppThemeMode.LiquidGlassDark, AppThemeMode.Light })
        {
            settings.ThemeMode = mode;
            ThemePalette.ApplyTheme(mode);
            form.ApplyCurrentTheme();
            Application.DoEvents();
            bool captureTheme=capturedThemes.Add(mode);
            for (int i = 0; i < pages.Length; i++)
            {
                var sw = Stopwatch.StartNew();
                switchTab.Invoke(form, new object[] { i });
                Application.DoEvents();
                sw.Stop();
                durations.Add(sw.Elapsed.TotalMilliseconds);
                CheckHeader(form);
                CheckRoundedControls(form);
                CheckThemedDropdowns(pages[i]);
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
                foreach (var grid in Descendants(pages[i]).OfType<DataGridView>().Where(g=>g.Visible))
                {
                    foreach(DataGridViewRow row in grid.Rows)
                    {
                        if(row.IsNewRow||row.Cells.Count==0)continue;
                        var style=row.Cells[0].InheritedStyle;
                        var expected=row.Index%2==0?ThemePalette.BgCard:ThemePalette.BgAltRow;
                        if(style.BackColor!=expected||style.ForeColor!=ThemePalette.TextPrimary)
                            throw new Exception($"Stale rendered cell style: {mode} tab {i} row {row.Index} expected {expected} got {style.BackColor}");
                    }
                }
                if(captureTheme)
                {
                    Directory.CreateDirectory("ui-evidence");
                    using var tabShot=new Bitmap(form.Width,form.Height);
                    form.DrawToBitmap(tabShot,new Rectangle(Point.Empty,form.Size));
                    tabShot.Save(Path.Combine("ui-evidence",$"main-{mode}-tab-{i:00}.png"));
                }
                Console.WriteLine($"{mode} tab {i}: {sw.Elapsed.TotalMilliseconds:F1} ms");
            }
        }
        // Repeated paint of alternating bounds should reuse cached raster backgrounds.
        ThemePalette.ApplyTheme(AppThemeMode.LiquidGlass);
        using(var surface=new Panel{BackColor=Color.White,Size=new Size(200,60)})
        using(var sample=new Button{Size=new Size(150,36),Text="Pulse",Location=new Point(5,5)})
        {
            surface.Controls.Add(sample); ThemePalette.StylePrimaryButton(sample);
            RoundedChrome.AttachTree(surface);
            surface.CreateControl();sample.CreateControl();
            using var pixels=new Bitmap(sample.Width,sample.Height);
            sample.DrawToBitmap(pixels,new Rectangle(Point.Empty,sample.Size));
            foreach(var pt in new[]{new Point(0,0),new Point(sample.Width-1,0),new Point(0,sample.Height-1),new Point(sample.Width-1,sample.Height-1)})
            {
                var color=pixels.GetPixel(pt.X,pt.Y);
                if(color.A>25 && Math.Abs(color.R-255)+Math.Abs(color.G-255)+Math.Abs(color.B-255)>100)
                    throw new Exception($"Unpainted square button corner {pt}: {color}");
            }
            Console.WriteLine("Four native rendered button corner pixels PASS");
            foreach(var mode in new[]{AppThemeMode.Dark,AppThemeMode.Light,AppThemeMode.LiquidGlass,AppThemeMode.LiquidGlassDark})
            {
                ThemePalette.ApplyTheme(mode);surface.BackColor=ThemePalette.BgWindow;
                foreach(var kind in new[]{"pulse","mic","send"})
                foreach(bool enabled in new[]{true,false})
                {
                    sample.Text=kind=="mic"?"":"Gửi";sample.Enabled=enabled;
                    ThemePalette.StyleNeutralButton(sample);VectorIcons.Set(sample,kind,18);Application.DoEvents();
                    if(!RoundedChrome.IsFullButtonPainted(sample)||sample.Region!=null||sample.Image==null)
                        throw new Exception("Icon button did not use common full rounded renderer "+kind+" "+mode);
                    using var shot=new Bitmap(sample.Width,sample.Height);
                    sample.DrawToBitmap(shot,new Rectangle(Point.Empty,sample.Size));
                    var points=new[]{new Point(0,0),new Point(sample.Width-1,0),new Point(0,sample.Height-1),new Point(sample.Width-1,sample.Height-1)};
                    foreach(var pt in points)
                    {
                        var actual=shot.GetPixel(pt.X,pt.Y);var expected=surface.BackColor;
                        int delta=Math.Abs(actual.R-expected.R)+Math.Abs(actual.G-expected.G)+Math.Abs(actual.B-expected.B);
                        if(actual.A<235||delta>45)throw new Exception($"Icon button square/transparent corner {kind} {mode} {enabled} {pt} {actual} expected {expected}");
                    }
                    shot.Save(Path.Combine("ui-evidence",$"rounded-icon-{mode}-{kind}-{enabled}.png"));
                    // A nearest-neighbour magnification of the four actual corner pixel crops, not a mockup.
                    using var zoom=new Bitmap(192,192);
                    using(var gz=Graphics.FromImage(zoom))
                    {
                        gz.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                        gz.PixelOffsetMode=System.Drawing.Drawing2D.PixelOffsetMode.Half;
                        for(int k=0;k<4;k++)
                        {
                            var src=new Rectangle(k%2==0?0:shot.Width-12,k<2?0:shot.Height-12,12,12);
                            gz.DrawImage(shot,new Rectangle(k%2*96,k/2*96,96,96),src,GraphicsUnit.Pixel);
                        }
                    }
                    zoom.Save(Path.Combine("ui-evidence",$"rounded-corners-8x-{mode}-{kind}-{enabled}.png"));
                }
            }
            ThemePalette.ApplyTheme(AppThemeMode.LiquidGlass);
            Console.WriteLine("24 native icon button states: 4 corner pixels, shared unclipped renderer PASS");
        }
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
        for (int i = 0; i < 8; i++)
        {
            settingsPanel.ExpandSection(i);
            Application.DoEvents();
            CheckRoundedControls(form);
            CheckThemedDropdowns(settingsPanel);
            Console.WriteLine($"Settings group {i}: reachable; rounded controls PASS");
        }
        settingsPanel.ExpandSection(-1);
        Application.DoEvents();
        Console.WriteLine("Settings collapse all: PASS");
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
        settings.Language = "en";
        form.RefreshLanguage();
        form.Size = new Size(1050, 680);
        Application.DoEvents();
        CheckHeader(form);
        CheckRoundedControls(form);
        if(!Descendants(form).OfType<Button>().Any(b=>b.Text.Contains("Pulse")))
            throw new Exception("Pulse branded header missing");
        settings.Language = "vi";
        form.RefreshLanguage();
        Application.DoEvents();
        CheckHeader(form);
        Console.WriteLine("Header alignment: all 4 controls share top/bottom in all theme/tab passes and English/compact width.");
        durations.Sort();
        Console.WriteLine($"UI PASS: {durations.Count} real tab transitions, p95={durations[(int)Math.Ceiling(durations.Count * .95) - 1]:F1}ms (CI synthetic, includes event pump).");
        // Exercise actual localized labels, raw sensor identifiers and report output across every native theme.
        snap.AllSensors.Add(new SensorEntry { HardwareName="Fixture board", Name="Fixture fan tachometer", SensorType="Fan", Unit="RPM", Value=1234 });
        var locFilter=(TextBox)typeof(MainForm).GetField("_txtSensorFilter",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(form)!;
        var sensorsGrid=(DataGridView)typeof(MainForm).GetField("_dgvSensors",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(form)!;
        var locQuickFloat=(Button)typeof(MainForm).GetField("_btnQuickFloating",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(form)!;
        var locQuickTaskbar=(Button)typeof(MainForm).GetField("_btnQuickTaskbar",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(form)!;
        foreach(var skin in new[]{AppThemeMode.Dark,AppThemeMode.Light,AppThemeMode.LiquidGlass,AppThemeMode.LiquidGlassDark})
        {
            settings.ThemeMode=skin;ThemePalette.ApplyTheme(skin);form.ApplyCurrentTheme();
            foreach(var lang in new[]{"vi","en"})
            {
                settings.Language=lang;form.RefreshLanguage();form.UpdateSnapshot(snap);
                bool vi=lang=="vi";
                switchTab.Invoke(form,new object[]{0});Application.DoEvents();
                var ramCard=(MetricCardControl)typeof(MainForm).GetField("_cardRam",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(form)!;
                var diskCard=(MetricCardControl)typeof(MainForm).GetField("_cardDisk",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(form)!;
                if(snap.Memory.TotalGb<=0&&(ramCard.PrimaryValue!="--"||ramCard.SecondaryText.Contains("0.00")||ramCard.ProgressPercent.HasValue))throw new Exception("Missing RAM reported as measured zero");
                if(snap.Drives.Count==0&&diskCard.FooterText!=(vi?"Chưa phát hiện ổ đĩa":"No drives detected"))throw new Exception("Drive fallback not localized");
                if(!form.Text.EndsWith(vi?"Bản cập nhật gọn":"Compact Update") ||
                   !locQuickFloat.Text.StartsWith(vi?"Cửa sổ nổi: ":"Floating: ") ||
                   !locQuickTaskbar.Text.StartsWith(vi?"Thanh tác vụ: ":"Taskbar: ") ||
                   !locQuickTaskbar.Text.EndsWith(FormattingHelper.OnOff(settings.ShowTaskbarOverlay,vi)))
                    throw new Exception("Localized window/chrome state mismatch");
                using(var shot=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(shot,new Rectangle(Point.Empty,form.Size));shot.Save(Path.Combine("ui-evidence",$"localization-overview-{skin}-{lang}.png"));}
                switchTab.Invoke(form,new object[]{5});Application.DoEvents();
                locFilter.Text=vi?"quạt":"fan";Application.DoEvents();
                var resetSensor=(Button)typeof(MainForm).GetField("_btnResetMinMax",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(form)!;
                if(resetSensor.Text!=(vi?"Đặt lại cực trị":"Reset Min/Max")||TextRenderer.MeasureText(resetSensor.Text,resetSensor.Font,Size.Empty,TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix).Width>resetSensor.ClientSize.Width-resetSensor.Padding.Horizontal-8)throw new Exception("Sensor reset label does not fit painted text area");
                if(!sensorsGrid.Rows.Cast<DataGridViewRow>().Any(r=>r.Cells[1].Value?.ToString()==(vi?"Quạt":"Fan")&&r.Cells[2].Value?.ToString()=="Fixture fan tachometer"))
                    throw new Exception("Localized sensor category filter lost device identifier");
                using(var shot=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(shot,new Rectangle(Point.Empty,form.Size));shot.Save(Path.Combine("ui-evidence",$"localization-sensors-{skin}-{lang}.png"));}
                locFilter.Text="fan";Application.DoEvents();
                if(!sensorsGrid.Rows.Cast<DataGridViewRow>().Any(r=>r.Cells[2].Value?.ToString()=="Fixture fan tachometer"))
                    throw new Exception("Raw English sensor alias must remain searchable");
                locFilter.Clear();
                string report=monitor.GenerateTextReport(snap,settings);
                string diag=((DiagnosticsPanel)pages[6]).BuildDiagnosticsReportText();
                if(!report.Contains(vi?"Báo cáo phần cứng và cảm biến":"Hardware and sensor report") ||
                   !report.Contains(vi?"[TẤT CẢ CẢM BIẾN]":"[ALL SENSORS]") ||
                   !report.Contains("Fixture fan tachometer") ||
                   !diag.Contains(vi?"Điểm sức khỏe tổng thể":"Overall health score") ||
                   (vi&&report.Contains("Generated:")) || (!vi&&report.Contains("Thời điểm tạo:")))
                    throw new Exception("Report export language or raw name mismatch");
                File.WriteAllText(Path.Combine("ui-evidence",$"localization-hardware-report-{lang}.txt"),report);
                File.WriteAllText(Path.Combine("ui-evidence",$"localization-diagnostics-report-{lang}.txt"),diag);
            }
        }
        Console.WriteLine("Localized window, toggle states, sensor aliases, hardware/diagnostic reports: 8 theme-language combinations PASS");
        // Real WinForms maintenance trend card with a bounded synthetic sensor fixture, not physical hardware.
        var trendUiTracker=new ThermalTrendTracker();var trendUiDisk=new ThermalTrendTracker();
        var trendUiNow=DateTime.UtcNow;
        for(int i=0;i<=90;i++)
        {
            var at=trendUiNow.AddSeconds(i-90);
            snap.CpuThermal=trendUiTracker.Observe(at,at,"Fixture CPU",i<10?60:80,15,75,88,1000);
            snap.DriveThermal=trendUiDisk.Observe(at,at,"Fixture SSD",40,30,52,60,1000);
        }
        snap.GpuThermal=new ThermalTrendTracker().ObserveUnavailable(trendUiNow);
        snap.DriveThermalName="Fixture SSD";
        snap.Timestamp=DateTime.Now;
        foreach(var skin in new[]{AppThemeMode.Dark,AppThemeMode.Light,AppThemeMode.LiquidGlass,AppThemeMode.LiquidGlassDark})
        {
            settings.ThemeMode=skin;ThemePalette.ApplyTheme(skin);form.ApplyCurrentTheme();
            foreach(var lang in new[]{"vi","en"})
            {
                settings.Language=lang;form.RefreshLanguage();form.UpdateSnapshot(snap);
                switchTab.Invoke(form,new object[]{6});Application.DoEvents();
                var diagPanel=(DiagnosticsPanel)pages[6];
                var card=Descendants(diagPanel).OfType<Panel>().Single(x=>x.Name=="thermalHistoryCard");
                diagPanel.ScrollControlIntoView(card);Application.DoEvents();
                var range=Descendants(card).OfType<ComboBox>().Single(x=>x.Name=="ThermalHistoryWindow");
                var cpu=Descendants(card).OfType<Label>().Single(x=>x.Name=="ThermalHistoryCPU");
                var metrics=Descendants(card).OfType<Label>().Single(x=>x.Name=="ThermalHistoryMetrics");
                var graph=Descendants(card).OfType<ThermalHistoryGraph>().Single();
                var component=Descendants(card).OfType<ComboBox>().Single(x=>x.Name=="ThermalHistoryComponent");
                var gpu=Descendants(card).OfType<Label>().Single(x=>x.Name=="ThermalHistoryGPU");
                bool vi=lang=="vi";
                for(int window=0;window<3;window++)
                {
                    range.SelectedIndex=window;component.SelectedIndex=0;diagPanel.UpdateThermalHistory(snap);Application.DoEvents();
                    int minutes=new[]{15,60,1440}[window];
                    if(!metrics.Text.Contains($"/ {minutes} "+(vi?"phút":"min")) ||
                       !cpu.Text.Contains(vi?"tải thấp":"low load") ||
                       !gpu.Text.Contains(vi?"Chưa có số đo hiện tại":"Current reading unavailable"))
                        throw new Exception("Thermal card window or uncertain-data status incorrect");
                    foreach(var lbl in Descendants(card).OfType<Label>().Where(x=>x.Name.StartsWith("Thermal")))
                    {
                        if(TextRenderer.MeasureText(lbl.Text,lbl.Font,new Size(Math.Max(1,lbl.Width-lbl.Padding.Horizontal),0),TextFormatFlags.WordBreak).Height>lbl.Height-lbl.Padding.Vertical+5)
                            throw new Exception("Thermal card label clipped: "+lbl.Name+" "+lang+" "+skin+" "+window);
                    }
                    using var shot=new Bitmap(card.Width,card.Height);card.DrawToBitmap(shot,new Rectangle(Point.Empty,card.Size));
                    shot.Save(Path.Combine("ui-evidence",$"thermal-maintenance-{skin}-{lang}-{minutes}.png"));
                    if(graph.LastRenderPointCount==0)throw new Exception("Measured CPU chart did not render minute points");
                    component.SelectedIndex=1;Application.DoEvents();
                    using(var noData=new Bitmap(card.Width,card.Height)){card.DrawToBitmap(noData,new Rectangle(Point.Empty,card.Size));}
                    if(graph.LastRenderPointCount!=0||!metrics.Text.Contains(vi?"Chưa có":"No valid"))throw new Exception("Unavailable GPU drew fabricated points");
                    component.SelectedIndex=2;Application.DoEvents();
                    using(var storageGraph=new Bitmap(card.Width,card.Height)){card.DrawToBitmap(storageGraph,new Rectangle(Point.Empty,card.Size));}
                    if(graph.LastRenderPointCount==0||!metrics.Text.Contains("Fixture SSD"))throw new Exception("Storage chart did not show measured source");
                }
            }
        }
        Console.WriteLine("Native selectable thermal graph: 4 themes × 2 languages × 3 windows × 3 components PASS");
        snap.Memory=new MemoryInfo{TotalGb=8,UsedGb=7.5,LoadPercent=94};
        snap.MemoryPressure=new MemoryPressureObservation{Valid=true,ContinuousHighSeconds=128,ObservedSeconds=128,HighSeconds=128};
        snap.Drives=new(){new(){Name="Fixture SMART SSD",HealthStatus="Pred Fail",HealthStatusSource="Fixture provider",HealthStatusObservedUtc=DateTime.UtcNow}};
        snap.Timestamp=DateTime.Now;
        foreach(var skin in new[]{AppThemeMode.Dark,AppThemeMode.Light,AppThemeMode.LiquidGlass,AppThemeMode.LiquidGlassDark})
        {
            settings.ThemeMode=skin;ThemePalette.ApplyTheme(skin);form.ApplyCurrentTheme();
            foreach(var lang in new[]{"vi","en"})
            {
                settings.Language=lang;form.RefreshLanguage();form.UpdateSnapshot(snap);switchTab.Invoke(form,new object[]{6});Application.DoEvents();
                var diag=(DiagnosticsPanel)pages[6];var maintenance=Descendants(diag).OfType<Panel>().Single(x=>x.Name=="maintenanceEvidenceCard");
                diag.ScrollControlIntoView(maintenance);Application.DoEvents();
                var grid=Descendants(maintenance).OfType<DataGridView>().Single(x=>x.Name=="MaintenanceEvidenceGrid");
                var smartRow=grid.Rows.Cast<DataGridViewRow>().SingleOrDefault(r=>r.Cells[2].Value?.ToString()?.Contains("Fixture SMART SSD")==true);
                if(smartRow==null||smartRow.Cells[3].Value?.ToString()?.Contains(lang=="vi"?"Sao lưu":"Back up")!=true)throw new Exception("Maintenance SMART evidence/advice absent or not localized");
                grid.CurrentCell=smartRow.Cells[0];Application.DoEvents();
                var full=Descendants(maintenance).OfType<TextBox>().Single(x=>x.Name=="MaintenanceEvidenceDetail");
                if(!full.Text.Contains(smartRow.Cells[3].Value!.ToString()!)||smartRow.Cells[3].ToolTipText!=smartRow.Cells[3].Value!.ToString())throw new Exception("Maintenance full recommendation inaccessible");
                using var shot=new Bitmap(maintenance.Width,maintenance.Height);maintenance.DrawToBitmap(shot,new Rectangle(Point.Empty,maintenance.Size));
                shot.Save(Path.Combine("ui-evidence",$"hardware-maintenance-{skin}-{lang}.png"));
            }
        }
        snap.Memory=new MemoryInfo();snap.MemoryPressure=null;snap.Drives.Clear();
        Console.WriteLine("Native hardware maintenance evidence: 8 theme-language combinations PASS");
        snap.Memory=new MemoryInfo{TotalGb=16,FirmwareMaxCapacityGb=64,FirmwareMemoryDeviceCount=2,ModuleInventoryComplete=true,Modules=new(){new(){Slot="DIMM0",CapacityGb=16,ReportedSpeedMhz=3200,ConfiguredSpeedMhz=2666,MemoryType="DDR4"}}};
        snap.Drives=new(){new StorageDriveInfo{Name="Fixture NVMe",SizeGb=1024,VerifiedBusType="NVMe"}};
        foreach(var skin in new[]{AppThemeMode.Dark,AppThemeMode.Light,AppThemeMode.LiquidGlass,AppThemeMode.LiquidGlassDark})
        {
            settings.ThemeMode=skin;ThemePalette.ApplyTheme(skin);form.ApplyCurrentTheme();
            foreach(var lang in new[]{"vi","en"})
            {
                settings.Language=lang;form.RefreshLanguage();switchTab.Invoke(form,new object[]{6});Application.DoEvents();
                var diag=(DiagnosticsPanel)pages[6];var inventoryCard=Descendants(diag).OfType<Panel>().Single(x=>x.Name=="HardwareBaselineCard");
                diag.ScrollControlIntoView(inventoryCard);Application.DoEvents();
                var grid=Descendants(inventoryCard).OfType<DataGridView>().Single(x=>x.Name=="BaselineChanges");
                if(grid.Columns[3].HeaderText!=(lang=="vi"?"Hiện tại":"Current"))throw new Exception("Fresh hardware label incorrect");
                if(!grid.Rows.Cast<DataGridViewRow>().Any(x=>x.Cells[2].Value?.ToString()?.Contains("Fixture original")==true&&x.Cells[3].Value?.ToString()?.Contains("Fixture replacement")==true))
                    throw new Exception("Confirmed hardware change absent from native UI");
                var changeRow=grid.Rows.Cast<DataGridViewRow>().First();grid.CurrentCell=changeRow.Cells[0];Application.DoEvents();
                var changeDetail=Descendants(inventoryCard).OfType<TextBox>().Single(x=>x.Name=="BaselineChangeDetail");
                if(!changeDetail.Visible||!changeDetail.Text.Contains(changeRow.Cells[2].Value!.ToString()!)||!changeDetail.Text.Contains(changeRow.Cells[3].Value!.ToString()!)||changeRow.Cells[2].ToolTipText!=changeRow.Cells[2].Value!.ToString()||changeRow.Cells[3].ToolTipText!=changeRow.Cells[3].Value!.ToString()||changeDetail.Text.Contains("DEF456HASH"))throw new Exception("Baseline full masked old/new details inaccessible");
                var baselineStatus=Descendants(inventoryCard).OfType<Label>().Single(x=>x.Name=="BaselineStatus");
                if(!baselineStatus.Text.Contains("1/5")||!baselineStatus.Text.Contains(lang=="vi"?"Chưa xác minh":"Unverified"))throw new Exception("Incomplete groups not clearly labeled");
                using var shot=new Bitmap(inventoryCard.Width,inventoryCard.Height);inventoryCard.DrawToBitmap(shot,new Rectangle(Point.Empty,inventoryCard.Size));shot.Save(Path.Combine("ui-evidence",$"hardware-baseline-{skin}-{lang}.png"));
                diag.UpdateThermalHistory(snap);Application.DoEvents();
                var upgradeCard=Descendants(diag).OfType<Panel>().Single(x=>x.Name=="HardwareUpgradeCard");
                var upgradeText=Descendants(upgradeCard).OfType<TextBox>().Single(x=>x.Name=="UpgradeEvidenceDetail");
                if(!upgradeText.Text.Contains("64 GB")||!upgradeText.Text.Contains("3200 MHz / 2666 MHz")||!upgradeText.Text.Contains(lang=="vi"?"chưa xác minh":"unverified")||!upgradeText.ReadOnly)throw new Exception("Upgrade evidence absent or not read-only");
                diag.ScrollControlIntoView(upgradeCard);Application.DoEvents();
                using var upgradeShot=new Bitmap(upgradeCard.Width,upgradeCard.Height);upgradeCard.DrawToBitmap(upgradeShot,new Rectangle(Point.Empty,upgradeCard.Size));upgradeShot.Save(Path.Combine("ui-evidence",$"hardware-upgrade-{skin}-{lang}.png"));
            }
        }
        snap.Memory=new MemoryInfo();snap.Drives.Clear();
        Console.WriteLine("Native upgrade advice: 8 theme-language combinations PASS");
        // Stale baseline data is historical, never a current confirmation.
        baselineUi.Current!.ScannedUtc=DateTime.UtcNow.AddHours(-1);
        foreach(var skin in new[]{AppThemeMode.Dark,AppThemeMode.Light,AppThemeMode.LiquidGlass,AppThemeMode.LiquidGlassDark})
        {
            settings.ThemeMode=skin;ThemePalette.ApplyTheme(skin);form.ApplyCurrentTheme();
            foreach(var lang in new[]{"vi","en"})
            {
                settings.Language=lang;form.RefreshLanguage();switchTab.Invoke(form,new object[]{6});Application.DoEvents();
                var diag=(DiagnosticsPanel)pages[6];var card=Descendants(diag).OfType<Panel>().Single(x=>x.Name=="HardwareBaselineCard");
                diag.ScrollControlIntoView(card);Application.DoEvents();
                var status=Descendants(card).OfType<Label>().Single(x=>x.Name=="BaselineStatus");
                var save=Descendants(card).OfType<Button>().Single(x=>x.Name=="BaselineSave");
                var staleGrid=Descendants(card).OfType<DataGridView>().Single(x=>x.Name=="BaselineChanges");
                staleGrid.CurrentCell=staleGrid.Rows[0].Cells[0];Application.DoEvents();
                var staleDetail=Descendants(card).OfType<TextBox>().Single(x=>x.Name=="BaselineChangeDetail");
                string oldLabel=lang=="vi"?"Lần quét trước":"Last scan";
                if(staleGrid.Columns[3].HeaderText!=oldLabel||!staleDetail.Text.Contains(oldLabel))throw new Exception("Historical comparison mislabeled current");
                if(save.Enabled||!status.Text.Contains(lang=="vi"?"Cấu hình hiện tại chưa xác minh":"Current inventory unverified")||!status.Text.Contains(lang=="vi"?"Thay đổi trước đây":"Previously recorded differences"))
                    throw new Exception("Stale hardware inventory presented as current or saveable");
                using var shot=new Bitmap(card.Width,card.Height);card.DrawToBitmap(shot,new Rectangle(Point.Empty,card.Size));shot.Save(Path.Combine("ui-evidence",$"hardware-baseline-stale-{skin}-{lang}.png"));
            }
        }
        baselineUi.Current.ScannedUtc=DateTime.UtcNow;
        Console.WriteLine("Native stale hardware baseline: 8 theme-language combinations PASS");
        File.Delete(baselinePathUi);
        Console.WriteLine("Native hardware baseline: 8 theme-language combinations PASS (simulated inventory, no real hardware modified)");
        // Preserve diagnostic results and correctly render localized target names, errors and unverified status.
        foreach(var skin in new[]{AppThemeMode.Dark,AppThemeMode.Light,AppThemeMode.LiquidGlass,AppThemeMode.LiquidGlassDark})
        {
            settings.ThemeMode=skin;ThemePalette.ApplyTheme(skin);form.ApplyCurrentTheme();
            var diag=(DiagnosticsPanel)pages[6];var flags=BindingFlags.Instance|BindingFlags.NonPublic;
            typeof(DiagnosticsPanel).GetField("_lastNetResults",flags)!.SetValue(diag,new List<NetworkPingTargetResult>{new(){Name="Router / Gateway",Host="192.168.1.1",Sent=5,Received=0}});
            typeof(DiagnosticsPanel).GetField("_lastErrors",flags)!.SetValue(diag,new List<SystemErrorEntry>{new(){Source="Microsoft-Windows-WHEA-Logger",EventId="18",TimeText="2027-01-01",Category="Lỗi phần cứng",Summary="Fixture"}});
            typeof(DiagnosticsPanel).GetField("_errorsVerified",flags)!.SetValue(diag,true);
            foreach(var lang in new[]{"vi","en"})
            {
                settings.Language=lang;form.RefreshLanguage();switchTab.Invoke(form,new object[]{6});Application.DoEvents();
                var net=(DataGridView)typeof(DiagnosticsPanel).GetField("_dgvNet",flags)!.GetValue(diag)!;
                var errors=(DataGridView)typeof(DiagnosticsPanel).GetField("_dgvErrors",flags)!.GetValue(diag)!;
                if(net.Rows.Count!=1||!net.Rows[0].Cells[0].Value!.ToString()!.Contains(lang=="vi"?"Bộ định tuyến":"Router / Gateway")||net.Rows[0].Cells[1].Value!.ToString()!=(lang=="vi"?"Hết giờ":"Timeout")||
                    errors.Rows.Count!=1||!errors.Rows[0].Cells[1].Value!.ToString()!.Contains(lang=="vi"?"Sự kiện phần cứng":"WHEA hardware event"))
                    throw new Exception("Diagnostic results lost or wrong language after rebuild");
                var card=net.Parent!;diag.ScrollControlIntoView(card);Application.DoEvents();
                using var shot=new Bitmap(card.Width,card.Height);card.DrawToBitmap(shot,new Rectangle(Point.Empty,card.Size));shot.Save(Path.Combine("ui-evidence",$"network-errors-localized-{skin}-{lang}.png"));
            }
            typeof(DiagnosticsPanel).GetField("_errorsVerified",flags)!.SetValue(diag,false);
            typeof(DiagnosticsPanel).GetField("_lastErrors",flags)!.SetValue(diag,new List<SystemErrorEntry>());
            form.RefreshLanguage();Application.DoEvents();
            var unverified=(DataGridView)typeof(DiagnosticsPanel).GetField("_dgvErrors",flags)!.GetValue(diag)!;
            if(unverified.Rows[0].Cells[1].Value?.ToString()!="Unverified")throw new Exception("Unverified event log incorrectly clean");
        }
        Console.WriteLine("Persistent power language/state and cached diagnostic result localization: 8 theme-language combinations PASS");
        // Native software read states: no winget process is launched; simulate explicit successful empty and failure.
        foreach(var skin in new[]{AppThemeMode.Dark,AppThemeMode.Light,AppThemeMode.LiquidGlass,AppThemeMode.LiquidGlassDark})
        {
            settings.ThemeMode=skin;ThemePalette.ApplyTheme(skin);form.ApplyCurrentTheme();
            var software=(SoftwareInstallerPanel)pages[7];var flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var read=(WingetReadState)typeof(SoftwareInstallerPanel).GetField("_manageRead",flags)!.GetValue(software)!;
            foreach(var lang in new[]{"vi","en"})
            {
                settings.Language=lang;form.RefreshLanguage();switchTab.Invoke(form,new object[]{7});
                typeof(SoftwareInstallerPanel).GetMethod("SwitchSubMode",flags)!.Invoke(software,new object[]{2});
                var inventoryNav=(Button)typeof(SoftwareInstallerPanel).GetField("_btnModeInventory",flags)!.GetValue(software)!;
                if(inventoryNav.Text!=(lang=="vi"?"Trình điều khiển & kích hoạt":"Drivers & Licensing"))throw new Exception("Driver navigation language mismatch: "+inventoryNav.Text);
                if(TextRenderer.MeasureText(inventoryNav.Text,inventoryNav.Font).Width>inventoryNav.ClientSize.Width-inventoryNav.Padding.Horizontal-12)throw new Exception("Driver/activation navigation text clipped");
                long gen=read.Begin(SoftwareCatalogService.ReadKind.Upgrades);read.Complete(gen,Array.Empty<WingetSearchItem>());
                typeof(SoftwareInstallerPanel).GetMethod("RenderManageRead",flags)!.Invoke(software,null);Application.DoEvents();
                var grid=(DataGridView)typeof(SoftwareInstallerPanel).GetField("_dgvManage",flags)!.GetValue(software)!;
                var act=(Button)typeof(SoftwareInstallerPanel).GetField("_btnActionSelected",flags)!.GetValue(software)!;
                if(act.Enabled||grid.Rows[0].Tag!=null||!grid.Rows[0].Cells[0].Value!.ToString()!.Contains(lang=="vi"?"Không xác nhận":"does not certify"))throw new Exception("Successful empty winget falsely says current or selectable");
                using(var shot=new Bitmap(software.Width,software.Height)){software.DrawToBitmap(shot,new Rectangle(Point.Empty,software.Size));shot.Save(Path.Combine("ui-evidence",$"winget-empty-{skin}-{lang}.png"));}
                gen=read.Begin(SoftwareCatalogService.ReadKind.Upgrades);read.Fail(gen,false,"exit",-1);
                typeof(SoftwareInstallerPanel).GetMethod("RenderManageRead",flags)!.Invoke(software,null);Application.DoEvents();
                if(act.Enabled||grid.Rows[0].Tag!=null||!grid.Rows[0].Cells[0].Value!.ToString()!.Contains(lang=="vi"?"Chưa xác minh":"unverified"))throw new Exception("Failed winget read incorrectly actionable");
                using(var shot=new Bitmap(software.Width,software.Height)){software.DrawToBitmap(shot,new Rectangle(Point.Empty,software.Size));shot.Save(Path.Combine("ui-evidence",$"winget-failed-{skin}-{lang}.png"));}
                gen=read.Begin(SoftwareCatalogService.ReadKind.Installed);read.Complete(gen,new[]{new WingetSearchItem("Fixture app","Fixture.App","1")});
                typeof(SoftwareInstallerPanel).GetMethod("RenderManageRead",flags)!.Invoke(software,null);
                if(!act.Enabled||grid.Rows[0].Tag is not WingetSearchItem)throw new Exception("Verified installed result not actionable");
                form.RefreshLanguage();Application.DoEvents();
                grid=(DataGridView)typeof(SoftwareInstallerPanel).GetField("_dgvManage",flags)!.GetValue(software)!;
                if(grid.Rows.Count!=1||grid.Rows[0].Tag is not WingetSearchItem)throw new Exception("Software results lost during language rebuild");
            }
        }
        Console.WriteLine("Native winget successful-empty vs failed, verified rows and language state: 8 theme-language combinations PASS");
        // Actual WinForms action row geometry at desktop and minimum supported widths.
        // All app-manager submodes plus diagnostics baseline, settings & reminders; no actions invoked.
        int spacedRows=0;
        foreach(var skin in new[]{AppThemeMode.Dark,AppThemeMode.Light,AppThemeMode.LiquidGlass,AppThemeMode.LiquidGlassDark})
        {
            settings.ThemeMode=skin;ThemePalette.ApplyTheme(skin);form.ApplyCurrentTheme();
            foreach(var lang in new[]{"vi","en"})
            {
                settings.Language=lang;form.RefreshLanguage();Application.DoEvents();
                foreach(var width in new[]{1200,form.MinimumSize.Width})
                {
                    form.Size=new Size(width,Math.Max(750,form.MinimumSize.Height));Application.DoEvents();
                    switchTab.Invoke(form,new object[]{7});Application.DoEvents();
                    var software=(SoftwareInstallerPanel)pages[7];var flags=BindingFlags.Instance|BindingFlags.NonPublic;
                    for(int sub=0;sub<4;sub++)
                    {
                        typeof(SoftwareInstallerPanel).GetMethod("SwitchSubMode",flags)!.Invoke(software,new object[]{sub});Application.DoEvents();
                        spacedRows+=CheckManagedActionRows(software);
                        if(sub is 0 or 2 or 3)
                        {
                            using var shot=new Bitmap(software.Width,software.Height);software.DrawToBitmap(shot,new Rectangle(Point.Empty,software.Size));
                            shot.Save(Path.Combine("ui-evidence",$"software-spaced-{sub}-{skin}-{lang}-{width}.png"));
                        }
                    }
                    // Changing language rebuilds visible controls without dropping the user's catalog filter/selection.
                    var cat=(ComboBox)typeof(SoftwareInstallerPanel).GetField("_cmbCategory",flags)!.GetValue(software)!;
                    var filter=(TextBox)typeof(SoftwareInstallerPanel).GetField("_txtFilter",flags)!.GetValue(software)!;
                    cat.SelectedIndex=Math.Min(2,cat.Items.Count-1);filter.Text="fixture";int previousCategory=cat.SelectedIndex;
                    form.RefreshLanguage();Application.DoEvents();
                    cat=(ComboBox)typeof(SoftwareInstallerPanel).GetField("_cmbCategory",flags)!.GetValue(software)!;
                    filter=(TextBox)typeof(SoftwareInstallerPanel).GetField("_txtFilter",flags)!.GetValue(software)!;
                    if(cat.SelectedIndex!=previousCategory||filter.Text!="fixture")throw new Exception("Catalog filter lost on language/layout rebuild");
                    filter.Clear();cat.SelectedIndex=0;
                    switchTab.Invoke(form,new object[]{6});Application.DoEvents();
                    var diag=(DiagnosticsPanel)pages[6];var baselineCard=Descendants(diag).OfType<Panel>().Single(x=>x.Name=="HardwareBaselineCard");
                    diag.ScrollControlIntoView(baselineCard);Application.DoEvents();spacedRows+=CheckManagedActionRows(diag);
                    using(var shot=new Bitmap(baselineCard.Width,baselineCard.Height)){baselineCard.DrawToBitmap(shot,new Rectangle(Point.Empty,baselineCard.Size));shot.Save(Path.Combine("ui-evidence",$"baseline-spaced-{skin}-{lang}-{width}.png"));}
                    foreach(int tab in new[]{8,9}){switchTab.Invoke(form,new object[]{tab});Application.DoEvents();spacedRows+=CheckManagedActionRows(pages[tab]);}
                }
            }
        }
        // Native scaled-control geometry fixtures at 96/120/144 DPI-equivalent coordinates. This
        // does not claim that the runner changed physical display DPI.
        foreach(int dpi in new[]{96,120,144})
        {
            int Px(int v)=>(int)Math.Round(v*dpi/96d);
            using var sample=new Form{ClientSize=new Size(Px(320),Px(150)),StartPosition=FormStartPosition.Manual,Location=new Point(10,10)};
            var row=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=true,Padding=new Padding(Px(4))};sample.Controls.Add(row);
            foreach(string title in new[]{"Quét thiết bị","Lưu mốc","Đánh dấu đã xem","Check updates"})
            {
                var button=new Button{Text=title,Width=Px(125),Height=Px(30),Font=new Font("Segoe UI",9f*dpi/96f)};
                ThemePalette.StyleNeutralButton(button);row.Controls.Add(button);
            }
            ActionRowLayout.Space(row,30,true,dpi);RoundedChrome.AttachTree(sample);sample.Show();Application.DoEvents();
            CheckActionRow(row,Math.Max(1,Px(6)-1),Math.Max(1,Px(6)-1)); 
            if(row.Controls.Cast<Control>().Select(c=>c.Top).Distinct().Count()<2)throw new Exception("Scaled toolbar did not wrap");
            using var shot=new Bitmap(sample.Width,sample.Height);sample.DrawToBitmap(shot,new Rectangle(Point.Empty,sample.Size));shot.Save(Path.Combine("ui-evidence",$"toolbar-scaled-{dpi}.png"));
        }
        Console.WriteLine($"Native action row geometry: {spacedRows} managed row checks, four themes × VI/EN × two widths, plus 96/120/144 scaled-control fixtures PASS");
        // Compact layouts: field geometry and schedule-specific visibility in every theme/language.
        foreach(var skin in new[]{AppThemeMode.Dark,AppThemeMode.Light,AppThemeMode.LiquidGlass,AppThemeMode.LiquidGlassDark})
        {
            settings.ThemeMode=skin;ThemePalette.ApplyTheme(skin);form.ApplyCurrentTheme();
            foreach(var lang in new[]{"vi","en"})
            {
                settings.Language=lang;form.RefreshLanguage();
                form.Size=form.MinimumSize;Application.DoEvents();
                switchTab.Invoke(form,new object[]{8});Application.DoEvents();CheckHeader(form);
                var lunar=pages[8];
                var type=(ComboBox)typeof(LunarReminderPanel).GetField("_cmbType",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(lunar)!;
                var early=(FlowLayoutPanel)typeof(LunarReminderPanel).GetField("_earlyFlow",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(lunar)!;
                var days=(NumericUpDown)typeof(LunarReminderPanel).GetField("_numDaysBefore",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(lunar)!;
                foreach(var schedule in new[]{ReminderScheduleType.SolarOnce,ReminderScheduleType.SolarDaily,ReminderScheduleType.LunarOnce,ReminderScheduleType.IntervalMinutes})
                {
                    type.SelectedIndex=(int)schedule;Application.DoEvents();
                    bool applicable=schedule is ReminderScheduleType.SolarOnce or ReminderScheduleType.LunarOnce;
                    if(early.Visible!=applicable||days.Enabled!=applicable)throw new Exception("Early reminder applicability wrong: "+schedule);
                    if(applicable)
                    {
                        CheckAncestorBounds(days,lunar);
                        foreach(var c in early.Controls.Cast<Control>().Where(c=>c.Visible))CheckAncestorBounds(c,lunar);
                    }
                }
                type.SelectedIndex=(int)ReminderScheduleType.SolarOnce;Application.DoEvents();
                using(var shot=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(shot,new Rectangle(Point.Empty,form.Size));shot.Save(Path.Combine("ui-evidence",$"compact-lunar-{skin}-{lang}.png"));}
                switchTab.Invoke(form,new object[]{9});Application.DoEvents();settingsPanel.ExpandSection(0);Application.DoEvents();CheckHeader(form);
                var thresholds=Descendants(settingsPanel).OfType<FlowLayoutPanel>().Single(c=>c.Name=="TemperatureThresholds");
                foreach(var pair in thresholds.Controls.OfType<FlowLayoutPanel>())
                {
                    var label=pair.Controls.OfType<Label>().Single();var input=pair.Controls.OfType<NumericUpDown>().Single();
                    if(input.Left<label.Right||pair.Right>thresholds.ClientSize.Width+1)throw new Exception("Temperature label/value split or clipped: "+pair.Name);
                    CheckAncestorBounds(input,settingsPanel);CheckAncestorBounds(label,settingsPanel);
                }
                using(var shot=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(shot,new Rectangle(Point.Empty,form.Size));shot.Save(Path.Combine("ui-evidence",$"compact-thresholds-{skin}-{lang}.png"));}
            }
        }
        // Compact report/logging controls live only inside Settings. Capture actual WinForms in all themes.
        var csvStatus=Descendants(form).OfType<Label>().Single(l=>l.Name=="CsvRecordingStatus");
        if(csvStatus.Visible)throw new Exception("Inactive CSV recording status should be hidden");
        var exportOriginal=settingsPanel.ExportReportRequested;
        foreach(var skin in new[]{AppThemeMode.Dark,AppThemeMode.Light,AppThemeMode.LiquidGlass,AppThemeMode.LiquidGlassDark})
        {
            settings.ThemeMode=skin;ThemePalette.ApplyTheme(skin);form.ApplyCurrentTheme();
            settings.Language="vi";form.RefreshLanguage();
            form.Size=new Size(1200,750);switchTab.Invoke(form,new object[]{9});Application.DoEvents();
            settingsPanel.OpenMonitoringLog();Application.DoEvents();
            var toggle=Descendants(settingsPanel).OfType<Button>().Single(b=>b.Name=="MonitoringCsvToggle");
            var export=Descendants(settingsPanel).OfType<Button>().Single(b=>b.Name=="MonitoringExportReport");
            var format=Descendants(settingsPanel).OfType<ComboBox>().Single(b=>b.Name=="MonitoringReportFormat");
            if(!toggle.Visible||!export.Visible||!format.Visible||toggle.Text!="Bắt đầu ghi CSV")
                throw new Exception("Monitoring log controls unavailable");
            var calls=new List<bool>();settingsPanel.ExportReportRequested=calls.Add;
            format.SelectedIndex=0;export.PerformClick();format.SelectedIndex=1;export.PerformClick();
            if(!calls.SequenceEqual(new[]{false,true}))throw new Exception("TXT/JSON export routing failed");
            format.SelectedIndex=0;settingsPanel.ExportReportRequested=exportOriginal;
            using(var shot=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(shot,new Rectangle(Point.Empty,form.Size));shot.Save(Path.Combine("ui-evidence",$"monitoring-settings-{skin}.png"));}
            var path=Path.Combine(Path.GetTempPath(),"syspulse-log-ui-"+Guid.NewGuid()+".csv");
            try
            {
                logger.Start(path);form.UpdateCsvButtonState();Application.DoEvents();
                if(!csvStatus.Visible||toggle.Text!="Dừng ghi CSV")throw new Exception("Recording indicator not synced");
                switchTab.Invoke(form,new object[]{0});Application.DoEvents();
                if(toggle.Visible||export.Visible||!csvStatus.Visible)throw new Exception("Logging/report buttons leaked to overview");
                using(var shot=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(shot,new Rectangle(Point.Empty,form.Size));shot.Save(Path.Combine("ui-evidence",$"monitoring-overview-active-{skin}.png"));}
                switchTab.Invoke(form,new object[]{9});settingsPanel.OpenMonitoringLog();Application.DoEvents();
                toggle.PerformClick();Application.DoEvents();
                if(logger.IsLogging||csvStatus.Visible||toggle.Text!="Bắt đầu ghi CSV")throw new Exception("Stopping log did not update UI");
            }
            finally{logger.Stop();form.UpdateCsvButtonState();File.Delete(path);}
            switchTab.Invoke(form,new object[]{0});Application.DoEvents();
            using(var shot=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(shot,new Rectangle(Point.Empty,form.Size));shot.Save(Path.Combine("ui-evidence",$"monitoring-overview-{skin}.png"));}
        }
        settings.Language="en";form.RefreshLanguage();form.Size=form.MinimumSize;
        switchTab.Invoke(form,new object[]{9});settingsPanel.OpenMonitoringLog();Application.DoEvents();
        if(!Descendants(settingsPanel).OfType<Button>().Any(b=>b.Visible&&b.Text=="Start CSV"))throw new Exception("English monitoring log localization");
        switchTab.Invoke(form,new object[]{9});settingsPanel.ExpandSection(0);Application.DoEvents();
        Console.WriteLine("Monitoring settings TXT/JSON routing, active CSV-only footer, stop and four native themes PASS");
        // Actual native setting event: enforcing coupled bounds saves/notifies once.
        var thresholdGroup=Descendants(settingsPanel).OfType<FlowLayoutPanel>().Single(c=>c.Name=="TemperatureThresholds");
        var warning=thresholdGroup.Controls.OfType<FlowLayoutPanel>().Single(c=>c.Name=="ThresholdWarning").Controls.OfType<NumericUpDown>().Single();
        var critical=thresholdGroup.Controls.OfType<FlowLayoutPanel>().Single(c=>c.Name=="ThresholdCritical").Controls.OfType<NumericUpDown>().Single();
        var originalWarning=warning.Value;var originalCritical=critical.Value;
        warning.Value=75;critical.Value=88;
        int beforeChanges=settingsChanges;
        warning.Value=95;
        if(critical.Value!=100||settings.TempCriticalC!=100||settings.TempWarningC!=95||settingsChanges-beforeChanges!=1)
            throw new Exception("Coupled temperature threshold correction should notify once");
        beforeChanges=settingsChanges;
        critical.Value=80;
        if(warning.Value!=75||settings.TempWarningC!=75||settings.TempCriticalC!=80||settingsChanges-beforeChanges!=1)
            throw new Exception("Reverse temperature threshold correction should notify once");
        warning.Value=originalWarning;critical.Value=originalCritical;
        Console.WriteLine("Compact title, early reminder visibility/geometry, paired thresholds and one save/notify PASS in four themes VI/EN");
        settings.Language="vi";form.RefreshLanguage();
        // New reminder draft survives changing language; edit-mode stays visibly edit.
        switchTab.Invoke(form,new object[]{8});Application.DoEvents();
        var lunarDraft=pages[8];
        T Field<T>(string name) where T:Control => (T)typeof(LunarReminderPanel).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(lunarDraft)!;
        var draftType=Field<ComboBox>("_cmbType");draftType.SelectedIndex=(int)ReminderScheduleType.SolarOnce;
        Field<TextBox>("_txtTitle").Text="Bản nháp kiểm thử";
        Field<TextBox>("_txtNote").Text="Ghi chú";
        Field<NumericUpDown>("_numDay").Value=19;Field<NumericUpDown>("_numMonth").Value=8;Field<NumericUpDown>("_numYear").Value=2028;
        Field<NumericUpDown>("_numHour").Value=17;
        settings.Language="en";form.RefreshLanguage();Application.DoEvents();
        if(draftType.SelectedIndex!=(int)ReminderScheduleType.SolarOnce||Field<NumericUpDown>("_numDay").Value!=19||
            Field<NumericUpDown>("_numMonth").Value!=8||Field<NumericUpDown>("_numYear").Value!=2028||Field<NumericUpDown>("_numHour").Value!=17||
            Field<TextBox>("_txtTitle").Text!="Bản nháp kiểm thử"||Field<TextBox>("_txtNote").Text!="Ghi chú")
            throw new Exception("Reminder draft lost on language switch");
        reminders.AddOrUpdate(new ReminderItem{Id="ui-edit-fixture",Title="Edit fixture",ScheduleType=ReminderScheduleType.SolarOnce,Day=21,Month=9,Year=2028});
        typeof(LunarReminderPanel).GetMethod("LoadReminderForEdit",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(lunarDraft,new object[]{"ui-edit-fixture"});
        settings.Language="vi";form.RefreshLanguage();Application.DoEvents();
        if(Field<Button>("_btnAdd").Text!="Lưu thay đổi"||Field<Label>("_lblFormHeader").Text!="Sửa nhắc nhở"||Field<NumericUpDown>("_numDay").Value!=21)
            throw new Exception("Reminder edit state lost on language switch");
        Field<TextBox>("_txtNote").Text="Edited fixture";Field<Button>("_btnAdd").PerformClick();Application.DoEvents();
        if(reminders.Items.Single(x=>x.Id=="ui-edit-fixture").Note!="Edited fixture")throw new Exception("Reminder edit was not persisted");
        reminders.Delete("ui-edit-fixture");
        Console.WriteLine("Native reminder draft and edit mode retained across language, edit persisted: PASS");
        foreach(var lang in new[]{"en","vi"})
        {
            settings.Language=lang;
            form.RefreshLanguage();
            foreach(var width in new[]{1200,1050})
            {
                form.Width=width;
                switchTab.Invoke(form,new object[]{6});
                Application.DoEvents();
                var card=Descendants(form).OfType<Panel>().Single(c=>c.Name=="hardwareTestCard");
                var buttons=(FlowLayoutPanel)card.Controls["hardwareTestButtons"]!;
                if(buttons.Controls.Count!=8 || buttons.Controls.Cast<Control>().Any(c=>c.Bottom>buttons.ClientSize.Height || c.Right>buttons.ClientSize.Width)
                    || buttons.Bottom>card.ClientSize.Height-card.Padding.Bottom+1)
                    throw new Exception($"Diagnostic hardware test row clipped: {lang} {width}, card {card.Bounds}, buttons {buttons.Bounds}");
                using var shot = new Bitmap(card.Width,card.Height);
                card.DrawToBitmap(shot,new Rectangle(Point.Empty,card.Size));
                shot.Save(Path.Combine("ui-evidence",$"diagnostic-hardware-{lang}-{width}.png"));
                Console.WriteLine($"All eight diagnostic hardware controls visible: {lang} {width} PASS");
            }
        }
        using (var hud = new JarvisHudForm(settings, new JarvisAssistantService(), voice,
            () => snap, reminders, (_, _) => {}, () => {}))
        {
            hud.ShowAnchoredNear(new Point(700, 680), new Size(52,52));
            Application.DoEvents();
            var chat = (FlowLayoutPanel)typeof(JarvisHudForm).GetField("_chatFlow",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(hud)!;
            var chips = (FlowLayoutPanel)typeof(JarvisHudForm).GetField("_chipsFlow",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(hud)!;
            foreach (var mode in new[]{AppThemeMode.Dark,AppThemeMode.Light,AppThemeMode.LiquidGlass,AppThemeMode.LiquidGlassDark})
            {
                ThemePalette.ApplyTheme(mode);
                hud.ApplyThemeOnly();
                foreach(var lang in new[]{"vi","en"})
                {
                    settings.JarvisVoiceLanguage=lang;hud.RefreshLocalizedChrome();Application.DoEvents();
                    bool vi=lang=="vi";
                    T HudField<T>(string name) where T:class => (T)typeof(JarvisHudForm).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(hud)!;
                    var tip=HudField<ToolTip>("_tips");
                    var sendLoc=HudField<Button>("_btnSend");
                    if(sendLoc.Text!=(vi?"Gửi":"Send") || HudField<Button>("_btnCloudAi").AccessibleName!=(vi?"AI nâng cao":"Advanced AI") ||
                       tip.GetToolTip(HudField<Button>("_btnLang"))!=(vi?"Chuyển sang tiếng Anh":"Switch to Vietnamese") ||
                       tip.GetToolTip(HudField<Button>("_btnMic"))!=(vi?"Nhận dạng giọng nói":"Speech recognition"))
                        throw new Exception("Pulse tooltip/accessibility text not localized");
                    foreach(var n in new[]{"_btnBrief","_btnCloudAi","_btnMute","_btnMic","_btnSend","_btnClose"}){var v=HudField<Button>(n);if(v.Image==null||string.IsNullOrWhiteSpace(v.AccessibleName)||v.Image.Width>v.Width-4||v.Image.Height>v.Height-4)throw new Exception("Pulse icon clipped or inaccessible: "+n);}
                    using(var shot=new Bitmap(hud.Width,hud.Height)){hud.DrawToBitmap(shot,new Rectangle(Point.Empty,hud.Size));shot.Save(Path.Combine("ui-evidence",$"localization-pulse-{mode}-{lang}.png"));}
                }
                settings.JarvisVoiceLanguage="vi";hud.RefreshLocalizedChrome();Application.DoEvents();
                foreach(var width in new[]{476,420})
                {
                    hud.Width=width;
                    hud.PerformLayout();
                    Application.DoEvents();
                    var firstChip = chips.Controls.OfType<Button>().First();
                    firstChip.PerformClick();
                    Application.DoEvents();
                    var input=(TextBox)typeof(JarvisHudForm).GetField("_txtInput",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(hud)!;
                    var send=(Button)typeof(JarvisHudForm).GetField("_btnSend",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(hud)!;
                    var mic=(Button)typeof(JarvisHudForm).GetField("_btnMic",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(hud)!;
                    var inputBounds=input.RectangleToScreen(input.ClientRectangle);
                    var micBounds=mic.RectangleToScreen(mic.ClientRectangle);
                    var sendBounds=send.RectangleToScreen(send.ClientRectangle);
                    if(Math.Abs(inputBounds.Top-micBounds.Top)>2 || Math.Abs(micBounds.Top-sendBounds.Top)>1 ||
                        Math.Abs(inputBounds.Bottom-micBounds.Bottom)>2 || Math.Abs(micBounds.Bottom-sendBounds.Bottom)>1)
                        throw new Exception($"Misaligned composer: {inputBounds} / {micBounds} / {sendBounds}");
                    Console.WriteLine($"Composer input/mic/send alignment {mode} {width}: PASS");
                    int chatBeforeVoice=chat.Controls.Count;
                    input.Text="Bản nháp";
                    hud.PlaceRecognizedText("tắt taskbar");Application.DoEvents();
                    if(input.Text != "Bản nháp"+Environment.NewLine+"tắt taskbar"||chat.Controls.Count!=chatBeforeVoice)
                        throw new Exception("Recognized text did not preserve draft or submitted a command without Send");
                    Console.WriteLine($"Mic text preview, draft preserved, no auto-submit {mode} {width}: PASS");
                    const string vietnamese="Kiểm tra nhiệt độ CPU, quạt tản nhiệt\r\nTiếng Việt có dấu: Ắ Ề Ỹ Đ";
                    if(!input.Multiline || !input.ShortcutsEnabled) throw new Exception("Native multiline input disabled");
                    input.Focus();input.Clear();input.SelectedText=vietnamese;
                    if(input.Text!=vietnamese) throw new Exception("Vietnamese Unicode input not preserved");
                    snap.Timestamp=DateTime.Now; // synthetic live sample; earlier tests separately verify stale telemetry.
                    send.PerformClick();Application.DoEvents();
                    if(input.Text.Length!=0 || !Descendants(chat).OfType<Label>().Any(l=>l.Text==vietnamese))
                        throw new Exception("Vietnamese Send did not retain exact accented text");
                    var sent=Descendants(chat).OfType<Label>().LastOrDefault(l=>l.Text==vietnamese);
                    if(sent?.ContextMenuStrip?.Items.Count!=1) throw new Exception("Chat copy action missing");
                    var reply=Descendants(chat.Controls[chat.Controls.Count-1]).OfType<Label>().Select(l=>l.Text).ToArray();
                    if(!reply.Any(x=>x.Contains("58") || x.Contains("nhiệt",StringComparison.OrdinalIgnoreCase)) || reply.Any(x=>x.Contains("Đã chuyển ngôn ngữ")))
                        throw new Exception("Vietnamese query reply did not reflect live telemetry: "+string.Join(" | ",reply));
                    Console.WriteLine($"Vietnamese Unicode multiline native input + Send + copy menu {mode} width {width}: PASS");
                    if (chat.Controls.Count < 2) throw new Exception("Pulse no actual chat responses");
                    foreach(Control card in chat.Controls)
                    {
                        if(card.Width < chat.ClientSize.Width - 80 || card.Height < 18)
                            throw new Exception($"Collapsed Pulse card {mode} {width}: {card.Bounds}");
                        foreach(var label in Descendants(card).OfType<Label>())
                            if(label.Width < 20 || label.Height < 10 || label.Right > label.Parent!.ClientSize.Width + 2)
                                throw new Exception($"Clipped Pulse label {label.Text}: {label.Bounds}");
                    }
                    CheckActionRow(chips,5,5);
                    if(chips.Controls.Cast<Control>().Any(c=>c.Right>chips.ClientSize.Width || c.Bottom>chips.ClientSize.Height))
                        throw new Exception($"Pulse quick action clipped at {mode} {width}");
                    if(chat.HorizontalScroll.Visible)
                        throw new Exception("Unexpected horizontal scroll in Pulse");
                    using var hudShot = new Bitmap(hud.Width,hud.Height);
                    hud.DrawToBitmap(hudShot,new Rectangle(Point.Empty,hud.Size));
                    hudShot.Save(Path.Combine("ui-evidence",$"pulse-{mode}-{width}.png"));
                    Console.WriteLine($"Pulse conversation and six chips {mode} width {width}: PASS");
                }
            }
            hud.Hide();
        }
        // Actual native cloud dialog; fixture key only, no HTTP or persistence to user settings.
        string keyRoot=Path.Combine(Path.GetTempPath(),"syspulse-ai-smoke-"+Guid.NewGuid().ToString("N"));
        try
        {
            CloudAiCredentialStore.Save(CloudAiProvider.Gemini,new("fixture-credential","fixture-model"),keyRoot);
            if(CloudAiCredentialStore.Load(CloudAiProvider.Gemini,keyRoot)?.Key!="fixture-credential"||
                CloudAiCredentialStore.Load(CloudAiProvider.OpenAI,keyRoot)!=null||
                System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(keyRoot,"Gemini.dpapi"))).Contains("fixture-credential"))
                throw new Exception("DPAPI credential separation or roundtrip failed");
            CloudAiCredentialStore.Delete(CloudAiProvider.Gemini,keyRoot);
            if(CloudAiCredentialStore.Load(CloudAiProvider.Gemini,keyRoot)!=null)throw new Exception("Credential deletion failed");
        }
        finally{if(Directory.Exists(keyRoot))Directory.Delete(keyRoot,true);}
        foreach(var skin in new[]{AppThemeMode.Dark,AppThemeMode.Light,AppThemeMode.LiquidGlass,AppThemeMode.LiquidGlassDark})
        {
            ThemePalette.ApplyTheme(skin);
            using var cloud=new CloudAiForm(true,()=>snap);cloud.Show();Application.DoEvents();
            CheckRoundedControls(cloud);
            var controls=Descendants(cloud).ToArray();
            if(!controls.OfType<Button>().Any(b=>b.Text=="Tải mô hình"&&b.Visible)||
               !controls.OfType<Button>().Any(b=>b.Text=="Gửi"&&b.Visible)||
               !controls.OfType<Button>().Any(b=>b.Text=="Dừng"&&!b.Enabled)||
               !controls.OfType<Button>().Any(b=>b.Text=="Thêm thông số máy"&&b.Visible&&b.Enabled)||
               !controls.OfType<Button>().Any(b=>b.Text=="Thao tác cục bộ"&&b.Visible&&b.Enabled)||
               !controls.OfType<TextBox>().Any(b=>b.UseSystemPasswordChar))
                throw new Exception("Cloud AI dialog controls invalid");
            foreach(var width in new[]{690,580})
            {
                cloud.Width=width;cloud.PerformLayout();Application.DoEvents();
                foreach(var combo in controls.OfType<ComboBox>())
                    if(combo.FlatStyle!=FlatStyle.Flat||combo.DrawMode!=DrawMode.OwnerDrawFixed||combo.Right>combo.Parent!.ClientSize.Width)
                        throw new Exception("Cloud dropdown does not match theme or clipped");
                foreach(var button in controls.OfType<Button>().Where(b=>b.Visible))
                    if(button.Right>button.Parent!.ClientSize.Width+1||button.Bottom>button.Parent.ClientSize.Height+1)
                        throw new Exception("Cloud action clipped: "+button.Text);
                using var shot=new Bitmap(cloud.Width,cloud.Height);
                cloud.DrawToBitmap(shot,new Rectangle(Point.Empty,cloud.Size));
                shot.Save(Path.Combine("ui-evidence",$"pulse-cloud-{skin}-{width}.png"));
            }
            // Exercise real provider/key UI boundaries without contacting an API.
            var provider=(ComboBox)typeof(CloudAiForm).GetField("_provider",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(cloud)!;
            var model=(ComboBox)typeof(CloudAiForm).GetField("_model",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(cloud)!;
            var history=(TextBox)typeof(CloudAiForm).GetField("_history",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(cloud)!;
            var committed=(List<CloudAiTurn>)typeof(CloudAiForm).GetField("_turns",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(cloud)!;
            history.AppendText("Previous fixture response");
            committed.Add(new("user","fixture Q"));committed.Add(new("assistant","fixture A"));
            provider.SelectedIndex=1;Application.DoEvents();
            if(committed.Count!=0||!history.Text.Contains("Previous fixture response")||!history.Text.Contains("Ngữ cảnh mới"))
                throw new Exception("Provider changed: lost displayed history or retained old context");
            model.Text="fixture-manual-model";Application.DoEvents();
            if(model.DropDownStyle!=ComboBoxStyle.DropDown||model.Text!="fixture-manual-model")
                throw new Exception("Native editable model no longer works");
            cloud.Size=cloud.MinimumSize;cloud.PerformLayout();Application.DoEvents();
            var status=(Label)typeof(CloudAiForm).GetField("_status",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(cloud)!;
            status.Text="HTTP 429: Hết hạn mức hoặc giới hạn tần suất; kiểm tra API và thử lại khi phù hợp.";
            CheckLabelFits(status);CheckThemedDropdowns(cloud);
            cloud.Close();
        }
        Console.WriteLine("Pulse Cloud AI native four theme smoke and DPAPI key roundtrip: PASS (no network)");
        foreach(var skin in new[]{AppThemeMode.Dark,AppThemeMode.Light,AppThemeMode.LiquidGlass,AppThemeMode.LiquidGlassDark})
        {
            ThemePalette.ApplyTheme(skin);
            using(var primary=new Button())
            using(var danger=new Button())
            {
                ThemePalette.StylePrimaryButton(primary);ThemePalette.StyleDangerButton(danger);
                foreach(var button in new[]{primary,danger})
                    CheckButtonContrast(button,skin.ToString());
                if(Contrast(Color.White,ThemePalette.AccentSuccessBg)<4.5)
                    throw new Exception("Insufficient white text contrast on success button: "+skin);
            }
            foreach(var vi in new[]{true,false})
            {
                using var connect=new LanTransferForm(vi);connect.Show();Application.DoEvents();
                CheckRoundedControls(connect);
                var controls=Descendants(connect).ToArray();
                Button Find(string vietnamese,string english)=>controls.OfType<Button>().Single(b=>b.Text==(vi?vietnamese:english));
                if(!Find("Bắt đầu nhận","Start receiving").Visible||!Find("Gửi tệp","Send file").Visible||
                   Find("Dừng","Stop").Enabled||Find("Sao chép mã","Copy code").Enabled||Find("Mã QR","QR code").Enabled||
                   !controls.OfType<Label>().Any(l=>l.Text==(vi?"Mã ngắn PC":"PC short code")&&l.Visible)||
                   !Find("Tìm thiết bị","Find devices").Enabled||!Find("Chiếu màn hình","Project screen").Enabled||
                   !Find("Hỗ trợ từ xa","Remote assistance").Enabled)
                    throw new Exception("Connect fresh UI not safe/visible");
                foreach(var width in new[]{660,560})
                {
                    connect.Size=new Size(width,connect.MinimumSize.Height);connect.PerformLayout();Application.DoEvents();
                    CheckDialogGeometry(connect);
                    var status=(Label)typeof(LanTransferForm).GetField("_status",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(connect)!;
                    var saved=status.Text;
                    status.Text=vi?"Không hoàn tất. Kiểm tra mã, Wi-Fi, quyền mạng, dung lượng và tệp.":"Not completed. Check pairing, Wi-Fi, network permissions, free space and file.";
                    CheckLabelFits(status);
                    status.Text=saved;
                    using var shot=new Bitmap(connect.Width,connect.Height);
                    connect.DrawToBitmap(shot,new Rectangle(Point.Empty,connect.Size));
                    shot.Save(Path.Combine("ui-evidence",$"connect-{skin}-{(vi?"vi":"en")}-{width}.png"));
                }
                connect.Close();
            }
        }
        Console.WriteLine("Four themes primary/danger normal-hover-pressed and success text contrast >= 4.5:1 PASS");
        Console.WriteLine("SysPulse Connect native four theme UI, no network session on open: PASS");
        // Explicit documented Settings launch only, injected test launcher does not open Windows Settings.
        foreach(var skin in new[]{AppThemeMode.Dark,AppThemeMode.Light,AppThemeMode.LiquidGlass,AppThemeMode.LiquidGlassDark})
        {
            ThemePalette.ApplyTheme(skin);
            foreach(var vi in new[]{true,false})
            {
                var launches=new List<string>();bool succeed=true;
                using var projection=new ProjectionForm(vi,uri=>{launches.Add(uri);return succeed;});
                projection.Show();Application.DoEvents();CheckRoundedControls(projection);
                if(launches.Count!=0)throw new Exception("Projection launched on open");
                var display=Descendants(projection).OfType<Button>().Single(b=>b.Text==(vi?"Cài đặt màn hình":"Display settings"));
                var receive=Descendants(projection).OfType<Button>().Single(b=>b.Text==(vi?"Nhận chiếu trên PC":"Project to this PC"));
                projection.Size=projection.MinimumSize;projection.PerformLayout();Application.DoEvents();CheckDialogGeometry(projection);
                foreach(var button in new[]{display,receive})
                    if(!button.Visible||!button.Enabled||button.Right>button.Parent!.ClientSize.Width+1||button.Bottom>button.Parent.ClientSize.Height+1)
                        throw new Exception("Projection control clipped: "+button.Text);
                using(var shot=new Bitmap(projection.Width,projection.Height)){projection.DrawToBitmap(shot,new Rectangle(Point.Empty,projection.Size));shot.Save(Path.Combine("ui-evidence",$"projection-{skin}-{(vi?"vi":"en")}.png"));}
                display.PerformClick();receive.PerformClick();Application.DoEvents();
                if(!launches.SequenceEqual(new[]{"ms-settings:display","ms-settings:project"}))throw new Exception("Projection launcher not allowlisted");
                succeed=false;display.PerformClick();Application.DoEvents();
                if(!Descendants(projection).OfType<Label>().Any(l=>l.Text.StartsWith(vi?"Không mở được":"Unable to open",StringComparison.Ordinal)))
                    throw new Exception("Projection failure not shown");
                CheckDialogGeometry(projection);
                projection.Close();
            }
        }
        int invalidProjectionCalls=0;
        if(ProjectionForm.OpenSettings((ProjectionDestination)99,_=>{invalidProjectionCalls++;return true;})||invalidProjectionCalls!=0||
           ProjectionForm.OpenSettings(ProjectionDestination.Display,_=>throw new IOException("Synthetic error")))
            throw new Exception("Invalid projection launch succeeded");
        Console.WriteLine("Projection native four themes VI/EN, explicit fixed URI and fallback: PASS (no cast/real settings launch)");
        // No actual remote assistance, Internet sign-in or settings changes on CI.
        foreach(var skin in new[]{AppThemeMode.Dark,AppThemeMode.Light,AppThemeMode.LiquidGlass,AppThemeMode.LiquidGlassDark})
        {
            ThemePalette.ApplyTheme(skin);
            foreach(var vi in new[]{true,false})
            {
                var launches=new List<AssistanceDestination>();bool succeed=true;
                using var dialog=new AssistanceForm(vi,dest=>{launches.Add(dest);return new AssistanceLaunchResult(succeed?AssistanceLaunchState.Requested:AssistanceLaunchState.Failed);},new AssistanceReadiness(true,AssistanceReceivePolicy.Disabled,false));
                dialog.Show();Application.DoEvents();CheckRoundedControls(dialog);
                if(launches.Count!=0)throw new Exception("Assistance launched on open");
                var lan=Descendants(dialog).OfType<Button>().Single(b=>b.Text==(vi?"Mở hỗ trợ từ xa":"Open Remote Assistance"));
                var quick=Descendants(dialog).OfType<Button>().Single(b=>b.Text==(vi?"Mở hỗ trợ nhanh":"Open Quick Assist"));
                dialog.Size=dialog.MinimumSize;dialog.PerformLayout();Application.DoEvents();CheckDialogGeometry(dialog);
                foreach(var button in new[]{lan,quick})
                    if(!button.Visible||!button.Enabled||button.Right>button.Parent!.ClientSize.Width+1||button.Bottom>button.Parent.ClientSize.Height+1)
                        throw new Exception("Assistance control clipped: "+button.Text);
                using(var shot=new Bitmap(dialog.Width,dialog.Height)){dialog.DrawToBitmap(shot,new Rectangle(Point.Empty,dialog.Size));shot.Save(Path.Combine("ui-evidence",$"assistance-{skin}-{(vi?"vi":"en")}.png"));}
                lan.PerformClick();quick.PerformClick();Application.DoEvents();
                if(!launches.SequenceEqual(new[]{AssistanceDestination.LanInvitation,AssistanceDestination.QuickAssist}))throw new Exception("Assistance destination not fixed");
                succeed=false;quick.PerformClick();Application.DoEvents();
                if(!Descendants(dialog).OfType<Label>().Any(l=>l.Text.Contains("Ctrl + Win + Q",StringComparison.Ordinal)))
                    throw new Exception("Quick Assist fallback missing");
                lan.PerformClick();Application.DoEvents();
                if(!Descendants(dialog).OfType<Label>().Any(l=>l.Text.StartsWith(vi?"Không mở được":"Unable to open",StringComparison.Ordinal)))
                    throw new Exception("LAN Assistance fallback missing");
                CheckDialogGeometry(dialog);
                dialog.Close();
            }
        }


        // Original reported failure was the button launch, not a form constructor.
        // Click the real Settings → Connect → both native dialogs with a timer
        // observing the modal message loop. No session buttons are clicked.
        var languageBeforeConnectRoutes=settings.Language;
        foreach(var lang in new[]{"vi","en"})
        {
            settings.Language=lang;form.RefreshLanguage();switchTab.Invoke(form,new object[]{9});
            settingsPanel.ExpandSection(0);Application.DoEvents();
            var openConnect=Descendants(settingsPanel).OfType<Button>().Single(b=>b.Text==(lang=="vi"?"Mở kết nối":"Open Connect"));
            Exception? routeError=null;int reached=0,routeTicks=0;
            using var routeTimer=new System.Windows.Forms.Timer{Interval=60};
            routeTimer.Tick+=(_,_)=>{
                var connect=Application.OpenForms.Cast<Form>().OfType<LanTransferForm>().SingleOrDefault();
                if(connect==null){if(++routeTicks>50){routeTimer.Stop();routeError=new Exception("Settings Connect route timed out");foreach(var f in Application.OpenForms.Cast<Form>().Where(f=>f.Owner==form).ToArray())f.Close();}return;}
                routeTimer.Stop();
                try
                {
                    foreach(var name in lang=="vi"?new[]{"Chiếu màn hình","Hỗ trợ từ xa"}:new[]{"Project screen","Remote assistance"})
                    {
                        bool childReached=false;int ticks=0;
                        using var childTimer=new System.Windows.Forms.Timer{Interval=60};
                        childTimer.Tick+=(_,__)=>{
                            var child=Application.OpenForms.Cast<Form>().OfType<LanScreenShareForm>().SingleOrDefault();
                            if(child==null)
                            {
                                if(++ticks>50){childTimer.Stop();routeError=new Exception("Native screen sharing route timed out");foreach(var f in Application.OpenForms.Cast<Form>().Where(f=>f.Owner==connect).ToArray())f.Close();}
                                return;
                            }
                            childTimer.Stop();
                            try{
                                if(!child.Visible||Descendants(child).OfType<TextBox>().Any(t=>t.TextLength>0))throw new Exception("Native route opened with unexpected state");
                                childReached=true;reached++;
                            }catch(Exception ex){routeError=ex;}finally{child.Close();}
                        };
                        childTimer.Start();
                        Descendants(connect).OfType<Button>().Single(b=>b.Text==name).PerformClick();
                        childTimer.Stop();
                        if(!childReached||routeError!=null)throw routeError??new Exception("Connect action did not open native screen sharing: "+name);
                    }
                }
                catch(Exception ex){routeError=ex;}
                finally{connect.Close();}
            };
            routeTimer.Start();openConnect.PerformClick();routeTimer.Stop();
            if(routeError!=null||reached!=2)throw routeError??new Exception("Settings Connect route did not open");
        }
        settings.Language=languageBeforeConnectRoutes;form.RefreshLanguage();switchTab.Invoke(form,new object[]{0});Application.DoEvents();
        Console.WriteLine("Settings → Connect → both actual native modal routes VI/EN: PASS (no active session).");

        // New independent screen sharing form: no desktop capture, real pairing or network calls
        // from UI fixtures. Verify the exact UI is reached and readable before user initiates.
        foreach(var skin in new[]{AppThemeMode.Dark,AppThemeMode.Light,AppThemeMode.LiquidGlass,AppThemeMode.LiquidGlassDark})
        {
            ThemePalette.ApplyTheme(skin);
            foreach(var vi in new[]{true,false})
            {
                using var dialog=new LanScreenShareForm(vi,true,true);
                dialog.Show();Application.DoEvents();dialog.Size=dialog.MinimumSize;dialog.PerformLayout();Application.DoEvents();
                CheckRoundedControls(dialog);CheckDialogGeometry(dialog);
                var controls=Descendants(dialog).OfType<Button>().ToArray();
                if(!controls.Any(b=>b.Text==(vi?"Tạo mã chia sẻ":"Create share code")) ||
                   !controls.Any(b=>b.Text==(vi?"Yêu cầu xem":"Request viewing")) ||
                   controls.Single(b=>b.Text==(vi?"Dừng":"Stop")).Enabled ||
                   controls.Single(b=>b.Text==(vi?"Cho phép xem":"Allow viewing")).Enabled)
                    throw new Exception("Screen-share consent/idle action state incorrect");
                if(Descendants(dialog).OfType<TextBox>().Any(t=>t.TextLength>0))throw new Exception("Screen-sharing secret generated before user action");
                using(var shot=new Bitmap(dialog.Width,dialog.Height)){dialog.DrawToBitmap(shot,new Rectangle(Point.Empty,dialog.Size));shot.Save(Path.Combine("ui-evidence",$"native-screen-share-{skin}-{(vi?"vi":"en")}.png"));}
                dialog.ShowFixtureApproval();Application.DoEvents();CheckDialogGeometry(dialog);
                if(!controls.Single(b=>b.Text==(vi?"Cho phép xem":"Allow viewing")).Enabled||
                   !controls.Single(b=>b.Text==(vi?"Từ chối":"Decline")).Enabled||
                   !Descendants(dialog).OfType<Label>().Any(l=>l.Text.Contains("192.168.1.21")))
                    throw new Exception("Synthetic approval state missing explicit consent");
                using(var shot=new Bitmap(dialog.Width,dialog.Height)){dialog.DrawToBitmap(shot,new Rectangle(Point.Empty,dialog.Size));shot.Save(Path.Combine("ui-evidence",$"native-screen-consent-{skin}-{(vi?"vi":"en")}.png"));}
                dialog.Close();
            }
        }
        using(var image=new Bitmap(1280,720))
        using(var bytes=new MemoryStream())
        {
            using(var fixtureGraphics=Graphics.FromImage(image))fixtureGraphics.Clear(Color.RoyalBlue);
            image.Save(bytes,System.Drawing.Imaging.ImageFormat.Jpeg);
            if(!LanScreenShare.ValidJpeg(bytes.ToArray()))throw new Exception("Actual bounded native JPEG encoding rejected");
        }
        Console.WriteLine("Native SysPulse view-only sharing UI four themes VI/EN and actual synthetic JPEG encoding: PASS. No desktop capture or peer connected.");

        // QR library rendered with artificial ticket; never generates a live pairing secret in screenshots.
        using(var generator=new QRCoder.QRCodeGenerator())
        using(var data=generator.CreateQrCode("SP1:fixture-not-a-real-session",QRCoder.QRCodeGenerator.ECCLevel.M))
        using(var renderer=new QRCoder.QRCode(data))
        using(var qr=renderer.GetGraphic(6))
        {
            if(qr.Width<100||qr.Height!=qr.Width)throw new Exception("QR renderer invalid");
            qr.Save(Path.Combine("ui-evidence","connect-qr-fixture.png"));
        }
        Console.WriteLine("Connect QR renderer fixture: PASS");
        var remoteFixture = new HardwareSnapshot { IsAdministrator=false, SensorWorkerActive=true,
            Cpu=new CpuInfo { Name="Read-only elevated sensor fixture", PackageTempC=58, PawnIoInstalled=true } };
        form.UpdateSnapshot(remoteFixture);
        Application.DoEvents();
        var adminLabel=(Label)typeof(MainForm).GetField("_lblStatusAdmin",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(form)!;
        if(!adminLabel.Text.Contains("Ứng dụng thường") || adminLabel.Text.Contains("Ứng dụng: quyền quản trị"))
            throw new Exception("Read-only worker shown incorrectly as UI Admin: "+adminLabel.Text);
        Console.WriteLine("Worker fixture: sensor privilege and standard UI displayed independently PASS");
        // Exercise the same ACL and one-way named pipe used by the sensor bridge,
        // without opening a driver or prompting UAC in CI.
        var sid=System.Security.Principal.WindowsIdentity.GetCurrent().User!;
        var security=new System.IO.Pipes.PipeSecurity();
        security.SetAccessRuleProtection(true,false);
        security.AddAccessRule(new System.IO.Pipes.PipeAccessRule(sid,System.IO.Pipes.PipeAccessRights.FullControl,System.Security.AccessControl.AccessControlType.Allow));
        string testPipe="SysPulse.Sensor.Fixture."+Guid.NewGuid().ToString("N");
        using(var cts=new CancellationTokenSource(TimeSpan.FromSeconds(10)))
        using(var server=System.IO.Pipes.NamedPipeServerStreamAcl.Create(testPipe,System.IO.Pipes.PipeDirection.In,1,System.IO.Pipes.PipeTransmissionMode.Byte,System.IO.Pipes.PipeOptions.Asynchronous,65536,0,security))
        using(var client=new System.IO.Pipes.NamedPipeClientStream(".",testPipe,System.IO.Pipes.PipeDirection.Out,System.IO.Pipes.PipeOptions.Asynchronous,System.Security.Principal.TokenImpersonationLevel.Identification))
        {
            var waiting=server.WaitForConnectionAsync(cts.Token);
            client.ConnectAsync(cts.Token).GetAwaiter().GetResult();
            waiting.GetAwaiter().GetResult();
            var payload=SensorBridgeProtocol.Encode(new HardwareSnapshot{IsAdministrator=true,Cpu=new CpuInfo{PackageTempC=58}});
            SensorBridgeProtocol.WriteFrameAsync(client,payload,cts.Token).GetAwaiter().GetResult();
            var fixture=SensorBridgeProtocol.Decode(SensorBridgeProtocol.ReadFrameAsync(server,SensorBridgeProtocol.MaxFrame,cts.Token).GetAwaiter().GetResult());
            if(fixture.Cpu.PackageTempC!=58||!fixture.IsAdministrator) throw new Exception("Actual same-user named pipe sensor frame failed");
        }
        Console.WriteLine("Actual Windows same-user ACL/one-way sensor snapshot pipe: PASS (same-integrity fixture only)");
        form.ForceClose();
        return 0;
    }

    private static void CheckHeader(MainForm form)
    {
        string[] names = { "_btnHeaderLunarPill", "_btnHeaderJarvis", "_btnThemeSwitch", "_btnLangSwitch" };
        var buttons = names.Select(name => (Button)typeof(MainForm)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!).ToArray();
        if (buttons.Select(b => b.Top).Distinct().Count() != 1 ||
            buttons.Select(b => b.Bottom).Distinct().Count() != 1 ||
            buttons.Any(b => !b.Visible))
            throw new Exception("Header actions are not aligned on the same row: " +
                string.Join(", ", buttons.Select(b => $"{b.Text}: {b.Bounds}")));
        foreach (var button in buttons)
        {
            int measured = TextRenderer.MeasureText(button.Text, button.Font, Size.Empty, TextFormatFlags.SingleLine).Width;
            if (button.Width < measured + button.Padding.Horizontal + 8)
                throw new Exception("Header text may wrap: " + button.Text);
        }
        for (int i = 1; i < buttons.Length; i++)
            if (buttons[i-1].Right > buttons[i].Left)
                throw new Exception("Header actions overlap");
        var title=(Label)typeof(MainForm).GetField("_lblHeaderTitle",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(form)!;
        var width=TextRenderer.MeasureText(title.Text,title.Font,Size.Empty,TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix).Width;
        if(width>title.ClientSize.Width-title.Padding.Horizontal+1)
            throw new Exception("Header title no longer fits one line: "+title.Text+" "+width+"/"+title.ClientSize.Width);
        if(string.IsNullOrWhiteSpace(title.AccessibleName))throw new Exception("Header full title accessibility missing");
        // Actual rendered ink should be centered vertically near the action row.
        using var bmp=new Bitmap(title.Width,title.Height);
        title.DrawToBitmap(bmp,new Rectangle(Point.Empty,title.Size));
        int top=bmp.Height,bottom=-1;
        for(int y=0;y<bmp.Height;y++)
            for(int x=0;x<bmp.Width;x++)
            {
                var c=bmp.GetPixel(x,y);
                int d=Math.Abs(c.R-title.ForeColor.R)+Math.Abs(c.G-title.ForeColor.G)+Math.Abs(c.B-title.ForeColor.B);
                if(d<75){top=Math.Min(top,y);bottom=Math.Max(bottom,y);}
            }
        if(bottom<0)throw new Exception("Header title ink not rendered");
        int titleInkY=title.PointToScreen(new Point(0,(top+bottom)/2)).Y;
        int buttonsY=buttons[0].PointToScreen(new Point(0,buttons[0].Height/2)).Y;
        if(Math.Abs(titleInkY-buttonsY)>6)throw new Exception("Header title ink not aligned: "+title.Text+" "+titleInkY+"/"+buttonsY);

    }

    private static void CheckAncestorBounds(Control control,Control root)
    {
        var bounds=control.RectangleToScreen(control.ClientRectangle);
        for(Control? ancestor=control.Parent;ancestor!=null;ancestor=ancestor.Parent)
        {
            var client=ancestor.RectangleToScreen(ancestor.ClientRectangle);
            if(bounds.Left<client.Left-1||bounds.Right>client.Right+1||bounds.Top<client.Top-1||bounds.Bottom>client.Bottom+1)
                throw new Exception("Compact field clipped: "+control.GetType().Name+" "+control.Name+" "+control.Text);
            if(ancestor==root)return;
        }
        throw new Exception("Compact field not inside intended panel");
    }

    private static void CheckThemedDropdowns(Control root)
    {
        foreach(var combo in Descendants(root).OfType<ComboBox>().Where(c=>c.Visible))
        {
            if(combo.DrawMode!=DrawMode.OwnerDrawFixed||combo.FlatStyle!=FlatStyle.Flat||
               combo.BackColor!=ThemePalette.BgInput||combo.ForeColor!=ThemePalette.TextPrimary)
                throw new Exception("Dropdown theme mismatch: "+combo.Text);
            if(combo.Width<80||combo.Height<16||combo.DropDownStyle!=ComboBoxStyle.DropDownList)continue;
            // Native rendering: inspect the blank trailing field (not Windows' arrow button).
            using var image=new Bitmap(combo.Width,combo.Height);
            combo.DrawToBitmap(image,new Rectangle(Point.Empty,combo.Size));
            var xs=Enumerable.Range(Math.Max(5,combo.Width-45),12);
            int[] brightness=xs.SelectMany(x=>Enumerable.Range(5,Math.Max(1,combo.Height-10))
                .Select(y=>{var p=image.GetPixel(x,y);return (p.R+p.G+p.B)/3;})).OrderBy(v=>v).ToArray();
            int median=brightness[brightness.Length/2];
            if(ThemePalette.IsLightMode?median<120:median>165)
                throw new Exception("Dropdown rendered wrong color: "+combo.Text+" "+median);
        }
    }

    private static double Contrast(Color fg, Color bg)
    {
        static double Linear(byte channel)
        { double v=channel/255.0;return v<=0.04045?v/12.92:Math.Pow((v+0.055)/1.055,2.4); }
        static double L(Color c)=>0.2126*Linear(c.R)+0.7152*Linear(c.G)+0.0722*Linear(c.B);
        double a=L(fg),b=L(bg);
        return (Math.Max(a,b)+0.05)/(Math.Min(a,b)+0.05);
    }

    private static void CheckButtonContrast(Button button,string theme)
    {
        foreach(var fill in new[]{button.BackColor,button.FlatAppearance.MouseOverBackColor,button.FlatAppearance.MouseDownBackColor})
            if(Contrast(button.ForeColor,fill)<4.5)
                throw new Exception($"Low contrast {theme} {button.Tag}: {Contrast(button.ForeColor,fill):0.00}");
    }

    private static void CheckLabelFits(Label label)
    {
        if(!label.Visible||string.IsNullOrEmpty(label.Text))return;
        var size=TextRenderer.MeasureText(label.Text,label.Font,new Size(Math.Max(1,label.ClientSize.Width-2),32767),
            TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.TextBoxControl);
        if(size.Height>label.ClientSize.Height+3)throw new Exception("Label clipped: "+label.Text+" "+size+" / "+label.ClientSize);
    }

    private static int CheckManagedActionRows(Control root)
    {
        int count=0;
        foreach(var row in Descendants(root).OfType<FlowLayoutPanel>().Where(r=>r.Visible&&ActionRowLayout.IsManaged(r)))
        {
            int gap=Math.Max(1,(int)Math.Round(6*row.DeviceDpi/96d)-1);
            CheckActionRow(row,gap,gap);count++;
        }
        return count;
    }
    private static void CheckActionRow(FlowLayoutPanel row,int hGap,int vGap)
    {
        var items=row.Controls.Cast<Control>().Where(c=>c.Visible&&(c is Button or TextBoxBase or ComboBox or NumericUpDown or DateTimePicker)).ToArray();
        foreach(var c in items)
        {
            if(c.Left<0||c.Top<0||c.Right>row.ClientSize.Width+1||c.Bottom>row.ClientSize.Height+1)
                throw new Exception($"Action row {row.Name} clipped '{c.Text}' bounds={c.Bounds} row={row.ClientSize}");
            if(c is Button b)
            {
                var text=TextRenderer.MeasureText(b.Text,b.Font,Size.Empty,TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
                if(text.Width>b.ClientSize.Width-4||text.Height>b.ClientSize.Height)throw new Exception("Action label clipped: "+b.Text);
            }
        }
        for(int i=0;i<items.Length;i++)for(int j=i+1;j<items.Length;j++)
        {
            var a=items[i];var b=items[j];var overlap=Rectangle.Intersect(a.Bounds,b.Bounds);
            if(overlap.Width>0&&overlap.Height>0)throw new Exception($"Action controls overlap in {row.Name}: {a.Text} / {b.Text}");
            bool sameLine=a.Bottom>b.Top&&b.Bottom>a.Top;
            if(sameLine)
            {
                int gap=Math.Max(a.Left,b.Left)-Math.Min(a.Right,b.Right);
                if(gap<hGap)throw new Exception($"Action horizontal gap {gap}<{hGap} in {row.Name}: {a.Text} / {b.Text}");
                if(a is Button&&b is Button&&Math.Abs(a.Top-b.Top)>2)throw new Exception("Action buttons not aligned: "+row.Name);
            }
            else if(a.Right>b.Left&&b.Right>a.Left)
            {
                int gap=Math.Max(a.Top,b.Top)-Math.Min(a.Bottom,b.Bottom);
                if(gap<vGap)throw new Exception($"Action vertical gap {gap}<{vGap} in {row.Name}: {a.Text} / {b.Text}");
            }
        }
    }
    private static void CheckDialogGeometry(Control root)
    {
        foreach(var control in Descendants(root).Where(c=>c.Visible&&(c is Button or Label)))
        {
            if(control.Parent is null||control.Right>control.Parent.ClientSize.Width+1||control.Bottom>control.Parent.ClientSize.Height+1||
               control.Left<0||control.Top<0)throw new Exception("Dialog control clipped: "+control.Text);
            if(control is Label label)CheckLabelFits(label);
            if(control is Button b)
            {
                var text=TextRenderer.MeasureText(b.Text,b.Font,Size.Empty,TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
                if(text.Width>b.ClientSize.Width-4||text.Height>b.ClientSize.Height)
                    throw new Exception("Dialog button text clipped: "+b.Text);
                if(b.Enabled&&((b.Tag as string) is "btn-primary" or "btn-danger"))CheckButtonContrast(b,ThemePalette.CurrentMode.ToString());
            }
        }
    }

    private static void CheckRoundedControls(Control root)
    {
        foreach (var control in Descendants(root).Where(c => c.Visible && RoundedChrome.IsInteractive(c)
                     && c.Width >= 12 && c.Height >= 12))
        {
            bool internalChild = false;
            for (var parent = control.Parent; parent != null; parent = parent.Parent)
                if (parent is DataGridView or ComboBox or NumericUpDown)
                {
                    internalChild = true;
                    break;
                }
            if (internalChild || RoundedChrome.IsFullButtonPainted(control)) continue;
            if (control.Region == null || control.Region.IsVisible(0, 0)
                || !control.Region.IsVisible(control.Width / 2, control.Height / 2))
                throw new Exception("Missing rounded geometry: " + control.GetType().Name + " " + control.Text);
        }
    }

    private static IEnumerable<Control> Descendants(Control c)
    {
        yield return c;
        foreach (Control child in c.Controls)
            foreach (var item in Descendants(child)) yield return item;
    }
}
