using System.Text;
using System.Text.Json;
using MeetingAI.Core.Models;

namespace MeetingAI.Core.Services;

public sealed record MeetingHistoryEntry(string Id,string Title,DateTimeOffset CreatedAt,MeetingStatus Status,bool SummaryNeedsReview)
{
    public string DetectedApp { get; init; } = "";
    public double DurationSeconds { get; init; }
    public string DurationLabel => TimeSpan.FromSeconds(Math.Max(0, DurationSeconds)).ToString(@"hh\:mm\:ss");
    public string StatusLabel => Status switch
    {
        MeetingStatus.Recorded => "Đã ghi âm",
        MeetingStatus.Transcribing => "Đang nhận diện",
        MeetingStatus.Transcribed => "Đã có lời thoại",
        MeetingStatus.Summarizing => "Đang tóm tắt",
        MeetingStatus.Completed => SummaryNeedsReview ? "Cần kiểm tra" : "Đã tóm tắt",
        _ => "Cần kiểm tra"
    };
}

public sealed class MeetingRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly string _meetingsDir;
    private readonly string _recordingsDir;
    private readonly object _lock = new();
    private readonly bool _portablePaths;

    public string RecordingsDirectory => _recordingsDir;
    public string GetSpeechCheckpointPath(string meetingId) => GetMeetingPath(meetingId) + ".speech-progress";
    public void ClearSpeechCheckpoint(string meetingId)
    {
        var path = GetSpeechCheckpointPath(meetingId);
        foreach (var item in new[] { path, path + ".tmp" })
            try { File.Delete(item); } catch (IOException) { }
    }

    public MeetingRepository(string? baseDirectory = null, bool portablePaths = false)
    {
        var root = Path.GetFullPath(baseDirectory ?? SettingsStore.GetDefaultAppDataDirectory());
        _portablePaths = portablePaths;
        _meetingsDir = Path.Combine(root, "meetings");
        _recordingsDir = Path.Combine(root, "recordings");
        Directory.CreateDirectory(_meetingsDir);
        Directory.CreateDirectory(_recordingsDir);
    }

    public string CreateRecordingFilePath(string? prefix = null)
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        var safePrefix = string.IsNullOrWhiteSpace(prefix) ? "meeting" : SanitizeFileName(prefix);
        return Path.Combine(_recordingsDir, $"{safePrefix}_{stamp}_{Guid.NewGuid():N}.wav");
    }

    // The marker is written durably before WASAPI starts. The same meeting ID is
    // reused on clean stop and restart recovery, so a crash between save and
    // marker cleanup cannot generate duplicate meetings.
    public void BeginPendingRecording(MeetingRecord record)
    {
        var path = record.AudioFilePath ?? throw new ArgumentException("Missing recording path.");
        if (!IsOwnedRecordingPath(path) || !string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(_recordingsDir), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
            || !Path.GetFileName(path).StartsWith("meeting_", StringComparison.Ordinal)
            || !path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Invalid native recording path.");
        lock (_lock)
            WriteDurableJson(path + ".pending.json", SerializeRecord(record));
    }

    public MeetingRecord CompletePendingRecording(MeetingRecord record)
    {
        lock (_lock)
        {
            var saved = Save(record);
            try { File.Delete(record.AudioFilePath + ".pending.json"); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return saved;
        }
    }

    // Call only at process startup after acquiring the single-instance mutex.
    // Never scan or rewrite arbitrary imported WAVs.
    public int RecoverPendingRecordings()
    {
        int recovered = 0;
        lock (_lock)
        {
            foreach (var marker in Directory.EnumerateFiles(_recordingsDir, "meeting_*.wav.pending.json"))
            {
                try
                {
                    var record = DeserializeRecord(File.ReadAllText(marker));
                    var expected = marker[..^".pending.json".Length];
                    if (record == null || string.IsNullOrWhiteSpace(record.Id) ||
                        !string.Equals(record.AudioFilePath, expected, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                        continue;
                    if (GetById(record.Id) != null) { File.Delete(marker); continue; }
                    if (!File.Exists(expected)) continue;
                    var duration = WavUtils.RepairInterruptedNativeRecording(expected);
                    if (duration <= 0) continue;
                    record.DurationSeconds = duration;
                    record.Status = MeetingStatus.Recorded;
                    record.Notes = "Bản ghi được khôi phục sau khi phần mềm đóng đột ngột. Kiểm tra âm thanh cuối bản ghi.";
                    CompletePendingRecording(record);
                    recovered++;
                }
                catch (Exception ex) { AppLogger.Error("Pending recording recovery failed; preserved file", ex); }
            }
        }
        return recovered;
    }

    // Running jobs exist only in process memory. After a crash or forced shutdown,
    // reset interrupted statuses without deleting the WAV, previous transcript,
    // summary or per-chunk speech checkpoint. The next explicit retry can resume.
    public int RecoverInterruptedAiJobs()
    {
        int count = 0;
        lock (_lock)
        {
            foreach (var meeting in ListHistory().Where(m => m.Status is MeetingStatus.Transcribing or MeetingStatus.Summarizing))
            {
                if (Update(meeting.Id, m =>
                {
                    m.Status = !string.IsNullOrWhiteSpace(m.FullTranscript) ? MeetingStatus.Transcribed : MeetingStatus.Recorded;
                    if (!string.IsNullOrWhiteSpace(m.SummaryMarkdown)) m.SummaryNeedsReview = true;
                    m.LastError = m.CanResumePipelineSummary()
                        ? "Lần xử lý trước bị gián đoạn sau khi nhận diện. Chọn Tiếp tục tóm tắt; không nhận diện lại."
                        : "Lần xử lý trước bị gián đoạn. Bản ghi và kết quả đã lưu được giữ lại. Bấm xử lý lại để tiếp tục.";
                }) != null) count++;
            }
        }
        return count;
    }

    private static void WriteDurableJson(string path, string json)
    {
        string temp = path + ".tmp";
        using (var fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            fs.Write(bytes);
            fs.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }

    // Native history holds only metadata; parse one file at a time, never retain every
    // transcript and segment list in memory. Search behavior stays identical to ListAll.
    public IReadOnlyList<MeetingHistoryEntry> ListHistory(string? searchQuery = null, CancellationToken ct = default)
    {
        var list=new List<MeetingHistoryEntry>();
        string[] files;
        lock(_lock) files=Directory.GetFiles(_meetingsDir,"*.json");
        string q=searchQuery?.Trim()??"";
        foreach(var file in files)
        {
            ct.ThrowIfCancellationRequested();
            MeetingRecord? rec;
            try
            {
                lock(_lock) rec=DeserializeRecord(File.ReadAllText(file,Encoding.UTF8));
            }
            catch { continue; }
            if(rec==null)continue;
            if(q.Length!=0&&!rec.Title.Contains(q,StringComparison.OrdinalIgnoreCase)
                &&!rec.FullTranscript.Contains(q,StringComparison.OrdinalIgnoreCase)
                &&!rec.SummaryMarkdown.Contains(q,StringComparison.OrdinalIgnoreCase)
                &&!rec.Notes.Contains(q,StringComparison.OrdinalIgnoreCase)
                &&!rec.DetectedApp.Contains(q,StringComparison.OrdinalIgnoreCase)) continue;
            list.Add(new(rec.Id,rec.Title,rec.CreatedAt,rec.Status,rec.SummaryNeedsReview){DetectedApp=rec.DetectedApp,DurationSeconds=double.IsFinite(rec.DurationSeconds)?rec.DurationSeconds:0});
        }
        ct.ThrowIfCancellationRequested();
        return list.OrderByDescending(x=>x.CreatedAt).ToArray();
    }

    public IReadOnlyList<MeetingRecord> ListAll(string? searchQuery = null)
    {
        lock (_lock)
        {
            var list = new List<MeetingRecord>();
            foreach (var file in Directory.EnumerateFiles(_meetingsDir, "*.json"))
            {
                try
                {
                    var json = File.ReadAllText(file, Encoding.UTF8);
                    var rec = DeserializeRecord(json);
                    if (rec != null)
                    {
                        list.Add(rec);
                    }
                }
                catch
                {
                    // Skip corrupted entries
                }
            }

            if (!string.IsNullOrWhiteSpace(searchQuery))
            {
                var q = searchQuery.Trim();
                list = list.Where(m =>
                    m.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    m.FullTranscript.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    m.SummaryMarkdown.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    m.Notes.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    m.DetectedApp.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
            }

            return list.OrderByDescending(m => m.CreatedAt).ToList();
        }
    }

    public MeetingRecord? GetById(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        var path = GetMeetingPath(id);
        lock (_lock)
        {
            if (!File.Exists(path)) return null;
            try
            {
                var json = File.ReadAllText(path, Encoding.UTF8);
                return DeserializeRecord(json);
            }
            catch
            {
                return null;
            }
        }
    }

    public MeetingRecord Save(MeetingRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (string.IsNullOrWhiteSpace(record.Id))
            record.Id = Guid.NewGuid().ToString("N")[..12];

        record.UpdatedAt = DateTimeOffset.Now;

        if (!string.IsNullOrWhiteSpace(record.AudioFilePath) && File.Exists(record.AudioFilePath))
        {
            record.AudioFileSizeBytes = new FileInfo(record.AudioFilePath).Length;
        }

        var path = GetMeetingPath(record.Id);
        lock (_lock)
        {
            var json = SerializeRecord(record);
            WriteDurableJson(path, json);
        }

        return record;
    }

    /// <summary>
    /// Atomically reads, mutates, and persists a MeetingRecord under lock so concurrent background jobs
    /// never overwrite Title/Notes edits made by the user while STT/LLM is running.
    /// </summary>
    public MeetingRecord? Update(string id, Action<MeetingRecord> mutator)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        ArgumentNullException.ThrowIfNull(mutator);

        var path = GetMeetingPath(id);
        lock (_lock)
        {
            if (!File.Exists(path)) return null;
            MeetingRecord? record;
            try
            {
                var json = File.ReadAllText(path, Encoding.UTF8);
                record = DeserializeRecord(json);
            }
            catch
            {
                return null;
            }
            if (record == null) return null;

            mutator(record);
            record.UpdatedAt = DateTimeOffset.Now;

            if (!string.IsNullOrWhiteSpace(record.AudioFilePath) && File.Exists(record.AudioFilePath))
            {
                record.AudioFileSizeBytes = new FileInfo(record.AudioFilePath).Length;
            }

            var updatedJson = SerializeRecord(record);
            WriteDurableJson(path, updatedJson);
            return record;
        }
    }

    public bool Delete(string id, bool deleteAudioFile = true)
    {
        var existing = GetById(id);
        if (existing == null) return false;

        var path = GetMeetingPath(id);
        lock (_lock)
        {
            if (File.Exists(path))
                File.Delete(path);
            ClearSpeechCheckpoint(id);

            if (deleteAudioFile &&
                !string.IsNullOrWhiteSpace(existing.AudioFilePath) &&
                File.Exists(existing.AudioFilePath) &&
                IsOwnedRecordingPath(existing.AudioFilePath))
            {
                try { File.Delete(existing.AudioFilePath); } catch { /* ignore if file locked */ }
            }
        }
        return true;
    }

    private const string PortablePrefix = "portable-recording:";
    private string SerializeRecord(MeetingRecord record)
    {
        if (!_portablePaths || string.IsNullOrWhiteSpace(record.AudioFilePath)) return JsonSerializer.Serialize(record, JsonOptions);
        var path = Path.GetFullPath(record.AudioFilePath);
        if (!IsOwnedRecordingPath(path) || !string.Equals(Path.GetDirectoryName(path), _recordingsDir, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new InvalidDataException("Portable profile only stores recordings owned by its Data directory.");
        var copy = JsonSerializer.Deserialize<MeetingRecord>(JsonSerializer.Serialize(record, JsonOptions), JsonOptions)!;
        copy.AudioFilePath = PortablePrefix + Path.GetFileName(path);
        return JsonSerializer.Serialize(copy, JsonOptions);
    }

    private MeetingRecord? DeserializeRecord(string json)
    {
        var record = JsonSerializer.Deserialize<MeetingRecord>(json, JsonOptions);
        if (!_portablePaths || record == null || string.IsNullOrWhiteSpace(record.AudioFilePath)) return record;
        if (!record.AudioFilePath.StartsWith(PortablePrefix, StringComparison.Ordinal))
        {
            if (!IsOwnedRecordingPath(record.AudioFilePath))
                throw new InvalidDataException("Recording is outside its portable profile.");
            return record;
        }
        var name = record.AudioFilePath[PortablePrefix.Length..];
        if (string.IsNullOrWhiteSpace(name) || name != Path.GetFileName(name) || name.Contains('/') || name.Contains('\\') || name is "." or "..")
            throw new InvalidDataException("Invalid portable recording path.");
        record.AudioFilePath = Path.Combine(_recordingsDir, name);
        return record;
    }

    private bool IsOwnedRecordingPath(string path)
    {
        var root = Path.GetFullPath(_recordingsDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(path);
        return full.StartsWith(root, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    private string GetMeetingPath(string id)
    {
        var safeId = SanitizeFileName(id);
        return Path.Combine(_meetingsDir, $"{safeId}.json");
    }

    private static string SanitizeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            sb.Append(invalid.Contains(ch) ? '_' : ch);
        }
        return sb.ToString();
    }
}
