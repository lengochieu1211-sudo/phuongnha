using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Documents;

namespace MeetingAI.Native;

/// <summary>Read-only local Markdown rendering with the same safe parser as meeting minutes. No HTML or network resources.</summary>
public sealed class ChatMarkdownView : RichTextBox
{
    public static readonly DependencyProperty MarkdownProperty=DependencyProperty.Register(
        nameof(Markdown),typeof(string),typeof(ChatMarkdownView),new PropertyMetadata("",(d,_)=>((ChatMarkdownView)d).Refresh()));
    public string Markdown { get=>(string)GetValue(MarkdownProperty); set=>SetValue(MarkdownProperty,value); }
    public ChatMarkdownView()
    {
        IsReadOnly=true;IsDocumentEnabled=false;BorderThickness=new Thickness(0);Padding=new Thickness(0);
        Background=Brushes.Transparent;VerticalScrollBarVisibility=ScrollBarVisibility.Disabled;HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;
        SetResourceReference(ForegroundProperty,"TextColor");
        Loaded+=(_,_)=>Refresh();
    }
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if(e.Property==ForegroundProperty&&IsLoaded)Dispatcher.BeginInvoke(new Action(Refresh));
    }
    private void Refresh()
    {
        // Virtualized chat items render only when realized. Empty or recycled data is safe.
        var fg=TryFindResource("TextColor") as Brush??Brushes.White;
        var accent=TryFindResource("Blue") as Brush??Brushes.DodgerBlue;
        var soft=TryFindResource("AccentSoft") as Brush??Brushes.SlateGray;
        var doc=MinutesDocument.Build(Markdown??"",fg,accent,soft);
        doc.PagePadding=new Thickness(0);doc.FontSize=13;doc.LineHeight=19;doc.ColumnWidth=double.PositiveInfinity;
        Document=doc;
    }
}
