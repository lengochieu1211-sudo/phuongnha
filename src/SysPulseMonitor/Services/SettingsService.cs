using System.Diagnostics;
using System.Text.Json;
using Microsoft.Win32;
using SysPulseMonitor.Models;

namespace SysPulseMonitor.Services;

public static class SettingsService
{
    private const string TaskName = "SysPulseMonitorTestAutoStart";
    private const string RegistryRunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string RegistryValueName = "SysPulseMonitorTEST";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static string SettingsDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SysPulseMonitor-TEST");

    public static string SettingsPath => Path.Combine(SettingsDirectory, "settings.json");

    private static bool _writesBlocked;
    public static string? LastPersistenceError { get; private set; }
    public static string? LoadWarning { get; private set; }

    public static AppSettings Load()
    {
        AppSettings result;
        _writesBlocked=false; LastPersistenceError=null;LoadWarning=null;
        try
        {
            if (File.Exists(SettingsPath))
            {
                string json = File.ReadAllText(SettingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded != null)
                {
                    Normalize(loaded);
                    result = loaded;
                }
                else
                {
                    throw new InvalidDataException("Empty settings file");
                }
            }
            else
            {
                result = AppSettings.CreateDefault();
            }
        }
        catch(Exception ex)
        {
            try{LoadWarning="Cấu hình lỗi / Invalid settings, preserved: "+AtomicJsonFile.PreserveCorrupt(SettingsPath);}
            catch{_writesBlocked=true;LoadWarning="Cấu hình lỗi, khóa ghi / Settings writes blocked: "+ex.Message;}
            result=AppSettings.CreateDefault();
        }

        if (OperatingSystem.IsWindows())
            result.StartWithWindows = IsStartWithWindowsEnabled();

        return result;
    }

    public static void Normalize(AppSettings s)
    {
        s.FloatingMetrics ??= new MetricSelection();
        s.TaskbarMetrics ??= new MetricSelection();
        if (!Enum.IsDefined(typeof(AppThemeMode), s.ThemeMode))
            s.ThemeMode = AppThemeMode.Dark;
        s.RefreshIntervalMs = Math.Clamp(s.RefreshIntervalMs, 500, 10000);
        s.FloatingOpacity = Math.Clamp(s.FloatingOpacity, 0.30, 1.0);
        s.FloatingFontSize = Math.Clamp(s.FloatingFontSize, 7.5f, 18f);
        s.TaskbarFontSize = Math.Clamp(s.TaskbarFontSize, 7.0f, 14f);
        s.TempWarningC = Math.Clamp(s.TempWarningC, 45f, 100f);
        s.TempCriticalC = Math.Clamp(s.TempCriticalC, Math.Max(55f, s.TempWarningC + 5f), 110f);
        s.BatteryChargeLimitPercent = Math.Clamp(s.BatteryChargeLimitPercent, 50, 100);
        s.DiskTempAlertC = Math.Clamp(s.DiskTempAlertC, 40f, 95f);
        s.TaskbarMonitorIndex = Math.Max(0, s.TaskbarMonitorIndex);
        s.TaskbarOffsetX = Math.Clamp(s.TaskbarOffsetX, 0, 4000);
        s.JarvisVoiceRate = Math.Clamp(s.JarvisVoiceRate, -4, 4);
        s.JarvisVoiceVolume = Math.Clamp(s.JarvisVoiceVolume, 10, 100);
        s.JarvisOrbSize = Math.Clamp(s.JarvisOrbSize, 56, 96);
        if (s.JarvisVietnameseVoiceMode is not ("windows" or "local" or "bundled")) s.JarvisVietnameseVoiceMode = "bundled";
        if (s.JarvisVoiceLanguage is not ("vi" or "en" or "auto"))
            s.JarvisVoiceLanguage = "vi";
    }

    private static readonly OrderedSettingsWriter Writer = new();

    public static void SaveChecked(AppSettings settings)
    {
        try
        {
            if(_writesBlocked)throw new IOException("Settings writes blocked; preserve original file first.");
            long sequence=Writer.Reserve();
            string json=JsonSerializer.Serialize(settings,JsonOptions);
            if(!Writer.Write(sequence,SettingsPath,json))throw new IOException("Settings save superseded");
            LastPersistenceError=null;
        }
        catch(Exception ex){LastPersistenceError=ex.Message;throw;}
    }
    public static void Save(AppSettings settings)
    {
        try{SaveChecked(settings);}catch{}
    }
    public static void SaveAsync(AppSettings settings)
    {
        try
        {
            if(_writesBlocked)throw new IOException("Settings writes blocked");
            long sequence=Writer.Reserve(); string json=JsonSerializer.Serialize(settings,JsonOptions);
            _=Task.Run(()=>{try{if(Writer.Write(sequence,SettingsPath,json))LastPersistenceError=null;}
                catch(Exception ex){LastPersistenceError=ex.Message;}});
        }
        catch(Exception ex){LastPersistenceError=ex.Message;}
    }

    public static void ExportBackup(string filePath, AppSettings settings, IEnumerable<ReminderItem> reminders)
    {
        var bundle = new BackupBundle
        {
            ExportedAt = DateTime.Now,
            Settings = settings,
            Reminders = reminders.ToList()
        };
        AtomicJsonFile.Write(filePath, JsonSerializer.Serialize(bundle, JsonOptions));
    }

    public static BackupBundle ImportBackup(string filePath)
    {
        string json = File.ReadAllText(filePath);
        var bundle = BackupValidator.Parse(json, JsonOptions);
        Normalize(bundle.Settings);
        return bundle;
    }

    public static bool IsStartWithWindowsEnabled()
    {
        if (!OperatingSystem.IsWindows()) return false;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RegistryRunKey, writable: false);
            if (key?.GetValue(RegistryValueName) is string s && !string.IsNullOrWhiteSpace(s))
                return true;
        }
        catch { }

        try
        {
            var psi = new ProcessStartInfo("schtasks.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("/Query");
            psi.ArgumentList.Add("/TN");
            psi.ArgumentList.Add(TaskName);

            using var proc = Process.Start(psi);
            if (proc != null)
            {
                if (proc.WaitForExit(3000))
                    return proc.ExitCode == 0;
                try { proc.Kill(true); } catch { }
            }
        }
        catch { }

        return false;
    }

    public static bool ApplyStartWithWindows(bool enable, bool startMinimized)
    {
        if (!OperatingSystem.IsWindows()) return false;

        string exePath = Environment.ProcessPath ?? Application.ExecutablePath;
        if (string.IsNullOrWhiteSpace(exePath)) return false;

        string args = startMinimized ? "--minimized" : "";
        bool taskOk = TryConfigureScheduledTask(enable, exePath, args);

        if (!taskOk)
            return TryConfigureRegistryRun(enable, exePath, args);

        // Prevent duplicate startup via both Task Scheduler and HKCU Run
        TryConfigureRegistryRun(false, exePath, args);
        return true;
    }

    private static bool TryConfigureScheduledTask(bool enable, string exePath, string args)
    {
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };

            if (enable)
            {
                string taskCommand = string.IsNullOrEmpty(args) ? $"\"{exePath}\"" : $"\"{exePath}\" {args}";
                psi.ArgumentList.Add("/Create");
                psi.ArgumentList.Add("/TN");
                psi.ArgumentList.Add(TaskName);
                psi.ArgumentList.Add("/TR");
                psi.ArgumentList.Add(taskCommand);
                psi.ArgumentList.Add("/SC");
                psi.ArgumentList.Add("ONLOGON");
                psi.ArgumentList.Add("/RL");
                psi.ArgumentList.Add("HIGHEST");
                psi.ArgumentList.Add("/F");
            }
            else
            {
                psi.ArgumentList.Add("/Delete");
                psi.ArgumentList.Add("/TN");
                psi.ArgumentList.Add(TaskName);
                psi.ArgumentList.Add("/F");
            }

            using var proc = Process.Start(psi);
            if (proc == null) return false;
            if (!proc.WaitForExit(5000))
            {
                try { proc.Kill(true); } catch { }
                return false;
            }
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryConfigureRegistryRun(bool enable, string exePath, string args)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RegistryRunKey, writable: true);
            if (key == null) return false;
            if (enable)
                key.SetValue(RegistryValueName, $"\"{exePath}\" {args}".Trim());
            else
                key.DeleteValue(RegistryValueName, throwOnMissingValue: false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsWindowsLightTaskbar() => ReadPersonalizeFlag("SystemUsesLightTheme");
    public static bool IsWindowsLightAppTheme() => ReadPersonalizeFlag("AppsUseLightTheme");

    private static bool ReadPersonalizeFlag(string valueName)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            object? val = key?.GetValue(valueName);
            if (val is int i) return i == 1;
        }
        catch { }
        return false;
    }
}
