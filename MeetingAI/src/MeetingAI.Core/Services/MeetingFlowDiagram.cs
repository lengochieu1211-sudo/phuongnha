namespace MeetingAI.Core.Services;

/// <summary>Strict, inert, bounded flow notation for a derived meeting illustration.
/// Never interprets commands, Mermaid, HTML, URLs or external resources.</summary>
public static class MeetingFlowDiagram
{
    public const string Fence = "```meeting-flow";
    public static bool TryRead(IReadOnlyList<string> lines, int index, out string[] steps, out int last)
    {
        steps = Array.Empty<string>(); last = index;
        if (index < 0 || index + 2 >= lines.Count ||
            !string.Equals(lines[index].Trim(), Fence, StringComparison.Ordinal) ||
            lines[index + 2].Trim() != "```") return false;
        var raw = lines[index + 1].Trim();
        if (raw.Length > 1200) return false;
        var nodes = raw.Split('→').Select(x => x.Trim()).ToArray();
        if (nodes.Length is < 2 or > 8 || nodes.Any(x => x.Length is < 1 or > 140 ||
                x.Any(char.IsControl) || x.Contains('`'))) return false;
        steps = nodes; last = index + 2; return true;
    }
}
