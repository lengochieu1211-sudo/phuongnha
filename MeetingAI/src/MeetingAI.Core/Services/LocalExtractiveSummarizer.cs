using System.Text;
using System.Text.RegularExpressions;
using MeetingAI.Core.Models;

namespace MeetingAI.Core.Services;

/// <summary>
/// Built-in 100% offline meeting summarizer & Q&A engine (Zero API Key, Zero Internet, Zero external LLM needed).
/// Supports Vietnamese & English meetings: extracts Executive Summary, Top Keywords, Key Points,
/// Decisions, Action Items Table (Task / Assignee / Deadline / Timestamp), and Risks/Open Questions.
/// </summary>
public static class LocalExtractiveSummarizer
{
    private sealed class ScoredSentence
    {
        public int Index { get; init; }
        public string? Timestamp { get; init; }
        public string? Speaker { get; init; }
        public string RawText { get; init; } = string.Empty;
        public string CleanText { get; init; } = string.Empty;
        public HashSet<string> Tokens { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public double Score { get; set; }
    }

    private static readonly Regex TimestampPrefixRx = new(
        @"^\s*\[?(\d{1,2}:\d{2}(?::\d{2})?)\]?\s*[-–:]?\s*(.+)$",
        RegexOptions.Compiled);

    private static readonly Regex SpeakerPrefixRx = new(
        @"^([\p{L}\d][\p{L}\d\s\.]{0,28}?)\s*:\s+(.+)$",
        RegexOptions.Compiled);

    private static readonly Regex TokenRx = new(
        @"[\p{L}\d]{2,}",
        RegexOptions.Compiled);

    private static readonly Regex NumberOrDateRx = new(
        @"\b(\d{1,2}[/-]\d{1,2}(?:[/-]\d{2,4})?|\d+(?:[.,]\d+)?\s*(?:%|triệu|tỷ|nghìn|k|tr|usd|vnd|giờ|ngày|tuần|tháng|năm)|q[1-4])\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex AssigneeRx = new(
        @"\b((?:anh|chị|em|bạn|mr|ms|mrs|team|nhóm|phòng|bộ phận|ban)\s+[\p{Lu}\p{L}][\p{L}\d]*(?:\s+[\p{Lu}][\p{L}]*)?|@[\p{L}\d_.-]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex DeadlineRx = new(
        @"\b((?:trước|đến|hạn|deadline|by|before|until)\s+[^,.;!?]{2,32}|thứ\s*[2-7]|chủ\s*nhật|ngày\s*\d{1,2}(?:[/-]\d{1,2})?(?:[/-]\d{2,4})?|\d{1,2}/\d{1,2}(?:/\d{2,4})?|hôm\s*nay|ngày\s*mai|tuần\s*(?:này|sau|tới)|cuối\s*(?:tuần|tháng|quý)|tháng\s*\d{1,2}|quý\s*[1-4]|q[1-4]|monday|tuesday|wednesday|thursday|friday|tomorrow|next\s*week|end\s*of\s*(?:week|month))\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly string[] DecisionSignals =
    [
        "chốt", "thống nhất", "quyết định", "đồng ý", "phê duyệt", "duyệt", "kết luận",
        "xác nhận", "nhất trí", "chọn phương án", "áp dụng", "sẽ dùng", "chính thức",
        "decided", "agreed", "approved", "confirmed", "finalized", "concluded", "decision"
    ];

    private static readonly string[] ActionSignals =
    [
        "phụ trách", "triển khai", "hoàn thành", "chuẩn bị", "gửi lại", "gửi cho", "gửi ",
        "kiểm tra", "kiểm lại", "cập nhật", "báo cáo", "liên hệ", "làm việc với", "theo dõi", "xử lý",
        "tạo ", "viết ", "sửa ", "fix ", "deploy", "review", "test", "deadline", "hạn chót",
        "cần làm", "phải làm", "nhớ ", "bàn giao", "lên kế hoạch", "sắp xếp", "đặt lịch",
        "action item", "follow up", "follow-up", "todo", "to-do", "deliver", "assign", "will "
    ];

    private static readonly string[] RiskSignals =
    [
        "rủi ro", "vướng", "khó khăn", "chậm", "trễ", "lỗi", "bug", "sự cố", "tồn đọng",
        "chưa rõ", "chưa nghe rõ", "chưa có người phụ trách", "chưa xác định", "cần làm rõ", "chưa chốt", "còn thiếu", "phát sinh", "chờ ", "đợi ",
        "blocker", "risk", "issue", "delay", "problem", "pending", "concern", "warning", "?"
    ];

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        // Vietnamese common filler / stop words
        "và", "là", "của", "các", "những", "cho", "với", "trong", "này", "đó", "đây", "khi",
        "được", "không", "có", "như", "thì", "mà", "để", "từ", "tại", "về", "đến", "đã",
        "đang", "sẽ", "cũng", "nhưng", "hoặc", "hay", "nếu", "vì", "do", "nên", "rằng", "rất",
        "hơn", "nhất", "lại", "nữa", "thôi", "nhé", "nha", "ạ", "ơi", "ừ", "uh", "ờ", "à",
        "vâng", "dạ", "ok", "okay", "mình", "tôi", "bạn", "chúng", "ta", "họ", "nó", "người",
        "mọi", "cái", "con", "việc", "làm", "nói", "biết", "thấy", "xem", "ra", "vào", "lên",
        "xuống", "qua", "theo", "sau", "trước", "trên", "dưới", "giữa", "bên", "một", "hai",
        "ba", "nhiều", "ít", "mỗi", "tất", "cả", "đều", "chỉ", "còn", "vẫn", "chưa", "rồi",
        "luôn", "ngay", "hiện", "nay", "nói", "chung", "phần", "đoạn", "cuộc", "họp",
        // English common stop words
        "the", "and", "for", "that", "this", "with", "from", "have", "has", "had", "was",
        "were", "are", "is", "be", "been", "being", "will", "would", "could", "should",
        "can", "may", "might", "not", "but", "about", "into", "over", "after", "before",
        "between", "under", "again", "then", "once", "here", "there", "when", "where",
        "why", "how", "all", "any", "both", "each", "few", "more", "most", "other", "some",
        "such", "only", "own", "same", "than", "too", "very", "just", "also", "you", "your",
        "we", "our", "they", "their", "them", "she", "her", "his", "him", "its", "who",
        "what", "which", "yeah", "yes", "well", "like", "know", "think", "going"
    };

    private static readonly HashSet<string> NonSpeakerPrefixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "lưu ý", "chú ý", "ghi chú", "kết luận", "mục tiêu", "nội dung", "vấn đề", "rủi ro",
        "câu hỏi", "đề xuất", "giải pháp", "kế hoạch", "thời hạn", "hạn chót", "tổng quan",
        "tóm tắt", "chủ đề", "hạng mục", "tiêu đề", "phần", "mục", "bước",
        "note", "notes", "warning", "todo", "to-do", "action", "action item", "update",
        "status", "summary", "topic", "agenda", "decision", "risk", "blocker", "issue", "deadline", "step"
    };

    // Modal words, pronouns, locations and sentence starters are not personal names.
    // This guard applies only to the conservative bare-name + task + deadline heuristic.
    private static readonly HashSet<string> NonAssigneeNameWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "cần", "phải", "hãy", "nhớ", "nên", "sẽ", "đang", "đã", "chưa", "không",
        "tôi", "mình", "ta", "chúng", "họ", "em", "anh", "chị", "bạn", "người", "ai",
        "việc", "công", "tác", "bên", "khu", "mảng", "phòng", "nhóm", "ban", "đội",
        "tổ", "dự", "án", "còn", "vẫn", "sau", "trước", "hôm", "ngày", "mai", "tuần",
        "lưu", "ý", "đề", "xuất", "vui", "lòng", "yêu", "cầu", "tiếp", "tục"
    };

    public static string Summarize(string transcript, string? templateId, string summaryLanguage = "vi")
    {
        if (string.IsNullOrWhiteSpace(transcript))
            throw new InvalidOperationException("Chưa có nội dung lời thoại (transcript) để tóm tắt.");

        var sentences = ParseAndScoreSentences(transcript);
        if (sentences.Count == 0)
            throw new InvalidOperationException("Nội dung văn bản quá ngắn hoặc không hợp lệ để tóm tắt.");

        var topKeywords = ExtractTopKeywords(sentences, 8);
        bool quick = string.Equals(templateId, "executive", StringComparison.OrdinalIgnoreCase);
        var decisions = ExtractMatchingSentences(sentences, DecisionSignals, maxCount: quick ? 6 : Math.Max(1, sentences.Count));
        var actions = ExtractActionItems(sentences, maxCount: quick ? 10 : Math.Max(1, sentences.Count));
        var risks = ExtractMatchingSentences(sentences, RiskSignals, maxCount: quick ? 6 : Math.Max(1, sentences.Count));
        // Sample across chronological windows so late topics are not displaced by frequent early words.
        var topHighlights = quick
            ? SelectDiverseTopSentences(sentences, Math.Clamp(sentences.Count / 3, 4, 8))
            : sentences.Chunk(12).SelectMany(window => SelectDiverseTopSentences(window.ToList(), Math.Max(1, (window.Length + 1) / 2))).ToList();
        var execOverview = SelectDiverseTopSentences(sentences, maxCount: Math.Min(3, sentences.Count));

        var speakers = sentences
            .Where(s => !string.IsNullOrWhiteSpace(s.Speaker))
            .Select(s => s.Speaker!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var totalWords = transcript.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        bool isEnglish = string.Equals(summaryLanguage, "en", StringComparison.OrdinalIgnoreCase) ||
            (string.Equals(summaryLanguage, "same", StringComparison.OrdinalIgnoreCase) && LooksPredominantlyEnglish(transcript));

        if (string.Equals(templateId, "executive", StringComparison.OrdinalIgnoreCase))
        {
            return BuildExecutiveTemplate(execOverview, decisions, actions, risks, topKeywords, totalWords, isEnglish);
        }

        if (string.Equals(templateId, "standup", StringComparison.OrdinalIgnoreCase))
        {
            return BuildStandupTemplate(sentences, actions, risks, speakers, topKeywords, isEnglish);
        }

        return BuildStandardTemplate(
            templateId,
            execOverview,
            topHighlights,
            decisions,
            actions,
            risks,
            speakers,
            topKeywords,
            totalWords,
            sentences.Count,
            isEnglish);
    }

    public static string AnswerQuestionOffline(MeetingRecord meeting, string question)
    {
        var q = question.Trim();
        var qLower = q.ToLowerInvariant();
        var combinedSource = new StringBuilder();
        string usableTranscript = MeetingEvidence.UsableTranscript(meeting);
        if (!string.IsNullOrWhiteSpace(usableTranscript))
            combinedSource.AppendLine(usableTranscript);
        if (!string.IsNullOrWhiteSpace(meeting.Notes))
            combinedSource.AppendLine(meeting.Notes);

        var text = combinedSource.ToString().Trim();
        if (string.IsNullOrWhiteSpace(text))
            return "Cuộc họp này chưa có nội dung lời thoại (transcript) hoặc ghi chú để tra cứu nội bộ.";

        var sentences = ParseAndScoreSentences(text);

        // Smart intent shortcut: Follow-up email template
        if (qLower.Contains("email") || qLower.Contains("follow-up") || qLower.Contains("follow up"))
        {
            var actions = ExtractActionItems(sentences, 6);
            var decisions = ExtractMatchingSentences(sentences, DecisionSignals, 4);
            var sb = new StringBuilder();
            sb.AppendLine("### Gợi ý Email Follow-up (Tạo nội bộ Offline)");
            sb.AppendLine();
            sb.AppendLine($"**Tiêu đề:** Biên bản & các đầu việc sau cuộc họp: {meeting.Title} ({meeting.CreatedAt:dd/MM/yyyy})");
            sb.AppendLine();
            sb.AppendLine("Chào anh/chị và team,");
            sb.AppendLine();
            sb.AppendLine($"Cảm ơn mọi người đã tham gia buổi họp **{meeting.Title}**. Dưới đây là tổng hợp nhanh các nội dung đã thống nhất:");
            sb.AppendLine();
            if (decisions.Count > 0)
            {
                sb.AppendLine("**Các điểm đã thống nhất:**");
                foreach (var d in decisions) sb.AppendLine($"- {FormatSentenceCitation(d)}");
                sb.AppendLine();
            }
            if (actions.Count > 0)
            {
                sb.AppendLine("**Công việc tiếp theo (Action Items):**");
                foreach (var a in actions)
                    sb.AppendLine($"- {a.Task} — *Phụ trách:* {a.Assignee} — *Thời hạn:* {a.Deadline}");
                sb.AppendLine();
            }
            sb.AppendLine("Nếu có điểm nào cần bổ sung hoặc điều chỉnh, anh/chị phản hồi lại giúp nhé.");
            sb.AppendLine();
            sb.AppendLine("Trân trọng,");
            return sb.ToString().Trim();
        }

        // Smart intent shortcut: Action items / deadlines
        if (qLower.Contains("action") || qLower.Contains("deadline") || qLower.Contains("đầu việc") || qLower.Contains("phụ trách") || qLower.Contains("công việc"))
        {
            var actions = ExtractActionItems(sentences, 10);
            if (actions.Count > 0)
            {
                var sb = new StringBuilder();
                sb.AppendLine("### Các đầu việc & thời hạn trích xuất từ cuộc họp (Offline)");
                sb.AppendLine();
                sb.AppendLine("| STT | Đầu việc | Người phụ trách | Thời hạn | Mốc |");
                sb.AppendLine("|---|---|---|---|---|");
                for (int i = 0; i < actions.Count; i++)
                {
                    var a = actions[i];
                    sb.AppendLine($"| {i + 1} | {EscapePipe(a.Task)} | {EscapePipe(a.Assignee)} | {EscapePipe(a.Deadline)} | {a.Timestamp} |");
                }
                return sb.ToString().Trim();
            }
        }

        // Smart intent shortcut: Risks / blockers
        if (qLower.Contains("rủi ro") || qLower.Contains("vướng") || qLower.Contains("blocker") || qLower.Contains("tranh cãi") || qLower.Contains("câu hỏi mở"))
        {
            var risks = ExtractMatchingSentences(sentences, RiskSignals, 8);
            if (risks.Count > 0)
            {
                var sb = new StringBuilder();
                sb.AppendLine("### Các rủi ro, vướng mắc & câu hỏi mở tìm thấy (Offline)");
                sb.AppendLine();
                foreach (var r in risks) sb.AppendLine($"- {FormatSentenceCitation(r)}");
                return sb.ToString().Trim();
            }
        }

        // General BM25-style keyword retrieval across sentences
        var qTokens = Tokenize(q);
        var scored = new List<(ScoredSentence Sentence, double MatchScore)>();

        foreach (var s in sentences)
        {
            double score = 0;
            foreach (var qt in qTokens)
            {
                if (s.Tokens.Contains(qt)) score += 3.0;
                else if (s.CleanText.Contains(qt, StringComparison.OrdinalIgnoreCase)) score += 1.5;
            }
            if (score > 0)
            {
                scored.Add((s, score + s.Score * 0.1));
            }
        }

        var topMatches = scored
            .OrderByDescending(x => x.MatchScore)
            .Take(5)
            .OrderBy(x => x.Sentence.Index)
            .ToList();

        if (topMatches.Count == 0)
        {
            return $"Không tìm thấy đoạn hội thoại nào khớp trực tiếp với **\"{q}\"** trong chế độ Offline nội bộ.\n\n> **Mẹo:** Hãy thử gõ từ khóa ngắn hơn (tên người, tên dự án, ngày tháng), hoặc nhập API Key (ChatGPT / Gemini / Claude) để AI suy luận ngữ nghĩa sâu hơn.";
        }

        var ans = new StringBuilder();
        ans.AppendLine($"### Kết quả tra cứu nội bộ (Offline) cho: *\"{q}\"*");
        ans.AppendLine();
        foreach (var (s, _) in topMatches)
        {
            ans.AppendLine($"- {FormatSentenceCitation(s)}");
        }
        return ans.ToString().Trim();
    }

    private static string BuildStandardTemplate(
        string? templateId,
        List<ScoredSentence> overview,
        List<ScoredSentence> highlights,
        List<ScoredSentence> decisions,
        List<(string Task, string Assignee, string Deadline, string Timestamp)> actions,
        List<ScoredSentence> risks,
        List<string> speakers,
        List<string> keywords,
        int totalWords,
        int totalSentences,
        bool isEnglish)
    {
        var sb = new StringBuilder();
        var tplName = SummaryTemplates.GetById(templateId).Name;
        bool phanvu = string.Equals(templateId, "phanvu", StringComparison.OrdinalIgnoreCase);
        if (phanvu)
        {
            sb.AppendLine("# BIÊN BẢN HỌP – PHAN VŨ (DỰ THẢO)");
            sb.AppendLine("> Mẫu tham khảo, chưa đối chiếu biểu mẫu chính thức. Bổ sung thông tin và duyệt trước khi phát hành.");
            sb.AppendLine("## I. Thông tin cuộc họp");
            sb.AppendLine("- Dự án/đơn vị, địa điểm, chủ trì, thư ký: Chưa xác nhận.");
            sb.AppendLine("- Thành phần: đối chiếu danh sách tham dự, không suy từ nhãn giọng.");
            sb.AppendLine();
        }

        sb.AppendLine(isEnglish
            ? $"> **Offline Local Summary ({tplName})** — Generated 100% locally without API key · {totalWords:N0} words · {totalSentences} segments."
            : $"> **Bản tóm tắt Nội bộ Offline ({tplName})** — Xử lý 100% trên máy không cần API Key · {totalWords:N0} từ · {totalSentences} câu thoại.");
        sb.AppendLine();

        if (keywords.Count > 0)
        {
            sb.AppendLine(isEnglish
                ? $"**Key Topics:** {string.Join(" · ", keywords.Select(k => $"`{k}`"))}"
                : $"**Chủ đề & Từ khóa nổi bật:** {string.Join(" · ", keywords.Select(k => $"`{k}`"))}");
            if (speakers.Count > 0)
            {
                sb.AppendLine(isEnglish
                    ? $"**Detected Speakers:** {string.Join(", ", speakers.Take(8))}"
                    : $"**Thành phần phát biểu ghi nhận:** {string.Join(", ", speakers.Take(8))}");
            }
            sb.AppendLine();
        }

        sb.AppendLine(phanvu ? "## II. Tóm tắt và nội dung thảo luận" : isEnglish ? "## 1. Executive Summary" : "## 1. Tóm tắt tổng quan");
        foreach (var s in overview)
            sb.AppendLine($"- {FormatSentenceCitation(s)}");
        sb.AppendLine();

        sb.AppendLine(phanvu ? "### Nội dung chi tiết" : isEnglish ? "## 2. Key Discussion Points" : "## 2. Các nội dung thảo luận chính");
        sb.AppendLine(isEnglish
            ? "> Extractive coverage in source order; not a semantic analysis. Verify against the original transcript."
            : "> Trích nội dung theo thứ tự lời thoại; chưa phải phân tích ngữ nghĩa. Đối chiếu lời thoại gốc khi cần.");
        foreach (var s in highlights)
            sb.AppendLine($"- {FormatSentenceCitation(s)}");
        sb.AppendLine();

        sb.AppendLine(phanvu ? "## III. Kết luận và quyết định" : isEnglish ? "## 3. Decisions Made" : "## 3. Các quyết định đã thống nhất");
        if (decisions.Count > 0)
        {
            foreach (var d in decisions) sb.AppendLine($"- {FormatSentenceCitation(d)}");
        }
        else
        {
            sb.AppendLine(isEnglish
                ? "- *No explicit final decision phrases were detected automatically.*"
                : "- *Chưa ghi nhận câu chốt quyết định tường minh trong lời thoại.*");
        }
        sb.AppendLine();

        sb.AppendLine(phanvu ? "## IV. Bảng phân công và theo dõi" : isEnglish ? "## 4. Action Items" : "## 4. Danh sách công việc cần làm (Action Items)");
        if (actions.Count > 0)
        {
            sb.AppendLine(isEnglish
                ? "| # | Task | Assignee | Deadline | Timestamp |"
                : "| STT | Đầu việc cụ thể | Người phụ trách | Thời hạn | Mốc |");
            sb.AppendLine("|---|---|---|---|---|");
            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                sb.AppendLine($"| {i + 1} | {EscapePipe(a.Task)} | {EscapePipe(a.Assignee)} | {EscapePipe(a.Deadline)} | {a.Timestamp} |");
            }
        }
        else
        {
            sb.AppendLine(isEnglish
                ? "- *No explicit action items detected.*"
                : "- *Chưa phát hiện đầu việc giao cụ thể trong lời thoại.*");
        }
        sb.AppendLine();

        sb.AppendLine(phanvu ? "## V. Vướng mắc, kiến nghị và nội dung cần xác minh" : isEnglish ? "## 5. Risks, Blockers & Open Questions" : "## 5. Vấn đề tồn đọng / Rủi ro / Câu hỏi mở");
        if (risks.Count > 0)
        {
            foreach (var r in risks) sb.AppendLine($"- {FormatSentenceCitation(r)}");
        }
        else
        {
            sb.AppendLine(isEnglish
                ? "- *No explicit risks or blockers detected.*"
                : "- *Không ghi nhận rủi ro hoặc vướng mắc nổi bật.*");
        }

        if (phanvu)
        {
            sb.AppendLine();
            sb.AppendLine("## VI. Cuộc họp tiếp theo");
            sb.AppendLine("- Chưa xác nhận; đối chiếu nếu có lịch hẹn trong lời thoại.");
            sb.AppendLine();
            sb.AppendLine("Chủ trì: __________________    Thư ký: __________________");
        }
        return sb.ToString().Trim();
    }

    private static string BuildExecutiveTemplate(
        List<ScoredSentence> overview,
        List<ScoredSentence> decisions,
        List<(string Task, string Assignee, string Deadline, string Timestamp)> actions,
        List<ScoredSentence> risks,
        List<string> keywords,
        int totalWords,
        bool isEnglish)
    {
        var sb = new StringBuilder();
        sb.AppendLine(isEnglish
            ? $"> **Offline Executive Brief** — {totalWords:N0} words · Topics: {string.Join(", ", keywords.Take(5))}"
            : $"> **Tóm tắt nhanh cho Lãnh đạo (Offline nội bộ)** — {totalWords:N0} từ · Trọng tâm: {string.Join(", ", keywords.Take(5))}");
        sb.AppendLine();

        sb.AppendLine(isEnglish ? "## Key Takeaways (TL;DR)" : "## Kết luận chính (TL;DR)");
        foreach (var s in overview) sb.AppendLine($"- {FormatSentenceCitation(s)}");
        sb.AppendLine();

        if (decisions.Count > 0)
        {
            sb.AppendLine(isEnglish ? "## Key Decisions" : "## Quyết định quan trọng");
            foreach (var d in decisions.Take(4)) sb.AppendLine($"- {FormatSentenceCitation(d)}");
            sb.AppendLine();
        }

        if (actions.Count > 0)
        {
            sb.AppendLine(isEnglish ? "## Priority Actions" : "## Hành động ưu tiên");
            foreach (var a in actions.Take(5))
                sb.AppendLine($"- **{a.Assignee}**: {a.Task} *(Hạn: {a.Deadline})*");
            sb.AppendLine();
        }

        if (risks.Count > 0)
        {
            sb.AppendLine(isEnglish ? "## Risks to Watch" : "## Rủi ro cần lưu ý");
            foreach (var r in risks.Take(3)) sb.AppendLine($"- {FormatSentenceCitation(r)}");
        }

        return sb.ToString().Trim();
    }

    private static string BuildStandupTemplate(
        List<ScoredSentence> sentences,
        List<(string Task, string Assignee, string Deadline, string Timestamp)> actions,
        List<ScoredSentence> risks,
        List<string> speakers,
        List<string> keywords,
        bool isEnglish)
    {
        var sb = new StringBuilder();
        sb.AppendLine(isEnglish
            ? $"> **Offline Daily Standup Summary** · Topics: {string.Join(", ", keywords.Take(6))}"
            : $"> **Tổng hợp Daily Standup / Scrum (Offline nội bộ)** · Chủ đề: {string.Join(", ", keywords.Take(6))}");
        sb.AppendLine();

        var doneSignals = new[] { "đã xong", "hoàn thành", "đã làm", "đã fix", "đã gửi", "hôm qua", "completed", "finished", "done", "yesterday" };
        var doneList = ExtractMatchingSentences(sentences, doneSignals, 6);

        sb.AppendLine(isEnglish ? "## Completed" : "## Đã hoàn thành");
        if (doneList.Count > 0)
            foreach (var s in doneList) sb.AppendLine($"- {FormatSentenceCitation(s)}");
        else
            sb.AppendLine("- *Chưa ghi nhận mục đã hoàn thành tường minh.*");
        sb.AppendLine();

        sb.AppendLine(isEnglish ? "## Next Plan / In Progress" : "## Kế hoạch tiếp theo / Đang thực hiện");
        if (actions.Count > 0)
            foreach (var a in actions.Take(6)) sb.AppendLine($"- **{a.Assignee}:** {a.Task} *(Hạn: {a.Deadline})*");
        else
            foreach (var s in SelectDiverseTopSentences(sentences, 4)) sb.AppendLine($"- {FormatSentenceCitation(s)}");
        sb.AppendLine();

        sb.AppendLine(isEnglish ? "## Blockers & Issues" : "## Vướng mắc (Blockers)");
        if (risks.Count > 0)
            foreach (var r in risks) sb.AppendLine($"- {FormatSentenceCitation(r)}");
        else
            sb.AppendLine("- *Không có vướng mắc nào được báo cáo.*");

        if (speakers.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"**Thành viên tham gia:** {string.Join(", ", speakers)}");
        }

        return sb.ToString().Trim();
    }

    private static List<ScoredSentence> ParseAndScoreSentences(string transcript)
    {
        var rawLines = transcript.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var items = new List<ScoredSentence>();
        int idx = 0;

        foreach (var line in rawLines)
        {
            string? ts = null;
            string? speaker = null;
            string rest = line;

            var tm = TimestampPrefixRx.Match(rest);
            if (tm.Success)
            {
                ts = tm.Groups[1].Value;
                rest = tm.Groups[2].Value.Trim();
            }

            var sm = SpeakerPrefixRx.Match(rest);
            if (sm.Success && IsLikelySpeakerLabel(sm.Groups[1].Value))
            {
                speaker = sm.Groups[1].Value.Trim();
                rest = sm.Groups[2].Value.Trim();
            }

            // Split long multi-sentence paragraphs into sentences
            var subSentences = Regex.Split(rest, @"(?<=[\.\!\?])\s+(?=[\p{Lu}\d])");
            foreach (var sub in subSentences)
            {
                var clean = sub.Trim();
                if (clean.Length < 4) continue;

                items.Add(new ScoredSentence
                {
                    Index = idx++,
                    Timestamp = ts,
                    Speaker = speaker,
                    RawText = line,
                    CleanText = clean,
                    Tokens = Tokenize(clean)
                });
            }
        }

        if (items.Count == 0) return items;

        // Compute term frequencies across document (TF-IDF-like importance)
        var docFreq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var termFreq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in items)
        {
            foreach (var tok in s.Tokens)
            {
                docFreq[tok] = docFreq.GetValueOrDefault(tok) + 1;
                termFreq[tok] = termFreq.GetValueOrDefault(tok) + 1;
            }
        }

        double maxTf = termFreq.Count > 0 ? termFreq.Values.Max() : 1.0;

        for (int i = 0; i < items.Count; i++)
        {
            var s = items[i];
            double tokenScore = 0;
            foreach (var tok in s.Tokens)
            {
                double tf = termFreq[tok] / maxTf;
                double idf = Math.Log(1.0 + (double)items.Count / (1.0 + docFreq[tok]));
                tokenScore += tf * (0.6 + idf);
            }
            if (s.Tokens.Count > 0)
            {
                tokenScore /= Math.Sqrt(s.Tokens.Count + 2.0);
            }

            double bonus = 0;
            var lower = s.CleanText.ToLowerInvariant();
            if (NumberOrDateRx.IsMatch(lower)) bonus += 0.9;
            if (DecisionSignals.Any(sig => lower.Contains(sig))) bonus += 1.5;
            if (ActionSignals.Any(sig => lower.Contains(sig))) bonus += 1.2;
            if (RiskSignals.Any(sig => lower.Contains(sig))) bonus += 0.8;

            // Opening agenda and closing wrap-up positions get slight weight
            if (i < Math.Max(2, items.Count * 0.12) || i >= items.Count * 0.85)
                bonus += 0.35;

            // Penalize ultra-short filler remarks ("Ok anh", "Dạ vâng")
            if (s.CleanText.Length < 20) bonus -= 1.2;

            s.Score = tokenScore + bonus;
        }

        return items;
    }

    private static List<string> ExtractTopKeywords(List<ScoredSentence> sentences, int count)
    {
        var freq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in sentences)
        {
            foreach (var tok in s.Tokens)
            {
                if (tok.Length < 3 || tok.All(char.IsDigit)) continue;
                freq[tok] = freq.GetValueOrDefault(tok) + 1;
            }
        }

        return freq
            .OrderByDescending(kv => kv.Value)
            .ThenByDescending(kv => kv.Key.Length)
            .Take(count)
            .Select(kv => kv.Key)
            .ToList();
    }

    private static List<ScoredSentence> SelectDiverseTopSentences(List<ScoredSentence> sentences, int maxCount)
    {
        var chosen = new List<ScoredSentence>();
        foreach (var cand in sentences.OrderByDescending(s => s.Score))
        {
            if (chosen.Count >= maxCount) break;
            if (chosen.Any(existing => JaccardSimilarity(existing.Tokens, cand.Tokens) > 0.62))
                continue;
            chosen.Add(cand);
        }
        return chosen.OrderBy(s => s.Index).ToList();
    }

    private static List<ScoredSentence> ExtractMatchingSentences(List<ScoredSentence> sentences, string[] signals, int maxCount)
    {
        var matches = new List<ScoredSentence>();
        foreach (var s in sentences.OrderByDescending(x => x.Score))
        {
            var lower = s.CleanText.ToLowerInvariant();
            if (!signals.Any(sig => lower.Contains(sig))) continue;
            // Negated/question/proposed decisions are not finalized decisions.
            if (ReferenceEquals(signals, DecisionSignals) &&
                (lower.Contains('?') || Regex.IsMatch(lower, @"(?:chưa|không|chẳng|đề xuất|dự kiến|cân nhắc|có thể|nếu|not|never|proposed|proposal|maybe|could|should|whether|if)\s+(?:\p{L}+\s+){0,3}(?:chốt|thống nhất|quyết định|đồng ý|phê duyệt|duyệt|xác nhận|agreed|approved|decided|confirmed|finalized|decision|approve|agree)", RegexOptions.IgnoreCase)
                || lower.Contains("[cần xác minh]") || lower.Contains("[nhãn giọng dự kiến]")))
                continue;
            if (matches.Any(m => JaccardSimilarity(m.Tokens, s.Tokens) > 0.65)) continue;
            matches.Add(s);
            if (matches.Count >= maxCount) break;
        }
        return matches.OrderBy(s => s.Index).ToList();
    }

    private static List<(string Task, string Assignee, string Deadline, string Timestamp)> ExtractActionItems(List<ScoredSentence> sentences, int maxCount)
    {
        var matched = ExtractMatchingSentences(sentences, ActionSignals, maxCount);
        var rows = new List<(string Task, string Assignee, string Deadline, string Timestamp)>();

        foreach (var s in matched)
        {
            var lower = s.CleanText.ToLowerInvariant();
            // An explicitly unassigned issue belongs in open questions, not a fabricated assignment.
            if (lower.Contains("chưa có người phụ trách") || lower.Contains("chưa xác định người phụ trách")) continue;
            bool selfAssigned = !string.IsNullOrWhiteSpace(s.Speaker) &&
                (lower.StartsWith("em sẽ") || lower.StartsWith("mình sẽ") || lower.StartsWith("tôi sẽ") ||
                 lower.StartsWith("em phụ trách") || lower.StartsWith("mình phụ trách") || lower.StartsWith("tôi phụ trách") ||
                 lower.StartsWith("i will") || lower.StartsWith("i'll"));

            string assignee;
            if (selfAssigned)
            {
                assignee = s.Speaker!;
            }
            else
            {
                // Mentioning someone or speaking about a task is not an assignment.
                // Accept only an explicit name immediately before a commitment phrase,
                // or an explicit assignment verb; everything else remains unspecified.
                var explicitAssignment = Regex.Match(s.CleanText,
                    @"(?:giao\s+cho\s+|phân\s+công\s+cho\s+)(?<name>(?:anh|chị|em|bạn|nhóm|phòng|team)\s+[\p{L}\d]+(?:\s+(?-i:[\p{Lu}])[\p{L}]+)?)|(?<name>(?:anh|chị|em|bạn|nhóm|phòng|team)\s+[\p{L}\d]+(?:\s+(?-i:[\p{Lu}])[\p{L}]+)?)\s+(?:sẽ|phụ trách|chịu trách nhiệm)",
                    RegexOptions.IgnoreCase);
                // A bare proper name at the beginning, followed by an imperative task
                // and explicit deadline, e.g. "Minh kiểm lại 12 tấm trước thứ Sáu".
                // Keep other mentions and questions unassigned.
                var namedDeadline = Regex.Match(s.CleanText,
                    @"^(?<name>\p{Lu}\p{Ll}+(?:\s+\p{Lu}\p{Ll}+)?)\s+(?:kiểm lại|kiểm tra|gửi|cập nhật|báo cáo|hoàn thành|xử lý)\b",
                    RegexOptions.CultureInvariant);
                assignee = explicitAssignment.Success
                    ? explicitAssignment.Groups["name"].Value.Trim()
                    : namedDeadline.Success &&
                        !Regex.Split(namedDeadline.Groups["name"].Value.Trim(), @"\s+").Any(NonAssigneeNameWords.Contains) &&
                        DeadlineRx.IsMatch(s.CleanText) && !lower.Contains('?')
                        ? namedDeadline.Groups["name"].Value.Trim()
                        : "Chưa chỉ định";
            }

            var uncertain = s.RawText.Contains("[Cần xác minh]", StringComparison.OrdinalIgnoreCase) ||
                s.RawText.Contains("[Nhãn giọng dự kiến]", StringComparison.OrdinalIgnoreCase);
            if (uncertain) assignee = "Cần xác minh";
            var deadlineMatch = DeadlineRx.Match(s.CleanText);
            var deadline = uncertain ? "Cần xác minh" : deadlineMatch.Success ? deadlineMatch.Value.Trim() : "Chưa nêu rõ";

            var ts = !string.IsNullOrWhiteSpace(s.Timestamp) ? $"`[{s.Timestamp}]`" : "—";
            rows.Add((s.CleanText, assignee, deadline, ts));
        }
        return rows;
    }

    private static HashSet<string> Tokenize(string text)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in TokenRx.Matches(text))
        {
            var tok = m.Value.ToLowerInvariant();
            if (!StopWords.Contains(tok)) set.Add(tok);
        }
        return set;
    }

    private static double JaccardSimilarity(HashSet<string> a, HashSet<string> b)
    {
        if (a.Count == 0 || b.Count == 0) return 0;
        int inter = a.Count(tok => b.Contains(tok));
        return (double)inter / (a.Count + b.Count - inter);
    }

    private static string FormatSentenceCitation(ScoredSentence s)
    {
        var ts = !string.IsNullOrWhiteSpace(s.Timestamp) ? $"`[{s.Timestamp}]` " : "";
        var sp = !string.IsNullOrWhiteSpace(s.Speaker) ? $"**{s.Speaker}:** " : "";
        return $"{ts}{sp}{s.CleanText}";
    }

    private static bool IsLikelySpeakerLabel(string rawLabel)
    {
        var label = rawLabel.Trim();
        if (string.IsNullOrWhiteSpace(label)) return false;
        if (label.Contains("http", StringComparison.OrdinalIgnoreCase)) return false;
        if (NonSpeakerPrefixes.Contains(label)) return false;

        // Reject numbered headings like "Bước 1", "Phần 2", "Step 3", "Mục 4"
        var firstWord = label.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(firstWord) &&
            (firstWord.Equals("bước", StringComparison.OrdinalIgnoreCase) ||
             firstWord.Equals("phần", StringComparison.OrdinalIgnoreCase) ||
             firstWord.Equals("mục", StringComparison.OrdinalIgnoreCase) ||
             firstWord.Equals("step", StringComparison.OrdinalIgnoreCase) ||
             firstWord.Equals("item", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }
        return true;
    }

    private static bool LooksPredominantlyEnglish(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        int letters = 0;
        int vietnameseDiacritics = 0;
        foreach (char c in text)
        {
            if (char.IsLetter(c))
            {
                letters++;
                if (c > 127) vietnameseDiacritics++;
            }
        }
        if (letters < 15) return false;
        return (double)vietnameseDiacritics / letters < 0.03;
    }

    private static string EscapePipe(string text) => text.Replace("|", "/").Replace("\r", " ").Replace("\n", " ");
}
