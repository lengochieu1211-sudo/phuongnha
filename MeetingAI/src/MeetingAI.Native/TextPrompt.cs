using System.Windows;
using System.Windows.Controls;
namespace MeetingAI.Native;
internal sealed class TextPrompt : Window
{
    private readonly TextBox _box;
    public string Value => _box.Text;
    public TextPrompt(string title,string label,string value,bool multiline=false)
    {
        Title=title; Width=multiline?650:440; Height=multiline?430:190; WindowStartupLocation=WindowStartupLocation.CenterOwner;WindowWorkArea.Configure(this);
        var root=new DockPanel{Margin=new Thickness(16)};
        var text=new TextBlock{Text=label,Margin=new Thickness(0,0,0,8)};DockPanel.SetDock(text,Dock.Top);root.Children.Add(text);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,10,0,0)};
        var ok=new Button{Content="Lưu",Width=90,IsDefault=true,Margin=new Thickness(4)};ok.Click+=(_,_)=>DialogResult=true;
        buttons.Children.Add(ok);buttons.Children.Add(new Button{Content="Hủy",IsCancel=true,Width=90,Margin=new Thickness(4)});DockPanel.SetDock(buttons,Dock.Bottom);root.Children.Add(buttons);
        _box=new TextBox{Text=value,AcceptsReturn=multiline,TextWrapping=multiline?TextWrapping.Wrap:TextWrapping.NoWrap,VerticalScrollBarVisibility=multiline?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled};
        root.Children.Add(_box);Content=root;Loaded+=(_,_)=>_box.Focus();
    }
}
