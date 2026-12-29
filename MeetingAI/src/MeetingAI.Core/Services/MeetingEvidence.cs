using MeetingAI.Core.Models;

namespace MeetingAI.Core.Services;

// Review markers are decisions about evidence, not merely a visual decoration.
// Never send flagged speech to AI as if it were confirmed. The full recording
// and editable transcript remain intact; unflagging a segment restores it.
public static class MeetingEvidence
{
    public static int ReviewCount(MeetingRecord meeting) => meeting.Segments.Count(s => s.NeedsReview);

    public static string UsableTranscript(MeetingRecord meeting)
    {
        if (ReviewCount(meeting) == 0) return meeting.FullTranscript;
        return SttService.FormatSegmentsToTranscript(
            meeting.Segments.Where(s => !s.NeedsReview && !string.IsNullOrWhiteSpace(s.Text)).ToList(),
            Array.Empty<string>());
    }
}
