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

    public static (byte[] Bytes, string Mime, string Extension) Export(MeetingRecord m, string format, bool includeTranscript = true, bool includeNotes = true)
    {
        if (format == "docx") return (Docx(m, includeTranscript, includeNotes), "application/vnd.openxmlformats-officedocument.wordprocessingml.document", ".docx");
        if (format == "xlsx") return (Xlsx(m), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", ".xlsx");
        var (content, mime, ext) = ExportService.Export(m, format);
        var utf8 = new UTF8Encoding(true);
        return (utf8.GetPreamble().Concat(utf8.GetBytes(content)).ToArray(), mime, ext);
    }

    // Shared with the native preview and Word writer. Preserve empty boundary cells
    // and escaped literal pipes instead of shifting columns.
    public static string[] ParseMarkdownCells(string line)
    {
        line=line.Trim();
        if(!line.StartsWith('|')||!line.EndsWith('|')||line.Length<2)return Array.Empty<string>();
        var cells=new List<string>();var cell=new StringBuilder();
        for(int i=1;i<line.Length-1;i++)
        {
            var c=line[i];
            if(c=='\\'&&i+1<line.Length-1&&(line[i+1]=='|'||line[i+1]=='\\'))
            {cell.Append(line[++i]);continue;}
            if(c=='|'){cells.Add(cell.ToString().Trim());cell.Clear();continue;}
            cell.Append(c);
        }
        cells.Add(cell.ToString().Trim());return cells.ToArray();
    }
    private static bool IsDivider(string[] cells)=>cells.Length>0&&cells.All(c=>Regex.IsMatch(c,@"^:?-{1,}:?$"));
    private static string Header(string cell)=>Regex.Replace(cell.Trim().Trim('*','_','`').ToLowerInvariant(),@"\s+"," ");
    public sealed record ActionExportPreview(List<string[]> Rows,int SkippedRows);
    public static ActionExportPreview PreviewActions(MeetingRecord m)
    {
        var rows=new List<string[]>();int skipped=0;
        var lines=(m.SummaryMarkdown??"").Replace("\r","").Split('\n');
        for(int i=0;i+1<lines.Length;i++)
        {
            var header=ParseMarkdownCells(lines[i]);var divider=ParseMarkdownCells(lines[i+1]);
            if(header.Length<3||divider.Length!=header.Length||!IsDivider(divider))continue;
            var normalized=header.Select(Header).ToArray();
            int Column(params string[] aliases)
            {
                var found=normalized.Select((v,k)=>(v,k)).Where(x=>aliases.Contains(x.v)).Select(x=>x.k).ToArray();
                return found.Length==1?found[0]:-1;
            }
            int task=Column("đầu việc","đầu việc cụ thể","công việc","công việc cần làm","nhiệm vụ","task","action","action item","action items");
            int owner=Column("người phụ trách","phụ trách","người thực hiện","assignee","owner","responsible person");
            int due=Column("thời hạn","hạn","hạn chót","ngày hoàn thành","deadline","due date","due");
            int index=Column("stt","#","no","no.","số thứ tự");
            int source=Column("mốc","mốc thời gian","mốc / ghi chú","dẫn chứng","nguồn","ghi chú","timestamp","evidence","reference","notes");
            if(task<0||owner<0||due<0)continue;
            i++;
            for(;i+1<lines.Length;i++)
            {
                var cells=ParseMarkdownCells(lines[i+1]);
                if(cells.Length==0||IsDivider(cells))break;
                // A new header+divider must not be treated as an action.
                if(i+2<lines.Length&&IsDivider(ParseMarkdownCells(lines[i+2])))break;
                if(cells.Length!=header.Length||string.IsNullOrWhiteSpace(cells[task])){skipped++;continue;}
                rows.Add(new[]{index>=0&&!string.IsNullOrWhiteSpace(cells[index])?cells[index]:(rows.Count+1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    cells[task],cells[owner],cells[due],
                    string.Join(" · ",new[]{source>=0?cells[source]:""}.Concat(
                        Enumerable.Range(0,cells.Length).Where(k=>k!=index&&k!=task&&k!=owner&&k!=due&&k!=source&&!string.IsNullOrWhiteSpace(cells[k]))
                            .Select(k=>$"{header[k]}: {cells[k]}")).Where(x=>!string.IsNullOrWhiteSpace(x))),
                    "Cần đối chiếu lời thoại"});
            }
        }
        return new(rows,skipped);
    }
    public static List<string[]> ActionRows(MeetingRecord m)=>PreviewActions(m).Rows;

    private static byte[] Docx(MeetingRecord m,bool includeTranscript,bool includeNotes)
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
            Para("Biên bản có hỗ trợ AI. Đối chiếu số liệu, người phụ trách và thời hạn trước khi phát hành.", false, 20, "7A4F00"));
        if (m.SummaryNeedsReview) body.Add(Para(m.SummaryProviderUsed=="Google Gemini Audio trực tiếp"?"DỰ THẢO: biên bản Gemini Audio trực tiếp cần nghe đối chiếu.":"CẢNH BÁO: lời thoại đã thay đổi; biên bản cần cập nhật.",true,22,"A30000"));
        XElement? table = null;
        var summaryLines=(m.SummaryMarkdown ?? "").Replace("\r","").Split('\n');
        for(int lineIndex=0;lineIndex<summaryLines.Length;lineIndex++)
        {
            var line=summaryLines[lineIndex].Trim();
            if(MeetingFlowDiagram.TryRead(summaryLines,lineIndex,out var steps,out var last))
            {
                table=null;
                XElement FlowRow(string label,bool arrow)
                {
                    var para=Para(label,true,arrow?28:22,arrow?"005AA8":"17365E");
                    para.AddFirst(new XElement(W+"pPr",new XElement(W+"jc",new XAttribute(W+"val","center"))));
                    var cellProps=new XElement(W+"tcPr",new XElement(W+"tcW",new XAttribute(W+"w",6500),new XAttribute(W+"type","dxa")));
                    if(!arrow)cellProps.Add(new XElement(W+"tcBorders",new[]{"top","left","bottom","right"}.Select(edge=>new XElement(W+edge,new XAttribute(W+"val","single"),new XAttribute(W+"sz",9),new XAttribute(W+"color","3B82F6")))),
                        new XElement(W+"shd",new XAttribute(W+"fill","E8F1F9")));
                    return new XElement(W+"tr",new XElement(W+"trPr",new XElement(W+"cantSplit")),new XElement(W+"tc",cellProps,para));
                }
                var flow=new XElement(W+"tbl",new XElement(W+"tblPr",
                    new XElement(W+"tblW",new XAttribute(W+"w",6500),new XAttribute(W+"type","dxa")),
                    new XElement(W+"jc",new XAttribute(W+"val","center")),
                    new XElement(W+"tblCellMar",
                        new XElement(W+"top",new XAttribute(W+"w",120),new XAttribute(W+"type","dxa")),
                        new XElement(W+"bottom",new XAttribute(W+"w",120),new XAttribute(W+"type","dxa")))),
                    new XElement(W+"tblGrid",new XElement(W+"gridCol",new XAttribute(W+"w",6500))));
                for(int step=0;step<steps.Length;step++)
                {
                    if(step>0) flow.Add(FlowRow("↓",true));
                    flow.Add(FlowRow(steps[step],false));
                }
                body.Add(flow);body.Add(Para("Sơ đồ minh họa từ biên bản · cần đối chiếu nguồn.",false,18,"64748B"));lineIndex=last;continue;
            }
            if (line.StartsWith('|') && line.EndsWith('|'))
            {
                var cells = ParseMarkdownCells(line);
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
        if (includeNotes && !string.IsNullOrWhiteSpace(m.Notes)) { body.Add(Para("GHI CHÚ",true,26)); foreach(var line in m.Notes.Split('\n')) body.Add(Para(line)); }
        if (includeTranscript && !string.IsNullOrWhiteSpace(m.FullTranscript)) { body.Add(Para("PHỤ LỤC LỜI THOẠI", true, 26)); foreach(var line in m.FullTranscript.Split('\n')) body.Add(Para(line)); }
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
