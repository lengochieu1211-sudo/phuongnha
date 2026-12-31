using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using MeetingAI.Core.Models;

namespace MeetingAI.Core.Services;

public static class ExportService
{
    public static (string Content, string ContentType, string Extension) Export(MeetingRecord meeting, string format)
    {
        ArgumentNullException.ThrowIfNull(meeting);
        return (format?.ToLowerInvariant()) switch
        {
            "html" => (ToHtml(meeting, forWord: false), "text/html; charset=utf-8", ".html"),
            "doc" => (ToHtml(meeting, forWord: true), "application/msword; charset=utf-8", ".doc"),
            "txt" => (ToPlainText(meeting), "text/plain; charset=utf-8", ".txt"),
            "srt" => (ToSrt(meeting), "application/x-subrip; charset=utf-8", ".srt"),
            _ => (ToMarkdown(meeting), "text/markdown; charset=utf-8", ".md")
        };
    }

    public static string ToMarkdown(MeetingRecord m)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# {m.Title}");
        sb.AppendLine();
        sb.AppendLine($"- **Thời gian:** {m.CreatedAt:dd/MM/yyyy HH:mm}");
        sb.AppendLine($"- **Nguồn cuộc họp:** {m.DetectedApp}");
        sb.AppendLine($"- **Thời lượng:** {SttService.FormatTimestamp(m.DurationSeconds)}");
        if (!string.IsNullOrWhiteSpace(m.SummaryProviderUsed))
            sb.AppendLine($"- **AI Tóm tắt:** {m.SummaryProviderUsed} ({m.SummaryModelUsed})");
        if (!string.IsNullOrWhiteSpace(m.SttEngineUsed))
            sb.AppendLine($"- **Chuyển giọng nói:** {m.SttEngineUsed}");
        sb.AppendLine();

        if (!string.IsNullOrWhiteSpace(m.SummaryMarkdown))
        {
            sb.AppendLine("## Tóm tắt nội dung cuộc họp");
            sb.AppendLine();
            if (m.SummaryNeedsReview) sb.AppendLine(m.SummaryProviderUsed=="Google Gemini Audio trực tiếp"?"**DỰ THẢO: biên bản Gemini Audio trực tiếp cần nghe đối chiếu.**":"**CẢNH BÁO: lời thoại đã thay đổi; biên bản cần cập nhật.**");
            sb.AppendLine(m.SummaryMarkdown.Trim());
            sb.AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(m.Notes))
        {
            sb.AppendLine("## Ghi chú thêm");
            sb.AppendLine();
            sb.AppendLine(m.Notes.Trim());
            sb.AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(m.FullTranscript))
        {
            sb.AppendLine("## Bản ghi lời thoại đầy đủ (Transcript)");
            sb.AppendLine();
            sb.AppendLine(m.FullTranscript.Trim());
            sb.AppendLine();
        }

        return sb.ToString();
    }

    public static string ToPlainText(MeetingRecord m)
    {
        var sb = new StringBuilder();
        sb.AppendLine("============================================================");
        sb.AppendLine($"BIÊN BẢN CUỘC HỌP: {m.Title.ToUpperInvariant()}");
        sb.AppendLine($"Thời gian: {m.CreatedAt:dd/MM/yyyy HH:mm} | Thời lượng: {SttService.FormatTimestamp(m.DurationSeconds)} | Nguồn: {m.DetectedApp}");
        sb.AppendLine("============================================================");
        sb.AppendLine();

        if (!string.IsNullOrWhiteSpace(m.SummaryMarkdown))
        {
            sb.AppendLine("--- TÓM TẮT CUỘC HỌP ---");
            if (m.SummaryNeedsReview) sb.AppendLine(m.SummaryProviderUsed=="Google Gemini Audio trực tiếp"?"DỰ THẢO: biên bản Gemini Audio trực tiếp cần nghe đối chiếu.":"CẢNH BÁO: lời thoại đã thay đổi; biên bản cần cập nhật.");
            sb.AppendLine(m.SummaryMarkdown.Trim());
            sb.AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(m.Notes))
        {
            sb.AppendLine("--- GHI CHÚ CÁ NHÂN ---");
            sb.AppendLine(m.Notes.Trim());
            sb.AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(m.FullTranscript))
        {
            sb.AppendLine("--- NỘI DUNG LỜI THOẠI (TRANSCRIPT) ---");
            sb.AppendLine(m.FullTranscript.Trim());
        }

        return sb.ToString();
    }

    public static string ToSrt(MeetingRecord m)
    {
        var sb = new StringBuilder();
        if (m.Segments.Count > 0)
        {
            for (int i = 0; i < m.Segments.Count; i++)
            {
                var seg = m.Segments[i];
                var start = FormatSrtTime(seg.StartSeconds);
                var endSec = seg.EndSeconds > seg.StartSeconds ? seg.EndSeconds : seg.StartSeconds + 4;
                var end = FormatSrtTime(endSec);
                sb.AppendLine((i + 1).ToString());
                sb.AppendLine($"{start} --> {end}");
                sb.AppendLine(seg.Text.Trim());
                sb.AppendLine();
            }
        }
        else if (!string.IsNullOrWhiteSpace(m.FullTranscript))
        {
            sb.AppendLine("1");
            sb.AppendLine($"00:00:00,000 --> {FormatSrtTime(Math.Max(5, m.DurationSeconds))}");
            sb.AppendLine(m.FullTranscript.Trim());
        }
        return sb.ToString();
    }

    public static string ToHtml(MeetingRecord m, bool forWord)
    {
        var summaryHtml = SimpleMarkdownToHtml(m.SummaryMarkdown);
        var transcriptHtml = HtmlEscape(m.FullTranscript).Replace("\n", "<br/>");
        var wordXml = forWord
            ? "xmlns:o=\"urn:schemas-microsoft-com:office:office\" xmlns:w=\"urn:schemas-microsoft-com:office:word\" xmlns=\"http://www.w3.org/TR/REC-html40\""
            : "";

        var aiBadge = string.IsNullOrWhiteSpace(m.SummaryModelUsed)
            ? string.Empty
            : $" &nbsp;|&nbsp; <strong>AI:</strong> {HtmlEscape(m.SummaryProviderUsed)} ({HtmlEscape(m.SummaryModelUsed)})";
        var notesSection = string.IsNullOrWhiteSpace(m.Notes)
            ? string.Empty
            : $"<h2>Ghi chú cá nhân</h2><div class=\"notes\">{HtmlEscape(m.Notes.Trim()).Replace("\n", "<br/>")}</div>";
        var transcriptSection = string.IsNullOrWhiteSpace(m.FullTranscript)
            ? string.Empty
            : $"<h2>Bản ghi lời thoại đầy đủ</h2><div class=\"transcript\">{transcriptHtml}</div>";

        return $$"""
            <!DOCTYPE html>
            <html lang="vi" {{wordXml}}>
            <head>
              <meta charset="utf-8" />
              <title>{{HtmlEscape(m.Title)}}</title>
              <style>
                body { font-family: 'Segoe UI', Arial, sans-serif; color: #1e293b; max-width: 860px; margin: 32px auto; line-height: 1.65; padding: 0 20px; }
                h1 { color: #0f172a; border-bottom: 2px solid #2563eb; padding-bottom: 8px; }
                h2 { color: #1d4ed8; margin-top: 24px; }
                h3 { color: #334155; }
                .meta { background: #f8fafc; border: 1px solid #e2e8f0; border-radius: 8px; padding: 12px 16px; margin: 16px 0; font-size: 14px; }
                .notes { background: #fffbeb; border-left: 4px solid #f59e0b; padding: 12px 16px; font-size: 14px; }
                blockquote { margin: 10px 0; padding: 8px 14px; border-left: 4px solid #3b82f6; background: #eff6ff; color: #1e3a8a; }
                hr { border: none; border-top: 1px solid #cbd5e1; margin: 18px 0; }
                table { width: 100%; border-collapse: collapse; margin: 12px 0; }
                th, td { border: 1px solid #cbd5e1; padding: 8px 10px; text-align: left; font-size: 14px; }
                th { background: #eff6ff; color: #1e3a8a; }
                .meeting-flow { margin: 12px auto 20px; max-width: 540px; text-align: center; }
                .flow-node { padding: 12px 16px; background: #eff6ff; color: #17365e; border: 1px solid #3b82f6; border-radius: 8px; font-weight: 600; overflow-wrap: anywhere; break-inside: avoid; }
                .flow-arrow { color: #2563eb; font-size: 24px; font-weight: bold; line-height: 1.2; }
                .transcript { background: #f8fafc; border-left: 4px solid #64748b; padding: 14px 16px; font-size: 14px; white-space: pre-wrap; }
                code { background: #f1f5f9; border: 1px solid #e2e8f0; border-radius: 4px; padding: 1px 5px; font-family: Consolas, monospace; font-size: 12.5px; }
                @media print { body { margin: 0; max-width: none; } .meta, blockquote { break-inside: avoid; } .transcript, .notes { break-inside: auto; } tr { break-inside: avoid; } thead { display: table-header-group; } }
              </style>
            </head>
            <body>
              <h1>{{HtmlEscape(m.Title)}}</h1>
              {{(m.SummaryTemplateId == "phanvu" ? "<p><strong>PHAN VŨ – MẪU DỰ THẢO</strong></p>" : m.SummaryTemplateId == "construction" ? "<p><strong>CÔNG TY CỔ PHẦN CÔNG NGHIỆP AN PHÚ</strong></p>" : "")}}
              <p style="color:#725315;font-size:12px;">Dự thảo – đối chiếu lời thoại, số liệu và phân công trước khi phát hành.</p>
              {{(m.SummaryNeedsReview ? (m.SummaryProviderUsed=="Google Gemini Audio trực tiếp"?"<p style='color:#A30000'><strong>Dự thảo Gemini Audio trực tiếp cần nghe đối chiếu.</strong></p>":"<p style='color:#A30000'><strong>Lời thoại đã thay đổi; biên bản cần cập nhật.</strong></p>") : "")}}
              <div class="meta">
                <strong>Thời gian:</strong> {{m.CreatedAt:dd/MM/yyyy HH:mm}} &nbsp;|&nbsp;
                <strong>Nguồn:</strong> {{HtmlEscape(m.DetectedApp)}} &nbsp;|&nbsp;
                <strong>Thời lượng:</strong> {{SttService.FormatTimestamp(m.DurationSeconds)}}{{aiBadge}}
              </div>
              <h2>Tóm tắt cuộc họp</h2>
              <div>{{summaryHtml}}</div>
              {{notesSection}}
              {{transcriptSection}}
            </body>
            </html>
            """;
    }

    private static string FormatSrtTime(double seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)ts.TotalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2},{ts.Milliseconds:D3}";
    }

    private static string SimpleMarkdownToHtml(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return "<p><em>Chưa có tóm tắt.</em></p>";

        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        var sb = new StringBuilder();
        string? openListTag = null;
        bool inTable = false;

        void CloseList()
        {
            if (openListTag != null)
            {
                sb.AppendLine($"</{openListTag}>");
                openListTag = null;
            }
        }

        for (int i=0; i<lines.Length; i++)
        {
            var trimmed = lines[i].Trim();
            if (MeetingFlowDiagram.TryRead(lines,i,out var steps,out var last))
            {
                CloseList();
                if (inTable) { sb.AppendLine("</tbody></table>"); inTable=false; }
                sb.AppendLine("<div class=\"meeting-flow\" role=\"group\">");
                for (int step=0; step<steps.Length; step++)
                {
                    if (step>0) sb.AppendLine("<div class=\"flow-arrow\">↓</div>");
                    sb.AppendLine($"<div class=\"flow-node\">{HtmlEscape(steps[step])}</div>");
                }
                sb.AppendLine("<p style=\"font-size:12px;color:#64748b\">Sơ đồ minh họa từ biên bản · cần đối chiếu nguồn.</p></div>");
                i=last; continue;
            }

            if (trimmed.StartsWith('|') && trimmed.EndsWith('|'))
            {
                CloseList();
                if (Regex.IsMatch(trimmed, @"^\|[\s\-:|]+\|$")) continue;

                var cells = trimmed.Trim('|').Split('|').Select(c => FormatInline(c.Trim())).ToArray();
                if (!inTable)
                {
                    sb.AppendLine("<table><thead><tr>");
                    foreach (var c in cells) sb.Append($"<th>{c}</th>");
                    sb.AppendLine("</tr></thead><tbody>");
                    inTable = true;
                }
                else
                {
                    sb.Append("<tr>");
                    foreach (var c in cells) sb.Append($"<td>{c}</td>");
                    sb.AppendLine("</tr>");
                }
                continue;
            }
            if (inTable) { sb.AppendLine("</tbody></table>"); inTable = false; }

            if (trimmed == "---" || trimmed == "***" || trimmed == "___")
            {
                CloseList();
                sb.AppendLine("<hr/>");
            }
            else if (trimmed.StartsWith("> "))
            {
                CloseList();
                sb.AppendLine($"<blockquote>{FormatInline(trimmed[2..])}</blockquote>");
            }
            else if (trimmed.StartsWith("### "))
            {
                CloseList();
                sb.AppendLine($"<h3>{FormatInline(trimmed[4..])}</h3>");
            }
            else if (trimmed.StartsWith("## "))
            {
                CloseList();
                sb.AppendLine($"<h2>{FormatInline(trimmed[3..])}</h2>");
            }
            else if (trimmed.StartsWith("# "))
            {
                CloseList();
                sb.AppendLine($"<h1>{FormatInline(trimmed[2..])}</h1>");
            }
            else if (trimmed.StartsWith("- ") || trimmed.StartsWith("* "))
            {
                if (openListTag != "ul") { CloseList(); sb.AppendLine("<ul>"); openListTag = "ul"; }
                sb.AppendLine($"<li>{FormatInline(trimmed[2..])}</li>");
            }
            else if (Regex.IsMatch(trimmed, @"^\d+\.\s+"))
            {
                if (openListTag != "ol") { CloseList(); sb.AppendLine("<ol>"); openListTag = "ol"; }
                var text = Regex.Replace(trimmed, @"^\d+\.\s+", "");
                sb.AppendLine($"<li>{FormatInline(text)}</li>");
            }
            else if (string.IsNullOrWhiteSpace(trimmed))
            {
                CloseList();
            }
            else
            {
                CloseList();
                sb.AppendLine($"<p>{FormatInline(trimmed)}</p>");
            }
        }

        CloseList();
        if (inTable) sb.AppendLine("</tbody></table>");
        return sb.ToString();
    }

    private static string FormatInline(string text)
    {
        var encoded = HtmlEscape(text);
        encoded = Regex.Replace(encoded, @"\*\*(.+?)\*\*", "<strong>$1</strong>");
        encoded = Regex.Replace(encoded, @"(?<!\*)\*(?!\*)(.+?)(?<!\*)\*(?!\*)", "<em>$1</em>");
        encoded = Regex.Replace(encoded, @"`(.+?)`", "<code>$1</code>");
        return encoded;
    }

    private static string HtmlEscape(string? input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;
        return input
            .Replace("&", "&amp;")
            .Replace("<", "&lt;")
            .Replace(">", "&gt;")
            .Replace("\"", "&quot;")
            .Replace("'", "&#39;");
    }
}
