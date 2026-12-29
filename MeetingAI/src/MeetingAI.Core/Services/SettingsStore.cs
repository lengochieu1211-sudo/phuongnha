using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MeetingAI.Core.Models;

namespace MeetingAI.Core.Services;

public sealed class SettingsStore
{
    private const string DpapiPrefix = "dpapi:";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly string _settingsPath;
    private readonly string _root;
    private readonly bool _portablePaths;
    private readonly object _lock = new();
    private AppSettings _current;

    public SettingsStore(string? baseDirectory = null, bool portablePaths = false)
    {
        var dir = Path.GetFullPath(baseDirectory ?? GetDefaultAppDataDirectory());
        _root = dir; _portablePaths = portablePaths;
        Directory.CreateDirectory(dir);
        _settingsPath = Path.Combine(dir, "settings.json");
        _current = LoadFromDisk();
    }

    public static string GetDefaultAppDataDirectory()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".meetingai");
        }
        return Path.Combine(localAppData, "MeetingAI");
    }

    public AppSettings GetSnapshot()
    {
        lock (_lock)
        {
            var json = JsonSerializer.Serialize(_current, JsonOptions);
            var clone = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            clone.EnsureAllProvidersExist();
            return clone;
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.EnsureAllProvidersExist();

        lock (_lock)
        {
            var candidate = Clone(settings);
            // A stale settings form must not reopen a completed first-run guide.
            candidate.QuickGuideCompleted |= _current.QuickGuideCompleted;
            PersistLocked(candidate);
            _current = candidate;
        }
    }

    /// <summary>
    /// Atomically mutates and persists settings under lock so concurrent background actions
    /// (e.g. Whisper model download completion or model list loading) never overwrite user API keys.
    /// </summary>
    public AppSettings Update(Action<AppSettings> mutator)
    {
        ArgumentNullException.ThrowIfNull(mutator);
        lock (_lock)
        {
            var candidate = Clone(_current);
            mutator(candidate);
            candidate.EnsureAllProvidersExist();
            PersistLocked(candidate);
            _current = candidate;
            return Clone(candidate);
        }
    }

    private static AppSettings Clone(AppSettings source)
    {
        var copy = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(source, JsonOptions), JsonOptions) ?? new AppSettings();
        copy.EnsureAllProvidersExist();
        return copy;
    }

    private void PersistLocked(AppSettings settings)
    {
        var toWrite = CloneForPersistence(settings);
        if (_portablePaths && !string.IsNullOrWhiteSpace(toWrite.LocalWhisperModelPath))
        {
            var full = Path.GetFullPath(toWrite.LocalWhisperModelPath);
            if (string.Equals(Path.GetDirectoryName(full), Path.Combine(_root, "models"), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                toWrite.LocalWhisperModelPath = "portable-model:" + Path.GetFileName(full);
        }
        var json = JsonSerializer.Serialize(toWrite, JsonOptions);
        var tempPath = _settingsPath + ".tmp";
        File.WriteAllText(tempPath, json, Encoding.UTF8);
        File.Move(tempPath, _settingsPath, overwrite: true);
    }

    private AppSettings LoadFromDisk()
    {
        try
        {
            if (!File.Exists(_settingsPath))
            {
                var defaults = new AppSettings();
                defaults.EnsureAllProvidersExist();
                return defaults;
            }

            var json = File.ReadAllText(_settingsPath, Encoding.UTF8);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            loaded.EnsureAllProvidersExist();

            foreach (var cfg in loaded.Providers.Values)
            {
                cfg.ApiKey = UnprotectSecret(cfg.ApiKey);
            }
            loaded.CustomSttApiKey = UnprotectSecret(loaded.CustomSttApiKey);
            if (_portablePaths && loaded.LocalWhisperModelPath.StartsWith("portable-model:", StringComparison.Ordinal))
            {
                var name = loaded.LocalWhisperModelPath["portable-model:".Length..];
                loaded.LocalWhisperModelPath = name == Path.GetFileName(name) && !name.Contains('/') && !name.Contains('\\') && name is not ("." or "..") ? Path.Combine(_root, "models", name) : string.Empty;
            }
            return loaded;
        }
        catch
        {
            var defaults = new AppSettings();
            defaults.EnsureAllProvidersExist();
            return defaults;
        }
    }

    private static AppSettings CloneForPersistence(AppSettings source)
    {
        var json = JsonSerializer.Serialize(source, JsonOptions);
        var copy = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        copy.EnsureAllProvidersExist();

        foreach (var cfg in copy.Providers.Values)
        {
            cfg.ApiKey = ProtectSecret(cfg.ApiKey);
        }
        copy.CustomSttApiKey = ProtectSecret(copy.CustomSttApiKey);
        return copy;
    }

    private static string ProtectSecret(string? plainText)
    {
        if (string.IsNullOrEmpty(plainText))
            return string.Empty;

        if (!OperatingSystem.IsWindows())
            return plainText;

        try
        {
            var bytes = Encoding.UTF8.GetBytes(plainText);
            var encrypted = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
            return DpapiPrefix + Convert.ToBase64String(encrypted);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Không thể mã hóa khóa API bằng Windows DPAPI; cài đặt chưa được lưu.", ex);
        }
    }

    private static string UnprotectSecret(string? stored)
    {
        if (string.IsNullOrEmpty(stored))
            return string.Empty;

        if (!stored.StartsWith(DpapiPrefix, StringComparison.Ordinal))
            return stored;

        if (!OperatingSystem.IsWindows())
            return string.Empty;

        try
        {
            var raw = Convert.FromBase64String(stored[DpapiPrefix.Length..]);
            var decrypted = ProtectedData.Unprotect(raw, null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(decrypted);
        }
        catch
        {
            return string.Empty;
        }
    }
}
