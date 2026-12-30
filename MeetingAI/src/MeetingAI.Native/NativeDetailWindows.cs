using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MeetingAI.Native;

internal abstract class ThemedDetailWindow : Window
{
    protected ThemedDetailWindow(Window owner,string title,double width,double height)
    {
        Owner=owner;Title=title;Width=width;Height=height;MinWidth=420;MinHeight=260;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Resources.MergedDictionaries.Add(owner.Resources);
        SetResourceReference(BackgroundProperty,"Surface");SetResourceReference(ForegroundProperty,"TextColor");
        FontFamily=new FontFamily("Segoe UI");FontSize=13;
    }
    protected static Button Action(string text,System.Action callback,bool primary=false)
    {
        var b=new Button{Content=text,Padding=new Thickness(12,5,12,5)};
        if(primary){b.SetResourceReference(BackgroundProperty,"Blue");b.Foreground=Brushes.White;}
        b.Click+=(_,_)=>callback();return b;
    }
}

internal sealed class PasteMeetingWindow : ThemedDetailWindow
{
    readonly TextBox _title=new(){MaxLength=200},_body=new(){AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    private readonly Button _offlineAction,_aiAction;
    internal string MeetingName=>_title.Text.Trim();
    internal string Transcript=>_body.Text;
    internal bool UseOffline { get; private set; }
    private void Submit(bool offline){if(string.IsNullOrWhiteSpace(Transcript)){_body.Focus();return;}UseOffline=offline;DialogResult=true;}
    internal PasteMeetingWindow(Window owner):base(owner,"Dán văn bản cuộc họp",680,470)
    {
        var d=new DockPanel{Margin=new Thickness(18)};
        var header=new StackPanel();header.Children.Add(new TextBlock{Text="Tên cuộc họp (tùy chọn)",Margin=new Thickness(0,0,0,6)});header.Children.Add(_title);
        header.Children.Add(new TextBlock{Text="Nội dung văn bản",Margin=new Thickness(0,12,0,6)});
        DockPanel.SetDock(header,Dock.Top);d.Children.Add(header);
        var footer=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,10,0,0)};
        footer.Children.Add(Action("Hủy",()=>DialogResult=false));
        _offlineAction=Action("⚡ Tạo & xử lý cục bộ (Không API)",()=>Submit(true));_offlineAction.SetResourceReference(BackgroundProperty,"Green");_offlineAction.Foreground=Brushes.White;footer.Children.Add(_offlineAction);
        _aiAction=Action("Tạo & tóm tắt theo AI mặc định",()=>Submit(false),true);footer.Children.Add(_aiAction);
        DockPanel.SetDock(footer,Dock.Bottom);d.Children.Add(footer);d.Children.Add(_body);Content=d;Loaded+=(_,_)=>_title.Focus();
    }
#if MEETINGAI_NATIVE_CI
    internal bool SmokeSelect(bool offline)
    {
        _title.Text="CI Dán văn bản";_body.Text="Chúng ta thống nhất giao báo cáo vào ngày mai.";
        Loaded+=(_,_)=>Dispatcher.BeginInvoke(new System.Action(()=> (offline?_offlineAction:_aiAction).RaiseEvent(new RoutedEventArgs(Button.ClickEvent))));
        return ShowDialog()==true&&UseOffline==offline;
    }
#endif
}

internal sealed class SpeakerReviewWindow : ThemedDetailWindow
{
    readonly TextBox _speaker=new(){MaxLength=120};
    readonly CheckBox _all=new(){Content="Áp dụng cho mọi đoạn cùng người nói"},_reviewed=new(){Content="Đã nghe lại và xác minh đoạn này"};
    internal string Speaker=>_speaker.Text.Trim();
    internal bool ApplySameSpeaker=>_all.IsChecked==true;
    internal bool Reviewed=>_reviewed.IsChecked==true;
    internal SpeakerReviewWindow(Window owner,string speaker,bool needsReview):base(owner,"Sửa người nói",470,280)
    {
        var p=new StackPanel{Margin=new Thickness(18)};
        p.Children.Add(new TextBlock{Text="Tên người nói",Margin=new Thickness(0,0,0,6)});_speaker.Text=speaker;p.Children.Add(_speaker);
        _all.IsEnabled=!string.IsNullOrWhiteSpace(speaker);_all.Margin=new Thickness(0,12,0,5);
        _reviewed.IsChecked=!needsReview;p.Children.Add(_all);p.Children.Add(_reviewed);
        var footer=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};
        footer.Children.Add(Action("Hủy",()=>DialogResult=false));footer.Children.Add(Action("Lưu",()=>DialogResult=true,true));p.Children.Add(footer);Content=p;
    }
}

internal sealed class NativeGuideWindow : ThemedDetailWindow
{
    readonly string[] _names={"Ghi âm và kiểm tra âm thanh","Cài đặt Whisper cục bộ","Đọc, chỉnh sửa và xuất biên bản"};
    readonly string[] _tips={"Chọn Loa + Micro hoặc từng nguồn. Ghi thử 20 giây để kiểm tra âm thanh trước cuộc họp. Phụ đề trực tiếp mặc định tắt.","Cài đặt → Lời thoại & Whisper → Whisper Offline. Tải model một lần, chọn model và lưu cài đặt. Small là lựa chọn cân bằng.","Chọn độc lập STT và AI. Với dữ liệu nội bộ, chọn Xử lý cục bộ. Kiểm tra tên, số lượng, thời hạn và đoạn chưa chắc chắn trước khi xuất."};
    readonly string[] _images={"studio.png","whisper.png","minutes.png"};
    readonly Image _image=new(){Stretch=Stretch.Uniform};
    readonly TextBlock _title=new(){FontSize=20,FontWeight=FontWeights.SemiBold},_tip=new(){TextWrapping=TextWrapping.Wrap},_counter=new(){VerticalAlignment=VerticalAlignment.Center};
    int _index;
    internal NativeGuideWindow(Window owner,string root):base(owner,"Hướng dẫn & phiên bản",910,720)
    {
        var dock=new DockPanel{Margin=new Thickness(16)};
        var header=new StackPanel();header.Children.Add(_title);header.Children.Add(_tip);
        header.Children.Add(new TextBlock{Text="Ảnh thật từ bản Native TEST.9 (dữ liệu kiểm thử).",FontSize=11,Margin=new Thickness(0,6,0,6)});
        DockPanel.SetDock(header,Dock.Top);dock.Children.Add(header);
        var bottom=new StackPanel{Margin=new Thickness(0,8,0,0)};
        var actions=new DockPanel();actions.Children.Add(_counter);
        var buttons=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        buttons.Children.Add(Action("Trước",()=>{if(_index>0){_index--;ShowPage();}}));buttons.Children.Add(Action("Tiếp",()=>{if(_index<_names.Length-1){_index++;ShowPage();}}));buttons.Children.Add(Action("Đóng",Close,true));actions.Children.Add(buttons);
        bottom.Children.Add(actions);bottom.Children.Add(new TextBlock{Text=Program.BuildInfo,FontSize=11,TextWrapping=TextWrapping.Wrap});bottom.Children.Add(new TextBlock{Text="Dữ liệu: "+root,FontSize=11,TextWrapping=TextWrapping.Wrap});
        DockPanel.SetDock(bottom,Dock.Bottom);dock.Children.Add(bottom);dock.Children.Add(_image);
        Content=dock;ShowPage();
    }
    void ShowPage()
    {
        _title.Text=_names[_index];_tip.Text=_tips[_index];_counter.Text=$"{_index+1}/{_names.Length}";
        _image.Source=new BitmapImage(new Uri("pack://application:,,,/MeetingAI.Native;component/Guide/"+_images[_index],UriKind.Absolute));
    }
}
