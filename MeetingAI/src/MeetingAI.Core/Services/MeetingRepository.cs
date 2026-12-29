using System.Text;
using System.Text.Json;
using MeetingAI.Core.Models;

namespace MeetingAI.Core.Services;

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

    public string RecordingsDirectory => _recordingsDir;
    public string GetSpeechCheckpointPath(string meetingId) => GetMeetingPath(meetingId) + ".speech-progress";
    public void ClearSpeechCheckpoint(string meetingId)
    {
        var path = GetSpeechCheckpointPath(meetingId);
        foreach (var item in new[] { path, path + ".tmp" })
            try { File.Delete(item); } catch (IOException) { }
    }

    public MeetingRepository(string? baseDirectory = null)
    {
        var root = baseDirectory ?? SettingsStore.GetDefaultAppDataDirectory();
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
            WriteDurableJson(path + ".pending.json", JsonSerializer.Serialize(record, JsonOptions));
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
                    var record = JsonSerializer.Deserialize<MeetingRecord>(File.ReadAllText(marker), JsonOptions);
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
            foreach (var meeting in ListAll().Where(m => m.Status is MeetingStatus.Transcribing or MeetingStatus.Summarizing))
            {
                if (Update(meeting.Id, m =>
                {
                    m.Status = !string.IsNullOrWhiteSpace(m.FullTranscript) ? MeetingStatus.Transcribed : MeetingStatus.Recorded;
                    if (!string.IsNullOrWhiteSpace(m.SummaryMarkdown)) m.SummaryNeedsReview = true;
                    m.LastError = "Lần xử lý trước bị gián đoạn. Bản ghi và kết quả đã lưu được giữ lại. Bấm xử lý lại để tiếp tục.";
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
                    var rec = JsonSerializer.Deserialize<MeetingRecord>(json, JsonOptions);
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
                return JsonSerializer.Deserialize<MeetingRecord>(json, JsonOptions);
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
            var json = JsonSerializer.Serialize(record, JsonOptions);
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
                record = JsonSerializer.Deserialize<MeetingRecord>(json, JsonOptions);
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

            var updatedJson = JsonSerializer.Serialize(record, JsonOptions);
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
