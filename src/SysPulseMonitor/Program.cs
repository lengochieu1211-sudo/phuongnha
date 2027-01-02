using System.Diagnostics;
using SysPulseMonitor.Models;
using SysPulseMonitor.Native;
using SysPulseMonitor.Services;
using SysPulseMonitor.UI;

namespace SysPulseMonitor;

internal static class Program
{
    private const string MutexName = "Local\\SysPulseMonitor_SingleInstance_v2";
    private const string WakeEventName = "Local\\SysPulseMonitor_ShowWindow_v2";

    private static bool ReadDialogLanguage()
    {
        try
        {
            string path=SettingsService.SettingsPath;
            if(!File.Exists(path)||new FileInfo(path).Length>1024*1024)return true;
            using var doc=System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            foreach(var property in doc.RootElement.EnumerateObject())
                if(property.Name.Equals("Language",StringComparison.OrdinalIgnoreCase)&&property.Value.ValueKind==System.Text.Json.JsonValueKind.String)
                    return !string.Equals(property.Value.GetString(),"en",StringComparison.OrdinalIgnoreCase);
        }
        catch{}
        return true;
    }
    private static string LogDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SysPulseMonitor-TEST");

    [STAThread]
    private static void Main(string[] args)
    {
        // Packaging check only: no UI, hardware access, elevation or install.
        if (args.Length == 1 && args[0] == "--verify-driver-package")
        {
            Environment.ExitCode = PawnIoInstaller.VerifyEmbedded() ? 0 : 3;
            return;
        }
        if (args.Length == 1 && args[0] == "--verify-voice-compact")
        {
            Environment.ExitCode = BundledVietnameseVoice.VerifyCompactManifest() ? 0 : 3;
            return;
        }
        if (args.Length == 1 && args[0] == "--verify-voice-package")
        {
            Environment.ExitCode = BundledVietnameseVoice.VerifyEmbedded() ? 0 : 3;
            return;
        }
        if (args.Length == 1 && args[0] == "--verify-voice-offline")
        {
            Environment.ExitCode = BundledVietnameseVoice.VerifyPackagedInferenceAsync().GetAwaiter().GetResult() ? 0 : 4;
            return;
        }
        if (ElevatedSensorBridge.IsWorkerCommand(args))
        {
            ElevatedSensorBridge.RunWorkerAsync(args).GetAwaiter().GetResult();
            return;
        }
        WriteStartupLog("Launch started.");

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => HandleFatalException("UI Thread Exception", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            HandleFatalException("Unhandled AppDomain Exception", e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString()));

        bool waitExit = args.Any(a => a.Equals("--wait-exit", StringComparison.OrdinalIgnoreCase));
        Mutex? mutex = null;
        bool isNewInstance = true;
        try
        {
            int attempts = waitExit ? 25 : 1;
            for (int i = 0; i < attempts; i++)
            {
                mutex?.Dispose();
                mutex = new Mutex(true, MutexName, out isNewInstance);
                if (isNewInstance) break;
                if (i < attempts - 1) Thread.Sleep(150);
            }
        }
        catch (Exception ex)
        {
            WriteStartupLog($"Mutex warning (continuing): {ex.Message}");
            isNewInstance = true;
        }

        if (!isNewInstance)
        {
            WriteStartupLog("Existing instance detected — signaling ShowWindow event.");
            try
            {
                using var wake = EventWaitHandle.OpenExisting(WakeEventName);
                wake.Set();
            }
            catch
            {
                MessageBox.Show(
                    ReadDialogLanguage()?"SysPulse Monitor đang chạy. Kiểm tra khay hệ thống hoặc thanh tác vụ.":"SysPulse Monitor is already running. Check the system tray or taskbar.",
                    "SysPulse Monitor",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            mutex?.Dispose();
            return;
        }

        try
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool startMinimizedArg = args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
            var settings = SettingsService.Load();
            ThemePalette.ApplyTheme(settings.ThemeMode);
            WriteStartupLog("Settings and theme initialized.");

            using var wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName);
            using var context = new SysPulseAppContext(settings, startMinimizedArg || settings.StartMinimized, wakeEvent);
            WriteStartupLog("Entering Application.Run message loop.");
            Application.Run(context);
        }
        catch (Exception ex)
        {
            HandleFatalException("Startup Crash", ex);
        }
        finally
        {
            try { mutex?.ReleaseMutex(); } catch { }
            mutex?.Dispose();
        }
    }

    internal static void WriteStartupLog(string message)
    {
        try
        {
            Directory.CreateDirectory(LogDir);
            string logFile = Path.Combine(LogDir, "startup.log");
            if (File.Exists(logFile) && new FileInfo(logFile).Length > 256 * 1024)
                File.WriteAllText(logFile, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [Log rotated]{Environment.NewLine}");
            File.AppendAllText(logFile, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}{Environment.NewLine}");
        }
        catch { }
    }

    private static void HandleFatalException(string context, Exception ex)
    {
        string logPath = Path.Combine(LogDir, "crash.log");
        try
        {
            Directory.CreateDirectory(LogDir);
            File.AppendAllText(logPath,
                $"=== [{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {context} ==={Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch { }

        try
        {
            bool vi=ReadDialogLanguage();
            MessageBox.Show(
                (vi?"SysPulse Monitor gặp lỗi. ":"SysPulse Monitor encountered an error. ")+FormattingHelper.OperationErrorLabel(ex,vi)+(vi?$"\nNhật ký kỹ thuật: {logPath}":$"\nTechnical log: {logPath}"),
                vi?"SysPulse Monitor — Lỗi":"SysPulse Monitor — Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
        catch { }
    }

    internal static void RestartAsAdministrator(Action exitCurrent)
    {
        try
        {
            string? exe = Environment.ProcessPath ?? Application.ExecutablePath;
            if (string.IsNullOrWhiteSpace(exe)) return;

            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                Verb = "runas"
            };
            psi.ArgumentList.Add("--wait-exit");
            Process.Start(psi);
            exitCurrent();
        }
        catch
        {
            // User cancelled UAC prompt — stay running normally
        }
    }
}

internal sealed class SysPulseAppContext : ApplicationContext
{
    private readonly AppSettings _settings;
    private readonly HardwareMonitorService _monitor;
    private readonly HardwareBaselineMonitor _baseline;
    private readonly ElevatedSensorBridge _sensorBridge = new();
    private DateTime _lastCsvTimestamp = DateTime.MinValue;
    private DateTime? _lastEvaluatedTimestamp;
    private readonly ReminderService _reminders;
    private readonly CsvLoggerService _csvLogger;
    private readonly JarvisAssistantService _jarvisBrain;
    private readonly JarvisVoiceService _jarvisVoice;
    private readonly MainForm _mainForm;
    private readonly FloatingOverlayForm _floatingForm;
    private readonly TaskbarOverlayForm _taskbarForm;
    private readonly MiniLunarPopupForm _miniLunarForm;
    private readonly JarvisFloatingOrbForm _jarvisOrb;
    private readonly JarvisHudForm _jarvisHud;
    private readonly TrayIconManager _trayManager;
    private readonly System.Windows.Forms.Timer _pollTimer;
    private readonly System.Windows.Forms.Timer _reminderTimer;
    private readonly CancellationTokenSource _wakeCts = new();
    private bool _isPolling;
    private bool _initialHardwareDone;
    private readonly SensorAccessLaunchGate _sensorLaunchGate = new();
    private readonly bool _rememberSensorAtLaunch;
    private readonly bool _protectedInstallAtLaunch;
    private bool _exiting;
    private SystemToolsForm? _systemTools;
    private readonly UsageHabitTracker _usageTracker=new();
    private readonly OrderedSettingsWriter _usageWriter=new();
    private UsageHabitView _usageView=UsageHabitView.Off;
    private bool _usageLoaded,_usageStorageBlocked;
    private long _usageLastSave;
    private string UsagePath=>Path.Combine(SettingsService.SettingsDirectory,"usage-days-v1.json");
    private HardwareSnapshot SnapshotWithUsage()
    {
        var snap=_monitor.LatestSnapshot;
        snap.UsageHabit=_settings.EnableUsageHabits?_usageView:UsageHabitView.Off;
        return snap;
    }
    private void SaveUsage(bool immediate=false)
    {
        if(!_usageLoaded||_usageStorageBlocked)return;
        long tick=Environment.TickCount64;
        if(!immediate&&tick-_usageLastSave<300000)return;
        _usageLastSave=tick;
        string json=System.Text.Json.JsonSerializer.Serialize(_usageTracker.Days(DateTime.Today));
        long sequence=_usageWriter.Reserve();
        void Write(){try{_usageWriter.Write(sequence,UsagePath,json);}catch(Exception ex){Program.WriteStartupLog("Usage totals save: "+ex.GetType().Name);}}
        if(immediate)Write();else _=Task.Run(Write);
    }
    private void TickUsage()
    {
        if(!_settings.EnableUsageHabits)
        {
            if(_usageView.Enabled)SaveUsage(true);
            _usageTracker.ResetInterval();_usageView=UsageHabitView.Off;
            SnapshotWithUsage();return;
        }
        if(!_usageLoaded)
        {
            _usageLoaded=true;
            try
            {
                if(File.Exists(UsagePath))
                {
                    if(new FileInfo(UsagePath).Length>32768)throw new InvalidDataException("Usage file too large");
                    var days=System.Text.Json.JsonSerializer.Deserialize<UsageDay[]>(File.ReadAllText(UsagePath));
                    if(days==null||days.Length>31)throw new InvalidDataException("Invalid usage totals");
                    _usageTracker.Import(days,DateTime.Today);
                }
            }
            catch(Exception ex){_usageStorageBlocked=true;Program.WriteStartupLog("Usage totals preserved: "+ex.GetType().Name);}
        }
        var snap=_monitor.LatestSnapshot;
        // Use only current, verified thermal observation; no historical or fabricated sensor values.
        bool? hot=SensorBridgeProtocol.IsFreshSample(snap.Timestamp,DateTime.UtcNow)&&snap.CpuThermal is {Valid:true} thermal
            ? thermal.Level>=2 : null;
        long tick=Environment.TickCount64;
        _usageView=_usageTracker.Observe(true,DateTime.Now,tick,UsageInputProbe.ReadIdleSeconds(),hot,_settings.UsageBreakMinutes);
        SnapshotWithUsage();
        SaveUsage();
        if(_usageView.BreakDue&&_settings.EnableUsageBreakReminder&&_settings.JarvisProactiveAlerts)
        {
            _usageTracker.MarkReminder(tick);
            bool vi=_settings.UseJarvisVietnamese;
            int mins=(int)(_usageView.ContinuousSeconds/60);
            string title=vi?"Đến lúc nghỉ ngơi":"Time for a break";
            string detail=vi?$"Đã có khoảng {mins} phút tương tác trong phiên này. Hãy nhìn xa, đứng lên và nghỉ 5–10 phút."
                :$"About {mins} minutes of interaction in this interval. Look away, stand up and take a 5–10 minute break.";
            var alert=new JarvisSentinelAlert("usage-break",title,detail,vi?detail:"",vi?"":detail,JarvisSeverity.Info,
                new(){new(vi?"Xem thói quen":"View habits",JarvisActionType.OpenWorkloadTools,1)});
            _jarvisHud.PushSentinelAlert(alert,speakNow:true);
            if(!_jarvisHud.Visible){_jarvisOrb.SetUnreadAlert(true);_trayManager.ShowBalloon("Pulse — "+title,detail,false);}
        }
    }
    private DateTime? _ownHighSince, _lastOwnSample;
    private bool _ownLoadAdvised;
    private string? _lastPersistenceNotice;

    public SysPulseAppContext(AppSettings settings, bool startMinimized, EventWaitHandle wakeEvent)
    {
        _settings = settings;
        _rememberSensorAtLaunch = settings.RememberSensorAccess;
        _protectedInstallAtLaunch = SettingsService.IsProtectedInstalledExecutable();
        _monitor = new HardwareMonitorService();
        _baseline = new HardwareBaselineMonitor(Path.Combine(SettingsService.SettingsDirectory,"hardware-baseline-v1.json"),HardwareIdentityProbe.Read);
        _reminders = new ReminderService();
        _reminders.Load();
        _csvLogger = new CsvLoggerService();
        _jarvisBrain = new JarvisAssistantService();
        _jarvisVoice = new JarvisVoiceService();

        _mainForm = new MainForm(
            _settings,
            _monitor,
            _reminders,
            _csvLogger,
            _jarvisVoice,
            OnSettingsChanged,
            OnThemeChanged,
            ShowReminderNotification,
            ToggleJarvisHud,
            BeginElevatedSensorAccess,
            ExitApplication,_baseline);
        _mainForm.SystemToolsRequested=()=>OpenSystemTools(0);

        _miniLunarForm = new MiniLunarPopupForm(
            _settings,
            _reminders,
            () => _mainForm.OpenCalendarTab());

        _floatingForm = new FloatingOverlayForm(
            _settings,
            () => _mainForm.RestoreAndFocus(),
            () => _miniLunarForm.ShowNearTaskbar(),
            OnSettingsChanged);

        _taskbarForm = new TaskbarOverlayForm(
            _settings,
            () => _mainForm.RestoreAndFocus(),
            () => _miniLunarForm.ShowNearTaskbar(),
            OnSettingsChanged);

        _jarvisHud = new JarvisHudForm(
            _settings,
            _jarvisBrain,
            _jarvisVoice,
            SnapshotWithUsage,
            _reminders,
            ExecuteJarvisAction,
            OnSettingsChanged);

        _jarvisOrb = new JarvisFloatingOrbForm(
            _settings,
            onToggleHud: ToggleJarvisHud,
            onQuickVoiceBrief: () =>
            {
                if (!_jarvisHud.Visible && _jarvisOrb is not null)
                    _jarvisHud.ShowAnchoredNear(_jarvisOrb.Location, _jarvisOrb.Size);
                _jarvisHud.SpeakQuickBriefing();
            },
            onSettingsChanged: OnSettingsChanged);

        // Reflect live voice/mic state on floating Pulse orb
        _jarvisVoice.SpeakingStateChanged += speaking => SafeMainInvoke(() => _jarvisOrb.SetVoiceState(speaking, _jarvisVoice.IsListening));
        _jarvisVoice.ListeningStateChanged += listening => SafeMainInvoke(() => _jarvisOrb.SetVoiceState(_jarvisVoice.IsSpeaking, listening));
        _jarvisVoice.AudioLevelChanged += level => SafeMainInvoke(() => _jarvisOrb.SetVoiceState(_jarvisVoice.IsSpeaking, _jarvisVoice.IsListening, level));

        _trayManager = new TrayIconManager(
            _settings,
            onOpenMain: () => _mainForm.RestoreAndFocus(),
            onOpenMiniLunar: () => _miniLunarForm.ShowNearTaskbar(),
            onToggleJarvisHud: ToggleJarvisHud,
            onToggleJarvisOrb: () =>
            {
                _settings.ShowJarvisOrb = !_settings.ShowJarvisOrb;
                SettingsService.Save(_settings);
                OnSettingsChanged();
            },
            onToggleFloating: () =>
            {
                _settings.ShowFloatingOverlay = !_settings.ShowFloatingOverlay;
                SettingsService.Save(_settings);
                OnSettingsChanged();
            },
            onToggleTaskbar: () =>
            {
                _settings.ShowTaskbarOverlay = !_settings.ShowTaskbarOverlay;
                SettingsService.Save(_settings);
                OnSettingsChanged();
            },
            onExit: ExitApplication, onSystemTools:()=>OpenSystemTools(0));
        _baseline.ChangeDetected+=count=>
        {
            if(_exiting)return;
            bool vi=_settings.IsVietnamese;
            string title=vi?"Phần cứng khác mốc đã lưu":"Hardware differs from saved baseline";
            string detail=vi?$"{count} thay đổi qua hai lần quét. Mở Kiểm tra máy để đối chiếu; có thể do nâng cấp, cấu hình hoặc trình điều khiển.":$"{count} differences across two scans. Open Diagnostics to review; upgrades, configuration or drivers may explain changes.";
            _trayManager.ShowBalloon(title,detail,true);
        };


        if(!string.IsNullOrWhiteSpace(SettingsService.LoadWarning))
            {Program.WriteStartupLog(SettingsService.LoadWarning);_trayManager.ShowBalloon("SysPulse",SettingsService.LoadWarningText(_settings.IsVietnamese),true);}
        if(!string.IsNullOrWhiteSpace(_reminders.LoadWarning))
            {Program.WriteStartupLog(_reminders.LoadWarning);_trayManager.ShowBalloon("SysPulse",_reminders.LoadWarningText(_settings.IsVietnamese),true);}

        _pollTimer = new System.Windows.Forms.Timer
        {
            Interval = Math.Clamp(_settings.RefreshIntervalMs, 500, 10000)
        };
        _pollTimer.Tick += async (_, _) => await PollOnceAsync();
        // Separate wall-clock reminders from hardware initialization, UAC and stalled drivers.
        _reminderTimer = new System.Windows.Forms.Timer { Interval = 5000 };
        _reminderTimer.Tick += (_, _) => EvaluateScheduledReminders();
        _reminderTimer.Start();

        // Ensure Win32 handle exists for global hotkeys, wake-up listener & BeginInvoke
        _ = _mainForm.Handle;
        _mainForm.Activated += (_,_) => { TryPrepareVoiceAfterUiOpened(); TryRememberedSensorAccess(); };
        if (!startMinimized)
        {
            _mainForm.Show();
            _mainForm.BringToFront();
            _mainForm.Activate();
        }

        // Background wake-up listener: clicking Desktop shortcut again immediately restores MainForm
        _ = Task.Run(() =>
        {
            var handles = new WaitHandle[] { wakeEvent, _wakeCts.Token.WaitHandle };
            while (!_exiting && !_wakeCts.IsCancellationRequested)
            {
                int signaled = WaitHandle.WaitAny(handles);
                if (signaled != 0) break;
                try
                {
                    if (!_exiting && _mainForm.IsHandleCreated)
                        _mainForm.BeginInvoke(() => _mainForm.RestoreAndFocus());
                }
                catch { }
            }
        });

        _ = Task.Run(() =>
        {
            try
            {
                _monitor.Initialize();
                var initial = _monitor.Poll();
                if (!_exiting && _mainForm.IsHandleCreated)
                {
                    _mainForm.BeginInvoke(() =>
                    {
                        if (_exiting) return;
                        _initialHardwareDone = true;
                        if (SensorBridgeProtocol.IsFreshSample(initial.Timestamp, DateTime.UtcNow)) ApplySnapshotToUi(initial);
                        _pollTimer.Start();
                        TryPrepareVoiceAfterUiOpened();
                        TryRememberedSensorAccess();
                    });
                }
            }
            catch (Exception ex)
            {
                Program.WriteStartupLog($"Initial hardware poll warning: {ex.Message}");
                if (!_exiting && _mainForm.IsHandleCreated)
                {
                    _mainForm.BeginInvoke(() =>
                    {
                        if (!_exiting) { _initialHardwareDone=true; _pollTimer.Start(); TryRememberedSensorAccess(); }
                    });
                }
            }
        });
    }

    private void ToggleJarvisHud()
    {
        if (_exiting) return;
        _jarvisOrb.SetUnreadAlert(false);
        _jarvisHud.ToggleAnchoredNear(_jarvisOrb.Location, _jarvisOrb.Size);
    }

    private void OpenSystemTools(int tab,int minutes=0)
    {
        if(_exiting)return;
        if(_systemTools==null || _systemTools.IsDisposed)
            _systemTools=new SystemToolsForm(_settings,SnapshotWithUsage,(title,message,warning)=>_trayManager.ShowBalloon(title,message,warning));
        _systemTools.OpenTools(tab,minutes);
    }

    private void ExecuteJarvisAction(JarvisActionType action, int tabIndex)
    {
        if (_exiting) return;
        switch (action)
        {
            case JarvisActionType.OpenPowerTools: OpenSystemTools(0,tabIndex);break;
            case JarvisActionType.OpenProcessTools: OpenSystemTools(1);break;
            case JarvisActionType.OpenWorkloadTools: OpenSystemTools(2);if(tabIndex==1)_systemTools?.ShowUsageHabits();break;
            case JarvisActionType.OpenTab when tabIndex >= 0:
                _mainForm.OpenTab(tabIndex);
                break;
            case JarvisActionType.SetVoiceOn:
            case JarvisActionType.SetVoiceOff:
            case JarvisActionType.SetFloatingOn:
            case JarvisActionType.SetFloatingOff:
            case JarvisActionType.SetTaskbarOn:
            case JarvisActionType.SetTaskbarOff:
                JarvisAssistantService.ApplyStateAction(action, _settings);
                if (!_settings.JarvisVoiceEnabled) _jarvisVoice.StopSpeaking();
                SettingsService.SaveAsync(_settings);
                OnSettingsChanged();
                break;
            case JarvisActionType.ToggleFloating:
                _settings.ShowFloatingOverlay = !_settings.ShowFloatingOverlay;
                SettingsService.Save(_settings);
                OnSettingsChanged();
                break;
            case JarvisActionType.ToggleTaskbar:
                _settings.ShowTaskbarOverlay = !_settings.ShowTaskbarOverlay;
                SettingsService.Save(_settings);
                OnSettingsChanged();
                break;
            case JarvisActionType.StartCsvLogging:
                if (!_csvLogger.IsLogging) _mainForm.TriggerToggleCsv();
                break;
            case JarvisActionType.StopCsvLogging:
                if (_csvLogger.IsLogging) _mainForm.TriggerToggleCsv();
                break;
            case JarvisActionType.ToggleCsvLogging:
                _mainForm.TriggerToggleCsv();
                break;
            case JarvisActionType.ToggleTheme:
                _mainForm.TriggerToggleTheme();
                break;
            case JarvisActionType.SetThemeDark:
                _mainForm.SetThemeMode(AppThemeMode.Dark);
                break;
            case JarvisActionType.SetThemeLight:
                _mainForm.SetThemeMode(AppThemeMode.Light);
                break;
            case JarvisActionType.SetLiquidGlass:
                _mainForm.SetThemeMode(AppThemeMode.LiquidGlass);
                break;
            case JarvisActionType.SetLiquidGlassDark:
                _mainForm.SetThemeMode(AppThemeMode.LiquidGlassDark);
                break;
            case JarvisActionType.ToggleLanguage:
                _mainForm.TriggerToggleLanguage();
                break;
            case JarvisActionType.SetJarvisVietnamese:
                _settings.JarvisVoiceLanguage = "vi";
                SettingsService.SaveAsync(_settings);
                _jarvisVoice.RefreshInstalledVoices();
                OnSettingsChanged();
                break;
            case JarvisActionType.SetJarvisEnglish:
                _settings.JarvisVoiceLanguage = "en";
                SettingsService.SaveAsync(_settings);
                OnSettingsChanged();
                break;
            case JarvisActionType.OpenWindowsSpeechSettings:
                JarvisVoiceService.OpenWindowsVietnameseVoiceSettings();
                break;
            case JarvisActionType.ToggleVoice:
                _settings.JarvisVoiceEnabled = !_settings.JarvisVoiceEnabled;
                if (!_settings.JarvisVoiceEnabled) _jarvisVoice.StopSpeaking();
                SettingsService.SaveAsync(_settings);
                _jarvisHud.RefreshLocalizedChrome();
                OnSettingsChanged();
                break;
            case JarvisActionType.ExportReport:
                _mainForm.TriggerExportTxt();
                break;
            case JarvisActionType.RunDeadPixelTest:
            case JarvisActionType.RunKeyboardTest:
            case JarvisActionType.RunMouseTest:
                _mainForm.TriggerHardwareTester(action);
                break;
            case JarvisActionType.ElevateAdmin:
                BeginElevatedSensorAccess();
                break;
        }
    }

    private void TryPrepareVoiceAfterUiOpened()
    {
        if (_exiting || !_mainForm.Visible || _mainForm.WindowState==FormWindowState.Minimized || !_mainForm.IsHandleCreated || Win32Api.GetForegroundWindow()!=_mainForm.Handle) return;
        using var id=System.Security.Principal.WindowsIdentity.GetCurrent();
        if (new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator)) return;
        if ((!_jarvisVoice.IsCompactVoiceUpdate && _protectedInstallAtLaunch) || (_settings.UseJarvisVietnamese && _settings.JarvisVietnameseVoiceMode=="bundled"))
            _ = _jarvisVoice.PrepareBundledVoice();
    }

    private void TryRememberedSensorAccess()
    {
        if (_exiting || !_rememberSensorAtLaunch || !_settings.RememberSensorAccess) return;
        bool foreground = _mainForm.Visible && _mainForm.WindowState != FormWindowState.Minimized && _mainForm.IsHandleCreated && Win32Api.GetForegroundWindow()==_mainForm.Handle;
        if (!_initialHardwareDone || !foreground) return;
        if (_sensorLaunchGate.TryConsume(true,true,true,_protectedInstallAtLaunch,_monitor.LatestSnapshot.IsAdministrator,_sensorBridge.IsRunning))
            BeginElevatedSensorAccess();
    }

    private void BeginElevatedSensorAccess()
    {
        if (_exiting || _monitor.LatestSnapshot.IsAdministrator || _sensorBridge.IsRunning) return;
        _sensorLaunchGate.MarkManualAttempt();
        _mainForm.ShowSensorBridgePending();
        // Close local sensor sessions before the elevated sensor reader opens its own.
        _monitor.SuspendLocalForWorker();
        if (!_sensorBridge.Start(_settings.RefreshIntervalMs, reason =>
        {
            if (_exiting) return;
            _monitor.ResumeLocalAfterWorker();
            SafeMainInvoke(() =>
            {
                _mainForm.ShowSensorBridgeFinished(reason);
                if (reason == "cancelled") _trayManager.ShowBalloon("SysPulse", _settings.IsVietnamese ? "Đã hủy quyền đọc cảm biến. Giao diện vẫn chạy bình thường." : "Sensor elevation cancelled; UI remains usable.", false);
                else if (!string.IsNullOrWhiteSpace(reason)) _trayManager.ShowBalloon("SysPulse", _settings.IsVietnamese ? "Không kết nối được tiến trình đọc cảm biến; đã trở lại chế độ thường." : "Sensor reader unavailable; standard mode restored.", true);
            });
        }))
        {
            _monitor.ResumeLocalAfterWorker();
            _mainForm.ShowSensorBridgeFinished("start-failed");
        }
    }

    private readonly ThermalTrendTracker _cpuThermalTrend = new();
    private readonly MemoryPressureTracker _memoryPressureTrend=new();
    private readonly ThermalTrendTracker _gpuThermalTrend = new();
    private readonly ThermalTrendTracker _driveThermalTrend = new();
    private string _lastThermalDriveName="";

    private async Task PollOnceAsync()
    {
        if (_isPolling || _exiting) return;
        int desired=EffectivePollInterval();
        if(_pollTimer.Interval!=desired)_pollTimer.Interval=desired;
        _isPolling = true;
        try
        {
            var result=await Task.Run(()=>{
                HardwareSnapshot? value;
                if (_sensorBridge.IsRunning)
                {
                    var fresh = _sensorBridge.LatestFresh();
                    value = fresh == null ? null : _monitor.AdoptWorkerSnapshot(fresh);
                }
                else value = _monitor.Poll();
                if (value != null && !SensorBridgeProtocol.IsFreshSample(value.Timestamp, DateTime.UtcNow)) value=null;
                bool wasLogging = _csvLogger.IsLogging;
                if (wasLogging && value != null && value.Timestamp != _lastCsvTimestamp)
                {
                    _csvLogger.Append(value);
                    _lastCsvTimestamp = value.Timestamp;
                }
                return (snapshot:value,csvError:wasLogging&&!_csvLogger.IsLogging?_csvLogger.LastWriteError:null);
            });
            if (_exiting) return;
            if(result.csvError!=null)
            {
                _mainForm.UpdateCsvButtonState();
                _trayManager.ShowBalloon(_settings.IsVietnamese?"Ghi CSV bị dừng":"CSV logging stopped",result.csvError,true);
            }
            var snap=result.snapshot;
            if (snap == null || !SensorBridgeProtocol.IsFreshSample(snap.Timestamp, DateTime.UtcNow))
            {
                // Break all continuous intervals, retain valid session history, do not issue stale alerts.
                var missingAt=DateTime.UtcNow;
                _cpuThermalTrend.ObserveUnavailable(missingAt);
                _gpuThermalTrend.ObserveUnavailable(missingAt);
                _driveThermalTrend.ObserveUnavailable(missingAt);
                _memoryPressureTrend.Observe(missingAt,missingAt,null,desired);
                return;
            }
            if (_lastEvaluatedTimestamp == snap.Timestamp) return; // worker may reuse its last sample
            _lastEvaluatedTimestamp = snap.Timestamp;
            if (!_exiting)
            {
                // Both notification paths and the UI consume the same observation.
                var nowUtc=DateTime.UtcNow;
                var sampledUtc=snap.Timestamp.ToUniversalTime();
                snap.MemoryPressure=_memoryPressureTrend.Observe(sampledUtc,nowUtc,snap.Memory,desired);
                snap.CpuThermal=_cpuThermalTrend.Observe(sampledUtc,nowUtc,
                    snap.Cpu.Name+"|"+snap.Cpu.TemperatureSource+"|"+snap.SensorWorkerActive,
                    snap.Cpu.PackageTempC,snap.Cpu.TotalLoadPercent,_settings.TempWarningC,_settings.TempCriticalC,desired);
                var gpu=snap.PrimaryGpu;
                snap.GpuThermal=gpu==null?_gpuThermalTrend.ObserveUnavailable(nowUtc):_gpuThermalTrend.Observe(sampledUtc,nowUtc,gpu.Name+"|"+snap.SensorWorkerActive,
                    gpu.CoreTempC,gpu.CoreLoadPercent,_settings.TempWarningC,_settings.TempCriticalC,desired);
                var drive=snap.Drives.Where(d=>d.TempC is float dt&&float.IsFinite(dt)&&dt>0).OrderByDescending(d=>d.TempC).FirstOrDefault();
                // Track a specific measured drive only; changing the hottest drive never merges temperature histories.
                if(drive!=null)_lastThermalDriveName=drive.Name;
                snap.DriveThermalName=_lastThermalDriveName;
                snap.DriveThermal=drive==null?_driveThermalTrend.ObserveUnavailable(nowUtc):_driveThermalTrend.Observe(sampledUtc,nowUtc,
                    drive.Name+"|"+drive.SerialNumber+"|"+snap.SensorWorkerActive,drive.TempC,drive.ActivityPercent,
                    Math.Max(20f,_settings.DiskTempAlertC-8f),_settings.DiskTempAlertC,desired);
                snap.HardwareBaselineAvailable=_baseline.Baseline!=null;
                snap.HardwareBaselineScanUtc=_baseline.Current?.ScannedUtc;
                snap.HardwareBaselineScanFailed=_baseline.Error!=null;
                snap.HardwareVerifiedKinds=_baseline.Current?.CompleteKinds.ToArray()??Array.Empty<string>();
                snap.HardwareChanges=_baseline.ConfirmedChanges.Select(x=>new HardwareChangeView(x.Kind,x.Change,x.Before?.Display??"",x.After?.Display??"")).ToList();
                ApplySnapshotToUi(snap);
                EvaluateOwnLoad(snap,nowUtc);
                TryRememberedSensorAccess();

                var due = _reminders.EvaluateHardware(DateTime.Now, snap, _settings);
                foreach (var trig in due)
                    ShowReminderNotification(trig);


                // Proactive Pulse Sentinel alerts (with root-cause guidance & spoken warnings)
                var sentinelAlerts = _jarvisBrain.EvaluateProactiveAlerts(snap, _settings, DateTime.UtcNow);
                foreach (var alert in sentinelAlerts)
                {
                    _jarvisHud.PushSentinelAlert(alert, speakNow: true);
                    if (!_jarvisHud.Visible)
                    {
                        _jarvisOrb.SetUnreadAlert(true);
                        if(!ReminderService.HasMatchingHardwareNotification(due,alert.Key))
                            _trayManager.ShowBalloon($"Pulse — {alert.Title}", alert.Message, alert.Severity >= JarvisSeverity.Warning);
                    }
                }
            }
        }
        catch
        {
            // Keep resilient across sleep/resume and driver changes
        }
        finally
        {
            _isPolling = false;
        }
    }

    private void EvaluateScheduledReminders()
    {
        if (_exiting) return;
        try
        {
            _mainForm.RefreshTelemetryAge();
            TickUsage();
            if(_initialHardwareDone)_baseline.Tick(DateTime.UtcNow);
            foreach (var trig in _reminders.EvaluateScheduled(DateTime.Now, _settings))
                ShowReminderNotification(trig);
            var saveError=_reminders.LastPersistenceError??SettingsService.LastPersistenceError;
            if(saveError!=null && saveError!=_lastPersistenceNotice)
            {Program.WriteStartupLog("Persistence: "+saveError);_trayManager.ShowBalloon(_settings.IsVietnamese?"Không lưu được cấu hình/nhắc nhở":"Settings/reminders not saved",_settings.IsVietnamese?"Kiểm tra quyền ghi và dung lượng ổ đĩa. Xem nhật ký kỹ thuật.":"Check write permissions and free space. See the technical log.",true);}
            _lastPersistenceNotice=saveError;
        }
        catch (Exception ex) { Program.WriteStartupLog("Scheduled reminders: "+ex.GetType().Name); }
    }

    private void ShowReminderNotification(TriggeredReminder trig)
    {
        if (_exiting) return;

        _trayManager.ShowBalloon(trig.Title, trig.Message, trig.IsHardwareAlert);

        if (_settings.EnableReminderToasts)
        {
            var toast = new ReminderToastForm(
                trig,
                _settings.IsVietnamese,
                _settings.EnableReminderSound,
                _settings.TaskbarMonitorIndex,
                (id, mins) =>
                {
                    try{_reminders.Snooze(id,mins);}
                    catch(Exception ex){_trayManager.ShowBalloon(_settings.IsVietnamese?"Không lưu được tạm hoãn":"Snooze not saved",FormattingHelper.OperationErrorLabel(ex,_settings.IsVietnamese),true);}
                });
            toast.Show();
        }
    }

    private int EffectivePollInterval()=>WorkloadAdviceService.PollInterval(_settings.RefreshIntervalMs,_settings.EnableEcoBackground,
        (_mainForm.Visible&&_mainForm.WindowState!=FormWindowState.Minimized)||_jarvisHud.Visible||_systemTools?.Visible==true||_mainForm.PerformanceTestRunning,
        _settings.ShowFloatingOverlay||_settings.ShowTaskbarOverlay||_settings.ShowTrayCpuTemp||_settings.ShowTrayGpuTemp||_settings.ShowTrayDiskTemp||_settings.ShowTrayBatteryWear);

    private void EvaluateOwnLoad(HardwareSnapshot snap,DateTime now)
    {
        if(!_settings.JarvisProactiveAlerts)return;
        var sampled=snap.Timestamp.ToUniversalTime();
        if(sampled>now.AddSeconds(2)||now-sampled>TimeSpan.FromSeconds(30)||(_lastOwnSample.HasValue&&(sampled<_lastOwnSample.Value||sampled-_lastOwnSample.Value>TimeSpan.FromSeconds(30))))_ownHighSince=null;
        if(_lastOwnSample==sampled)return;
        _lastOwnSample=sampled;
        if(snap.MonitorCpuPercent is >=5 && sampled<=now.AddSeconds(2)&&now-sampled<=TimeSpan.FromSeconds(30))
        {
            _ownHighSince??=sampled;
            if(!_ownLoadAdvised && sampled-_ownHighSince.Value>=TimeSpan.FromMinutes(2))
            {
                _ownLoadAdvised=true;
                _trayManager.ShowBalloon("SysPulse",_settings.IsVietnamese?"Tiến trình đọc cảm biến SysPulse sử dụng CPU kéo dài. Có thể tăng chu kỳ lấy mẫu hoặc tắt phần hiển thị không cần.":"SysPulse sensor process has sustained CPU use. Consider slower polling or unused overlays.",false);
            }
        }
        else {_ownHighSince=null;if(snap.MonitorCpuPercent is <2)_ownLoadAdvised=false;}
    }

    private void ApplySnapshotToUi(HardwareSnapshot snap)
    {
        if (_mainForm.Visible && _mainForm.WindowState!=FormWindowState.Minimized)
            _mainForm.UpdateSnapshot(snap);
        _floatingForm.UpdateSnapshot(snap, _mainForm.Visible && _mainForm.IsHandleCreated && Win32Api.GetForegroundWindow() == _mainForm.Handle);
        _taskbarForm.UpdateSnapshot(snap);
        _jarvisOrb.UpdateTelemetry(snap, _jarvisBrain.ComputeOrbSeverity(snap, _settings));
        if (_jarvisHud.Visible)
            _jarvisHud.UpdateTelemetry(snap);
        _trayManager.UpdateSnapshot(snap);
    }

    private void OnThemeChanged()
    {
        ThemePalette.ApplyTheme(_settings.ThemeMode);
        _mainForm.ApplyCurrentTheme();
        _floatingForm.ApplyThemeOnly();
        _taskbarForm.ApplyThemeOnly();
        _jarvisOrb.ApplyThemeOnly();
        _jarvisHud.ApplyThemeOnly();
        _systemTools?.ApplyThemeColors();
    }

    private void OnSettingsChanged()
    {
        TryPrepareVoiceAfterUiOpened();
        _pollTimer.Interval = EffectivePollInterval();
        _mainForm.SyncGlobalHotkeys();
        _floatingForm.ApplySettings();
        _taskbarForm.ApplySettings();
        _jarvisOrb.ApplySettings();
        _jarvisHud.RefreshLocalizedChrome();
        _systemTools?.RefreshLanguage();
        _trayManager.RebuildMenus();
        _mainForm.UpdateQuickToggleButtons();

        TickUsage();
        var snap = _monitor.LatestSnapshot;
        ApplySnapshotToUi(snap);
    }

    private void SafeMainInvoke(Action action)
    {
        if (_exiting || !_mainForm.IsHandleCreated || _mainForm.IsDisposed) return;
        try { _mainForm.BeginInvoke(action); } catch { }
    }

    private void ExitApplication()
    {
        if (_exiting) return;
        _exiting = true;
        try { _wakeCts.Cancel(); } catch { }
        _pollTimer.Stop();
        _reminderTimer.Stop();
        _reminderTimer.Dispose();
        SaveUsage(true);
        // Flush the latest UI settings before the process exits.
        SettingsService.Save(_settings);
        _pollTimer.Dispose();
        _systemTools?.Dispose(); // session-only power timer is cancelled on actual exit
        _csvLogger.Dispose();
        _jarvisVoice.Dispose();
        _trayManager.Dispose();
        _jarvisHud.Close();
        _jarvisHud.Dispose();
        _jarvisOrb.Close();
        _jarvisOrb.Dispose();
        _miniLunarForm.Close();
        _miniLunarForm.Dispose();
        _floatingForm.Close();
        _floatingForm.Dispose();
        _taskbarForm.Close();
        _taskbarForm.Dispose();
        _mainForm.ForceClose();
        _mainForm.Dispose();
        _sensorBridge.Dispose();
        _monitor.Dispose();
        _wakeCts.Dispose();
        ExitThread();
    }
}
