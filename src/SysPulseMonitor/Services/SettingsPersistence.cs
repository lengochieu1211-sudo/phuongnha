using System.Text.Json;
using SysPulseMonitor.Models;

namespace SysPulseMonitor.Services;

// Sequence is reserved at the call site, not on the worker. An older queued
// snapshot must never replace a more recent synchronous or asynchronous save.
public sealed class OrderedSettingsWriter
{
    private readonly object _gate = new();
    private long _next, _last;
    public long Reserve() => Interlocked.Increment(ref _next);

    public bool Write(long sequence, string path, string json)
    {
        lock (_gate)
        {
            if (sequence <= _last) return false;
            _last = sequence;
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            AtomicJsonFile.Write(path,json);
            return true;
        }
    }
}

public static class AtomicJsonFile
{
    public static void Write(string path,string json)
    {
        var full=Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var temp=full+".tmp-"+Guid.NewGuid().ToString("N");
        try
        {
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var writer=new StreamWriter(stream,new System.Text.UTF8Encoding(false),leaveOpen:true))
            {writer.Write(json);writer.Flush();stream.Flush(true);}
            File.Move(temp,full,overwrite:true);
        }
        finally{try{if(File.Exists(temp))File.Delete(temp);}catch{}}
    }
    public static string PreserveCorrupt(string path)
    {
        var backup=path+".corrupt-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")+".bak";
        File.Copy(path,backup,overwrite:false);
        return backup;
    }
}
public static class RestoreTransaction
{
    // Settings and reminders are separate files. Preserve a pre-restore recovery copy
    // at the caller; restore settings if the atomic reminder commit fails.
    public static void Apply(AppSettings oldSettings,AppSettings nextSettings,IEnumerable<ReminderItem> nextReminders,
        Action<AppSettings> writeSettings,Action<IEnumerable<ReminderItem>> writeReminders)
    {
        writeSettings(nextSettings);
        try{writeReminders(nextReminders);}
        catch(Exception original)
        {
            try{writeSettings(oldSettings);}
            catch(Exception rollback){throw new IOException("Restore failed and settings rollback failed; use the pre-restore recovery backup.",new AggregateException(original,rollback));}
            throw new IOException("Restore failed; previous settings retained.",original);
        }
    }
}

public sealed class BackupBundle
{
    public string SchemaVersion { get; set; } = "1.0";
    public DateTime ExportedAt { get; set; } = DateTime.Now;
    public AppSettings Settings { get; set; } = AppSettings.CreateDefault();
    public List<ReminderItem> Reminders { get; set; } = new();
}

public static class BackupValidator
{
    public static BackupBundle Parse(string json, JsonSerializerOptions options)
    {
        // Do not deserialize an unrelated/partial JSON object into default
        // settings and then overwrite the user's actual configuration.
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid backup / File sao lưu không hợp lệ.");
        var required = new Dictionary<string, JsonValueKind>(StringComparer.OrdinalIgnoreCase)
        {
            ["SchemaVersion"] = JsonValueKind.String,
            ["Settings"] = JsonValueKind.Object,
            ["Reminders"] = JsonValueKind.Array
        };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in doc.RootElement.EnumerateObject())
        {
            if (!required.TryGetValue(property.Name, out var kind)) continue;
            if (property.Value.ValueKind != kind || !seen.Add(property.Name))
                throw new InvalidDataException("Invalid backup fields / Trường sao lưu không hợp lệ.");
            if (property.Name.Equals("Settings", StringComparison.OrdinalIgnoreCase))
            {
                var settingsFields = new HashSet<string>(property.Value.EnumerateObject().Select(x => x.Name),
                    StringComparer.OrdinalIgnoreCase);
                if (!settingsFields.Contains("Language") || !settingsFields.Contains("ThemeMode")
                    || !settingsFields.Contains("RefreshIntervalMs"))
                    throw new InvalidDataException("Incomplete settings / Cấu hình sao lưu thiếu dữ liệu.");
            }
            if (property.Name.Equals("SchemaVersion", StringComparison.OrdinalIgnoreCase)
                && property.Value.GetString() != "1.0")
                throw new InvalidDataException("Unsupported backup version / Phiên bản sao lưu chưa hỗ trợ.");
        }
        if (seen.Count != required.Count)
            throw new InvalidDataException("Incomplete backup / File sao lưu thiếu dữ liệu.");
        var bundle = JsonSerializer.Deserialize<BackupBundle>(json, options)
            ?? throw new InvalidDataException("Invalid backup / File sao lưu không hợp lệ.");
        ValidateReminders(bundle.Reminders);
        return bundle;
    }
    public static void ValidateReminders(IEnumerable<ReminderItem> reminders)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in reminders)
        {
            if (item is null || string.IsNullOrWhiteSpace(item.Id) || !ids.Add(item.Id)
                || !Enum.IsDefined(item.ScheduleType) || item.Hour is < 0 or > 23
                || item.Minute is < 0 or > 59 || item.Day is < 1 or > 31
                || item.Month is < 1 or > 12 || item.Year is < 1 or > 9999)
                throw new InvalidDataException("Invalid reminder / Nhắc nhở không hợp lệ hoặc trùng mã.");
        }
    }
}
