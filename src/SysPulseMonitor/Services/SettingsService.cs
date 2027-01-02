using System.Diagnostics;
using System.Text.Json;
using Microsoft.Win32;
using SysPulseMonitor.Models;

namespace SysPulseMonitor.Services;

public static class SettingsService
{
    private const string UninstallRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SysPulseMonitorTEST";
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
    public static string LoadWarningText(bool vi)=>_writesBlocked?(vi?"Không đọc được cấu hình. Đã khóa ghi để bảo toàn dữ liệu.":"Settings could not be read. Writes are blocked to protect data."):(vi?"Không đọc được cấu hình. Đã giữ bản lỗi để khôi phục.":"Settings could not be read. A recovery copy was preserved.");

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
        {
            // Install migration only, current user's saved opt-in; never from imported backup.
            bool migrated = false;
            if (!result.LegacyStartupMigrationHandled && !_writesBlocked && IsProtectedInstalledExecutable())
            {
                try
                {
                    using var marker=Registry.LocalMachine.OpenSubKey(UninstallRegistryKey);
                    if (marker?.GetValue("RetiredLegacyStartupTask") is int n && n==1)
                    {
                        if (result.StartWithWindows && !IsStartWithWindowsEnabled())
                            ApplyStartWithWindows(true,result.StartMinimized);
                        result.LegacyStartupMigrationHandled=true;
                        migrated=true;
                    }
                }
                catch { }
            }
            result.StartWithWindows = IsStartWithWindowsEnabled();
            if (migrated) Save(result);
        }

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
        s.UsageBreakMinutes = Math.Clamp(s.UsageBreakMinutes,20,120);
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

        return false;
    }

    /// <summary>Automatic request only for the installer payload under Program Files, not Portable.</summary>
    public static bool IsProtectedInstalledExecutable()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var identity=System.Security.Principal.WindowsIdentity.GetCurrent();
            if (new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator)) return false;
            string exe=Path.GetFullPath(Environment.ProcessPath ?? "");
            string baseDir=Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            using var key=Registry.LocalMachine.OpenSubKey(UninstallRegistryKey);
            string? location=key?.GetValue("InstallLocation") as string;
            if (string.IsNullOrEmpty(location) || !exe.StartsWith(baseDir,StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(exe,Path.Combine(Path.GetFullPath(location),"SysPulseMonitor.TEST.exe"),StringComparison.OrdinalIgnoreCase))
                return false;
            for (string? path=exe; path!=null && path.StartsWith(baseDir,StringComparison.OrdinalIgnoreCase); path=Path.GetDirectoryName(path))
                if ((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0) return false;
            return true;
        }
        catch { return false; }
    }

    public static bool ApplyStartWithWindows(bool enable, bool startMinimized)
    {
        if (!OperatingSystem.IsWindows()) return false;
        string exePath = Environment.ProcessPath ?? Application.ExecutablePath;
        if (string.IsNullOrWhiteSpace(exePath)) return false;
        // Normal-user startup only; no elevated scheduled task creation.
        return TryConfigureRegistryRun(enable,exePath,startMinimized ? "--minimized" : "");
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
