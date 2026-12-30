using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Text.RegularExpressions;

namespace MeetingAI.Native;
internal static class MinutesDocument
{
    // Render local text only; no HTML, external resources or clickable links.
    // Original Markdown stays in editable field/export, never rewritten by preview.
    internal static FlowDocument Build(string text,Brush foreground,Brush accent,Brush accentSoft)
    {
        var doc=new FlowDocument { FontFamily=new FontFamily("Segoe UI"),FontSize=14,Foreground=foreground,
            PagePadding=new Thickness(14),ColumnWidth=double.PositiveInfinity,LineHeight=22 };
        foreach(var raw in text.Replace("\r\n","\n").Split('\n'))
        {
            var line=raw.TrimEnd();
            if(string.IsNullOrWhiteSpace(line))continue;
            var p=new Paragraph{Margin=new Thickness(0,0,0,5)};
            var h=Regex.Match(line,@"^(#{1,6})\s+(.+)");
            if(h.Success){var depth=h.Groups[1].Value.Length;line=h.Groups[2].Value;p.FontSize=depth==1?23:depth==2?17:15;p.FontWeight=FontWeights.Bold;p.Foreground=depth==1?foreground:accent;p.Margin=new Thickness(0,depth==1?10:13,0,8);}
            else if(line.StartsWith("> ")){line=line[2..];p.Background=accentSoft;p.BorderBrush=accent;p.BorderThickness=new Thickness(3,0,0,0);p.Padding=new Thickness(11,7,9,7);p.Margin=new Thickness(0,5,0,8);}
            else if(line.StartsWith("- ")||line.StartsWith("* ")){line="• "+line[2..];p.Margin=new Thickness(10,0,0,4);}
            // Markdown emphasis preview. Table source and all unrecognized syntax remain literal.
            var parts=Regex.Split(line,@"(\*\*[^*]+\*\*|`[^`]+`)");
            foreach(var part in parts)
            {
                if(part.StartsWith("**")&&part.EndsWith("**")&&part.Length>4)
                    p.Inlines.Add(new Bold(new Run(part[2..^2])));
                else if(part.StartsWith("`")&&part.EndsWith("`")&&part.Length>2)
                    p.Inlines.Add(new Run(part[1..^1]));
                else p.Inlines.Add(new Run(part));
            }
            doc.Blocks.Add(p);
        }
        if(doc.Blocks.Count==0)doc.Blocks.Add(new Paragraph(new Run("Chưa có biên bản. Chọn Tóm tắt sau khi có lời thoại.")));
        return doc;
    }
}
