using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Text.RegularExpressions;

namespace MeetingAI.Native;
internal static class MinutesDocument
{
    // Local FlowDocument, never executes HTML or resolves external resources.
    // Preserve Markdown in the editor and exports; the preview is derived only.
    internal static FlowDocument Build(string text,Brush foreground,Brush accent,Brush accentSoft)
    {
        var doc=new FlowDocument { FontFamily=new FontFamily("Segoe UI"),FontSize=14,Foreground=foreground,
            PagePadding=new Thickness(14),ColumnWidth=double.PositiveInfinity,LineHeight=22 };
        var lines=text.Replace("\r\n","\n").Replace("\r","\n").Split('\n');
        for(int i=0;i<lines.Length;i++)
        {
            var line=lines[i].TrimEnd();
            if(string.IsNullOrWhiteSpace(line))continue;
            var trimmed=line.Trim();
            if(MeetingAI.Core.Services.MeetingFlowDiagram.TryRead(lines,i,out var steps,out var last))
            {
                // Editable, printable FlowDocument boxes. No browser, external image or generated facts.
                var flow=new Table{CellSpacing=0,Margin=new Thickness(16,5,16,12)};
                flow.Columns.Add(new TableColumn{Width=new GridLength(1,GridUnitType.Star)});
                var group=new TableRowGroup();flow.RowGroups.Add(group);
                TableRow FlowRow(string value,bool arrow)
                {
                    var p=new Paragraph(new Run(value)){TextAlignment=TextAlignment.Center,FontWeight=FontWeights.SemiBold,
                        FontSize=arrow?20:14,Foreground=arrow?accent:foreground,Margin=new Thickness(0)};
                    var cell=new TableCell(p){Padding=arrow?new Thickness(0,0,0,0):new Thickness(12,8,12,8)};
                    if(!arrow){cell.Background=accentSoft;cell.BorderBrush=accent;cell.BorderThickness=new Thickness(1);}
                    var row=new TableRow();row.Cells.Add(cell);return row;
                }
                for(int step=0;step<steps.Length;step++)
                {
                    if(step>0)group.Rows.Add(FlowRow("↓",true));
                    group.Rows.Add(FlowRow(steps[step],false));
                }
                doc.Blocks.Add(flow);
                doc.Blocks.Add(new Paragraph(new Run("Sơ đồ minh họa từ biên bản · cần đối chiếu nguồn.")){FontSize=12,FontStyle=FontStyles.Italic,
                    TextAlignment=TextAlignment.Center,Margin=new Thickness(0,0,0,10)});
                i=last;continue;
            }
            // Match the original web client's Markdown table convention, with
            // bounded columns; malformed/overwide rows fall back to source text.
            if(IsTableRow(trimmed)&&i+1<lines.Length&&IsDivider(lines[i+1].Trim()))
            {
                var headers=Cells(trimmed);
                if(headers.Length is >=1 and <=12&&Cells(lines[i+1].Trim()).Length==headers.Length)
                {
                    var table=new Table{CellSpacing=0,Margin=new Thickness(0,5,0,10)};
                    foreach(var _ in headers)table.Columns.Add(new TableColumn{Width=new GridLength(1,GridUnitType.Star)});
                    var group=new TableRowGroup();table.RowGroups.Add(group);
                    group.Rows.Add(Row(headers,true,accent,accentSoft));
                    i++;
                    while(i+1<lines.Length&&IsTableRow(lines[i+1].Trim())&&!IsDivider(lines[i+1].Trim())&&Cells(lines[i+1].Trim()).Length==headers.Length)
                        group.Rows.Add(Row(Cells(lines[++i].Trim()),false,accent,accentSoft));
                    doc.Blocks.Add(table);continue;
                }
            }
            var p=new Paragraph{Margin=new Thickness(0,0,0,5)};
            var h=Regex.Match(line,@"^(#{1,6})\s+(.+)");
            if(h.Success){var depth=h.Groups[1].Value.Length;line=h.Groups[2].Value;p.FontSize=depth==1?23:depth==2?17:15;p.FontWeight=FontWeights.Bold;p.Foreground=depth==1?foreground:accent;p.Margin=new Thickness(0,depth==1?10:13,0,8);}
            else if(line.StartsWith("> ")){line=line[2..];p.Background=accentSoft;p.BorderBrush=accent;p.BorderThickness=new Thickness(3,0,0,0);p.Padding=new Thickness(11,7,9,7);p.Margin=new Thickness(0,5,0,8);}
            else if(line.StartsWith("- ")||line.StartsWith("* ")){line="• "+line[2..];p.Margin=new Thickness(10,0,0,4);}
            else if(Regex.IsMatch(line,@"^\d+\.\s+"))p.Margin=new Thickness(10,0,0,4);
            else if(trimmed is "---" or "***" or "___"){p.BorderBrush=accent;p.BorderThickness=new Thickness(0,0,0,1);p.Margin=new Thickness(0,6,0,6);line="";}
            AddInlines(p,line);doc.Blocks.Add(p);
        }
        if(doc.Blocks.Count==0)doc.Blocks.Add(new Paragraph(new Run("Chưa có biên bản. Chọn Tóm tắt sau khi có lời thoại.")));
        return doc;
    }
    private static bool IsTableRow(string line)=>line.Length>2&&line.StartsWith('|')&&line.EndsWith('|');
    private static string[] Cells(string line)=>MeetingAI.Core.Services.OfficeExportService.ParseMarkdownCells(line);
    private static bool IsDivider(string line)=>IsTableRow(line)&&Cells(line).All(x=>Regex.IsMatch(x,@"^:?-{1,}:?$"));
    private static TableRow Row(string[] cells,bool header,Brush accent,Brush accentSoft)
    {
        var row=new TableRow();
        if(header){row.Background=accentSoft;row.FontWeight=FontWeights.SemiBold;}
        foreach(var c in cells)
        {
            var p=new Paragraph{Margin=new Thickness(0)};AddInlines(p,c);
            row.Cells.Add(new TableCell(p){BorderBrush=accent,BorderThickness=new Thickness(.5),Padding=new Thickness(6,4,6,4)});
        }
        return row;
    }
    private static void AddInlines(Paragraph p,string line)
    {
        foreach(var part in Regex.Split(line,@"(\*\*[^*]+\*\*|\*[^*]+\*|`[^`]+`)"))
        {
            if(part.StartsWith("**")&&part.EndsWith("**")&&part.Length>4)p.Inlines.Add(new Bold(new Run(part[2..^2])));
            else if(part.StartsWith('*')&&part.EndsWith('*')&&part.Length>2)p.Inlines.Add(new Italic(new Run(part[1..^1])));
            else if(part.StartsWith('`')&&part.EndsWith('`')&&part.Length>2)p.Inlines.Add(new Run(part[1..^1]){FontFamily=new FontFamily("Consolas")});
            else p.Inlines.Add(new Run(part));
        }
    }
}
