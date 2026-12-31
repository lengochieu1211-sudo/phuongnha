using System.Text.Json.Serialization;

namespace MeetingAI.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MeetingStatus
{
    Recorded,
    Transcribing,
    Transcribed,
    Summarizing,
    Completed,
    Error
}

public sealed class TranscriptSegment
{
    public double StartSeconds { get; set; }
    public double EndSeconds { get; set; }
    public string Text { get; set; } = string.Empty;
    public string? Speaker { get; set; }
    public bool NeedsReview { get; set; }
    public bool SpeakerInferred { get; set; }
}

public sealed class MeetingChatMessage
{
    public string Role { get; set; } = "user"; // "user" or "assistant"
    public string Content { get; set; } = string.Empty;
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.Now;
}

public sealed class MeetingRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Title { get; set; } = "Cuộc họp mới";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
    public double DurationSeconds { get; set; }
    public string DetectedApp { get; set; } = "Ghi âm trực tiếp";
    public string? AudioFilePath { get; set; }
    public long AudioFileSizeBytes { get; set; }

    public MeetingStatus Status { get; set; } = MeetingStatus.Recorded;
    public string? LastError { get; set; }

    public string TranscriptLanguage { get; set; } = "vi";
    public string? SttEngineUsed { get; set; }
    public List<TranscriptSegment> Segments { get; set; } = new();
    public string FullTranscript { get; set; } = string.Empty;
    // Durable boundary: recognition committed, but its pipeline summary has not completed.
    // Retrying the pipeline continues from the saved (possibly edited) transcript.
    // An explicit Transcribe always requests fresh recognition.
    public bool PipelineSummaryPending { get; set; }
    public bool CanResumePipelineSummary() => PipelineSummaryPending && !string.IsNullOrWhiteSpace(FullTranscript);

    public string? SummaryTemplateId { get; set; }
    public string? SummaryProviderUsed { get; set; }
    public string? SummaryModelUsed { get; set; }
    public string SummaryMarkdown { get; set; } = string.Empty;
    public bool SummaryNeedsReview { get; set; }

    public List<MeetingChatMessage> ChatHistory { get; set; } = new();
    public bool IsAudioCheck { get; set; }
    public string Notes { get; set; } = string.Empty;
}
