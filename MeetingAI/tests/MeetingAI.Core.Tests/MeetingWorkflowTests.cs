using System.IO.Compression;
using System.Xml.Linq;
using MeetingAI.Core.Models;
using MeetingAI.Core.Services;
using Xunit;

namespace MeetingAI.Core.Tests;

public class MeetingWorkflowTests
{
    [Fact]
    public void OpenXmlDocumentsAreRealPackagesAndExcelUsesInlineStrings()
    {
        var m = new MeetingRecord
        {
            Title = "Họp kỹ thuật & tiến độ", SummaryTemplateId = "construction",
            SummaryMarkdown = """
                ## Quyết định
                - Cần đối chiếu số liệu.
                ## Công việc
                | STT | Đầu việc cụ thể | Người phụ trách | Thời hạn | Mốc |
                |---|---|---|---|---|
                | 1 | =2+2 | Chưa xác định | 30/12 | 00:10 |
                """,
            FullTranscript = "[00:10] Kiểm tra bản vẽ."
        };
        var d = OfficeExportService.Export(m, "docx");
        using var doc = new ZipArchive(new MemoryStream(d.Bytes));
        Assert.NotNull(doc.GetEntry("[Content_Types].xml"));
        var word = XDocument.Load(doc.GetEntry("word/document.xml")!.Open());
        Assert.Contains("AN PHÚ", word.Root!.Value);
        Assert.Contains(m.Title, word.Root.Value);
        var e = OfficeExportService.Export(m, "xlsx");
        using var excel = new ZipArchive(new MemoryStream(e.Bytes));
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var sheet = XDocument.Load(excel.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        Assert.Equal(2, sheet.Descendants(ns+"row").Count());
        Assert.Empty(sheet.Descendants(ns+"f"));
        Assert.Contains(sheet.Descendants(ns+"t"), t => t.Value == "=2+2");
    }

    [Fact]
    public void ActionExportDoesNotGuessOwnersOrExportUnrelatedTables()
    {
        var m = new MeetingRecord { SummaryMarkdown = "| STT | Vật tư | Số lượng | Mốc |\n|---|---|---|---|\n| 1 | Thép | 100 | 00:01 |" };
        Assert.Empty(OfficeExportService.ActionRows(m));
    }

    [Fact]
    public void SpeechProgressIsResumedOnlyWithMatchingFingerprintAndChunkCount()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "progress");
            var saved = SpeechCheckpoint.Load(path, "one", 3);
            saved.CompletedChunks = 1;
            saved.Segments.Add(new TranscriptSegment { StartSeconds = 3, EndSeconds = 7, Text = "Đã lưu" });
            saved.Save(path);
            var reopened = SpeechCheckpoint.Load(path, "one", 3);
            Assert.Equal(1, reopened.CompletedChunks);
            Assert.Single(reopened.Segments);
            Assert.Equal(0, SpeechCheckpoint.Load(path, "two", 3).CompletedChunks);
            Assert.Equal(0, SpeechCheckpoint.Load(path, "one", 4).CompletedChunks);
            var chunks = new List<AudioChunkInfo> {
                new() { StartOffsetSeconds = 0, DurationSeconds = 2 },
                new() { StartOffsetSeconds = 2, DurationSeconds = 2 },
                new() { StartOffsetSeconds = 4, DurationSeconds = 5 }
            };
            // The claimed completed chunk cannot contain a segment ending seven seconds in.
            Assert.Equal(0, SpeechCheckpoint.Load(path, "one", 3, chunks).CompletedChunks);
            File.WriteAllText(path, "{corrupt");
            Assert.Equal(0, SpeechCheckpoint.Load(path, "one", 3).CompletedChunks);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void OfflineDraftDoesNotAssignEveryActionToSpeakerOrTreatUnconfirmedDecisionAsFinal()
    {
        var input = """
            [00:01] Minh: Cần kiểm tra bản vẽ trước ngày 30/12.
            [00:15] Minh: Chưa thống nhất phương án A.
            [00:20] Minh: Đã thống nhất phương án B.
            [00:25] Lan: Tôi sẽ gửi bản vẽ ngày mai.
            """;
        var result = LocalExtractiveSummarizer.Summarize(input, "standard");
        var actions = result.Split("## 4.")[1].Split("## 5.")[0];
        Assert.Contains("Chưa chỉ định", actions);
        Assert.Contains("| Lan |", actions);
        var decisions = result.Split("## 3.")[1].Split("## 4.")[0];
        Assert.DoesNotContain("Chưa thống nhất phương án A", decisions);
        Assert.Contains("Đã thống nhất phương án B", decisions);
    }

    [Theory]
    [InlineData("Cần kiểm tra bản vẽ trước ngày 30/12.")]
    [InlineData("Phải kiểm lại số lượng trước thứ Sáu.")]
    [InlineData("Hãy cập nhật số liệu trước ngày mai.")]
    [InlineData("Nhớ gửi hồ sơ trước thứ Sáu.")]
    [InlineData("Vui Lòng kiểm tra hồ sơ trước ngày mai.")]
    public void ModalWordsAreNotAssignees(string input)
    {
        var summary=LocalExtractiveSummarizer.Summarize("[00:01] Minh: "+input,"standard");
        var actions=summary.Split("## 4.")[1].Split("## 5.")[0];
        Assert.Contains("Chưa chỉ định",actions);
    }

    [Fact]
    public void PhanVuFictionalSiteMeetingPreservesOwnerQuantityDeadlineAndUncertainty()
    {
        var text = """
            [00:01] Chưa chốt nghiệm thu khu A.
            [00:05] Minh kiểm lại 12 tấm trước thứ Sáu.
            [00:10] Khu B chưa có người phụ trách.
            [00:15] Số lượng khu C chưa nghe rõ.
            """;
        var summary=LocalExtractiveSummarizer.Summarize(text,"phanvu");
        var decisions=summary.Split("## III.")[1].Split("## IV.")[0];
        var actions=summary.Split("## IV.")[1].Split("## V.")[0];
        var risks=summary.Split("## V.")[1];
        Assert.DoesNotContain("Chưa chốt nghiệm thu khu A",decisions);
        Assert.Contains("Minh kiểm lại 12 tấm trước thứ Sáu.",actions);
        Assert.Contains("| Minh | trước thứ Sáu |",actions);
        Assert.DoesNotContain("Khu B chưa có người phụ trách",actions);
        Assert.Contains("Khu B chưa có người phụ trách",risks);
        Assert.Contains("Số lượng khu C chưa nghe rõ",risks);
        var m=new MeetingRecord {SummaryTemplateId="phanvu", SummaryMarkdown=summary, FullTranscript=text};
        foreach(var format in new[]{"docx","xlsx"})
        {
            var export=OfficeExportService.Export(m,format);
            using var zip=new ZipArchive(new MemoryStream(export.Bytes));
            var values=string.Join(" ",zip.Entries.Where(e=> e.FullName.EndsWith(".xml")).Select(e=>XDocument.Load(e.Open()).Root!.Value));
            Assert.Contains("12 tấm",values);
            Assert.Contains("thứ Sáu",values);
            if (format=="docx") Assert.Contains("chưa nghe rõ",values);
            else Assert.DoesNotContain("Khu B chưa có người phụ trách",values);
        }
    }

    [Fact]
    public void PhanVuDraftTemplateDoesNotImpersonateOfficialForm()
    {
        Assert.Equal("phanvu", new AppSettings().DefaultTemplateId);
        var summary = LocalExtractiveSummarizer.Summarize("[00:01] Minh: Cần kiểm tra chất lượng cọc.", "phanvu");
        Assert.Contains("PHAN VŨ (DỰ THẢO)", summary);
        Assert.Contains("chưa đối chiếu biểu mẫu chính thức", summary);
        Assert.Contains("Chưa xác nhận", summary);
        Assert.Contains("Bảng phân công", summary);
        var doc = OfficeExportService.Export(new MeetingRecord { SummaryTemplateId = "phanvu", SummaryMarkdown = summary }, "docx");
        using var z = new ZipArchive(new MemoryStream(doc.Bytes));
        Assert.Contains("PHAN VŨ", XDocument.Load(z.GetEntry("word/document.xml")!.Open()).Root!.Value);
    }

    [Fact]
    public void ReviewMarkerAndTentativeSpeakerAreRetainedForSummary()
    {
        var segment = new TranscriptSegment { StartSeconds = 12, EndSeconds = 14, Speaker = "Người nói 1", SpeakerInferred = true, NeedsReview = true, Text = "kiểm tra khối lượng" };
        var text = SttService.FormatSegmentsToTranscript(new[] { segment }, Array.Empty<string>());
        Assert.Contains("[00:12]", text);
        Assert.Contains("[Cần xác minh]", text);
        Assert.Contains("[Nhãn giọng dự kiến]", text);
        Assert.Contains("Người nói 1", text);
    }
}
