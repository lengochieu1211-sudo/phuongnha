using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using MeetingAI.Core.Models;

namespace MeetingAI.Core.Services;

public static class OfficeExportService
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/package/2006/content-types";

    public static (byte[] Bytes, string Mime, string Extension) Export(MeetingRecord m, string format)
    {
        if (format == "docx") return (Docx(m), "application/vnd.openxmlformats-officedocument.wordprocessingml.document", ".docx");
        if (format == "xlsx") return (Xlsx(m), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", ".xlsx");
        var (content, mime, ext) = ExportService.Export(m, format);
        var utf8 = new UTF8Encoding(true);
        return (utf8.GetPreamble().Concat(utf8.GetBytes(content)).ToArray(), mime, ext);
    }

    public static List<string[]> ActionRows(MeetingRecord m)
    {
        // Only the exact task/owner/due-date table is exported. Never invent missing values.
        var rows = new List<string[]>();
        bool matched = false;
        foreach (var raw in (m.SummaryMarkdown ?? "").Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith('|') || !line.EndsWith('|')) { matched = false; continue; }
            var cells = line.Trim('|').Split('|').Select(c => c.Trim()).ToArray();
            if (cells.Length < 4) { matched = false; continue; }
            if (cells.All(x => Regex.IsMatch(x, @"^[:\-\s]*$"))) continue;
            var header = cells[1].ToLowerInvariant();
            if ((header.Contains("đầu việc") || header.Contains("công việc") || header == "task") &&
                (cells[2].Contains("phụ trách", StringComparison.OrdinalIgnoreCase) || cells[2].Equals("Assignee", StringComparison.OrdinalIgnoreCase)) &&
                (cells[3].Contains("thời hạn", StringComparison.OrdinalIgnoreCase) || cells[3].Contains("deadline", StringComparison.OrdinalIgnoreCase)))
            { matched = true; continue; }
            if (!matched || !int.TryParse(cells[0], out _)) { matched = false; continue; }
            if (string.IsNullOrWhiteSpace(cells[1])) continue;
            rows.Add(new[] { cells[0], cells[1], cells[2], cells[3], cells.Length > 4 ? cells[4] : "", "Cần đối chiếu lời thoại" });
        }
        return rows;
    }

    private static byte[] Docx(MeetingRecord m)
    {
        XElement Para(string text, bool bold = false, int size = 22, string? color = null)
        {
            var prop = new XElement(W+"rPr", new XElement(W+"rFonts", new XAttribute(W+"ascii","Arial"), new XAttribute(W+"hAnsi","Arial")),
                new XElement(W+"sz", new XAttribute(W+"val",size)),
                bold ? new XElement(W+"b") : null, color != null ? new XElement(W+"color", new XAttribute(W+"val",color)) : null);
            return new XElement(W+"p", new XElement(W+"r", prop, new XElement(W+"t", new XAttribute(XNamespace.Xml+"space","preserve"), Clean(text))));
        }
        var body = new XElement(W+"body");
        if (m.SummaryTemplateId == "phanvu") body.Add(Para("PHAN VŨ – MẪU DỰ THẢO", true, 24, "08294D"));
        if (m.SummaryTemplateId == "construction") body.Add(Para("CÔNG TY CỔ PHẦN CÔNG NGHIỆP AN PHÚ", true, 22, "005AA8"));
        body.Add(Para("BIÊN BẢN CUỘC HỌP", true, 34, "08294D"), Para(m.Title,true,28),
            Para($"Ngày: {m.CreatedAt:dd/MM/yyyy HH:mm} • Thời lượng: {SttService.FormatTimestamp(m.DurationSeconds)}"),
            Para("Dự thảo: cần kiểm tra lời thoại, số liệu, người phụ trách và thời hạn trước khi phát hành.", false, 20, "7A4F00"));
        if (m.SummaryNeedsReview) body.Add(Para(m.SummaryProviderUsed=="Google Gemini Audio trực tiếp"?"DỰ THẢO: biên bản Gemini Audio trực tiếp cần nghe đối chiếu.":"CẢNH BÁO: lời thoại đã thay đổi; biên bản cần cập nhật.",true,22,"A30000"));
        XElement? table = null;
        foreach(var raw in (m.SummaryMarkdown ?? "").Replace("\r","").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('|') && line.EndsWith('|'))
            {
                var cells = line.Trim('|').Split('|').Select(c => c.Trim()).ToArray();
                if (cells.All(x => Regex.IsMatch(x, @"^[:\-\s]*$"))) continue;
                bool header = table == null;
                if (header)
                {
                    table = new XElement(W+"tbl",new XElement(W+"tblPr",
                        new XElement(W+"tblW",new XAttribute(W+"w",5000),new XAttribute(W+"type","pct")),
                        new XElement(W+"tblBorders",new[]{"top","left","bottom","right","insideH","insideV"}.Select(edge =>
                            new XElement(W+edge,new XAttribute(W+"val","single"),new XAttribute(W+"sz",4),new XAttribute(W+"color","CBD5E1"))))),
                        new XElement(W+"tblGrid",cells.Select(_ => new XElement(W+"gridCol",new XAttribute(W+"w",Math.Max(900,9000/cells.Length))))));
                    body.Add(table);
                }
                table!.Add(new XElement(W+"tr", header?new XElement(W+"trPr",new XElement(W+"tblHeader")):null,
                    cells.Select(c => new XElement(W+"tc",header?new XElement(W+"tcPr",new XElement(W+"shd",new XAttribute(W+"fill","E8F1F9"))):null,Para(c,header,20)))));
                continue;
            }
            table = null;
            if (line.StartsWith('#')) body.Add(Para(line.TrimStart('#',' '), true, 26, "005AA8"));
            else body.Add(Para(line.Replace("**", "")));
        }
        if (!string.IsNullOrWhiteSpace(m.Notes)) { body.Add(Para("GHI CHÚ",true,26)); foreach(var line in m.Notes.Split('\n')) body.Add(Para(line)); }
        if (!string.IsNullOrWhiteSpace(m.FullTranscript)) { body.Add(Para("PHỤ LỤC LỜI THOẠI", true, 26)); foreach(var line in m.FullTranscript.Split('\n')) body.Add(Para(line)); }
        body.Add(new XElement(W+"sectPr", new XElement(W+"pgSz",new XAttribute(W+"w",11906),new XAttribute(W+"h",16838)),
            new XElement(W+"pgMar",new XAttribute(W+"top",950),new XAttribute(W+"right",1134),new XAttribute(W+"bottom",950),new XAttribute(W+"left",1134))));
        return Package("word/document.xml","application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml",
            new XElement(W+"document",body), null);
    }

    private static byte[] Xlsx(MeetingRecord m)
    {
        var rows = new List<string[]> { new[] {"STT","Đầu việc","Người phụ trách","Thời hạn","Mốc / Ghi chú","Trạng thái"} };
        rows.AddRange(ActionRows(m));
        if (m.SummaryNeedsReview) foreach (var row in rows.Skip(1)) row[5] = m.SummaryProviderUsed=="Google Gemini Audio trực tiếp"?"Dự thảo Gemini Audio – cần kiểm tra":"Biên bản cũ – cần cập nhật";
        var data = new XElement(S+"sheetData", rows.Select((row,i) => new XElement(S+"row",new XAttribute("r",i+1),
            row.Select((cell,j) => new XElement(S+"c",new XAttribute("r",$"{(char)('A'+j)}{i+1}"),new XAttribute("t","inlineStr"),
                new XElement(S+"is",new XElement(S+"t",new XAttribute(XNamespace.Xml+"space","preserve"),Clean(cell))))))));
        var sheet = new XElement(S+"worksheet",
            new XElement(S+"cols",new[]{8,55,26,23,26,28}.Select((width,i)=>new XElement(S+"col",new XAttribute("min",i+1),new XAttribute("max",i+1),new XAttribute("width",width),new XAttribute("customWidth",1)))),
            data, new XElement(S+"autoFilter",new XAttribute("ref",$"A1:F{rows.Count}")));
        var book = new XElement(S+"workbook",new XAttribute(XNamespace.Xmlns+"r",R),new XElement(S+"sheets",new XElement(S+"sheet",new XAttribute("name","Công việc"),new XAttribute("sheetId",1),new XAttribute(R+"id","rId1"))));
        return Package("xl/workbook.xml","application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml",book,sheet);
    }
    private static byte[] Package(string mainPath,string mime,XElement document,XElement? sheet)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms,ZipArchiveMode.Create,true))
        {
            void Add(string name,XElement content)
            {
                using var stream = zip.CreateEntry(name,CompressionLevel.Optimal).Open();
                new XDocument(new XDeclaration("1.0","UTF-8","yes"),content).Save(stream);
            }
            XElement Rel(string target,string type) => new(P+"Relationship",new XAttribute("Id","rId1"),new XAttribute("Type",R.NamespaceName+"/"+type),new XAttribute("Target",target));
            XElement Override(string path,string type) => new(C+"Override",new XAttribute("PartName","/"+path),new XAttribute("ContentType",type));
            Add("[Content_Types].xml",new XElement(C+"Types",
                new XElement(C+"Default",new XAttribute("Extension","rels"),new XAttribute("ContentType","application/vnd.openxmlformats-package.relationships+xml")),
                new XElement(C+"Default",new XAttribute("Extension","xml"),new XAttribute("ContentType","application/xml")),
                Override(mainPath,mime),sheet!=null?Override("xl/worksheets/sheet1.xml","application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"):null));
            Add("_rels/.rels",new XElement(P+"Relationships",Rel(mainPath,"officeDocument")));
            Add(mainPath,document);
            if (sheet!=null)
            {
                Add("xl/_rels/workbook.xml.rels",new XElement(P+"Relationships",Rel("worksheets/sheet1.xml","worksheet")));
                Add("xl/worksheets/sheet1.xml",sheet);
            }
        }
        return ms.ToArray();
    }
    private static string Clean(string? text) => string.Concat((text??"").EnumerateRunes().Where(r => r.Value == 9 || r.Value == 10 || r.Value == 13 || r.Value >= 32 && r.Value != 0xFFFE && r.Value != 0xFFFF).Select(r => r.ToString()));
}
