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
        WindowStartupLocation=WindowStartupLocation.CenterOwner;WindowWorkArea.Configure(this);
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
    readonly string[] _names={"Ghi âm và kiểm tra âm thanh","Cài đặt Whisper cục bộ","Chọn AI tóm tắt","Kiểm tra lời thoại","Đọc và chỉnh biên bản","Xuất hồ sơ"};
    readonly string[] _tips={"Chọn Loa + Micro hoặc từng nguồn. Ghi thử 20 giây để kiểm tra âm thanh trước cuộc họp. Phụ đề trực tiếp mặc định tắt.","Cài đặt → Lời thoại & Whisper → Whisper Offline. Tải model một lần, chọn model và lưu cài đặt. Small là lựa chọn cân bằng.","Chọn độc lập STT và AI. Với dữ liệu nội bộ, chọn Xử lý cục bộ.","Mở Lời thoại, tìm và nghe lại theo mốc thời gian. Chỉ xác nhận đoạn đã kiểm tra.","Kiểm tra tên, số lượng, thời hạn và đoạn chưa chắc chắn trước khi xuất.","Xuất Word, Excel, Markdown, TXT, SRT hoặc in PDF."};
    readonly string[] _images={"studio.png","whisper.png","provider.png","transcript.png","minutes.png","minutes.png"};
    readonly Image _image=new(){Stretch=Stretch.Uniform};
    readonly TextBlock _title=new(){FontSize=20,FontWeight=FontWeights.SemiBold},_tip=new(){TextWrapping=TextWrapping.Wrap},_counter=new(){VerticalAlignment=VerticalAlignment.Center};
    int _index;
    internal NativeGuideWindow(Window owner,string root):base(owner,"Hướng dẫn & phiên bản",910,720)
    {
        var dock=new DockPanel{Margin=new Thickness(16)};
        var header=new StackPanel();header.Children.Add(_title);header.Children.Add(_tip);
        header.Children.Add(new TextBlock{Text="Ảnh thật từ bản Native TEST.28 (dữ liệu kiểm thử).",FontSize=11,Margin=new Thickness(0,6,0,6)});
        DockPanel.SetDock(header,Dock.Top);dock.Children.Add(header);
        var bottom=new StackPanel{Margin=new Thickness(0,8,0,0)};
        var actions=new DockPanel();actions.Children.Add(_counter);
        var buttons=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        buttons.Children.Add(Action("Trước",()=>{if(_index>0){_index--;ShowPage();}}));buttons.Children.Add(Action("Tiếp",()=>{if(_index<_names.Length-1){_index++;ShowPage();}else Close();}));buttons.Children.Add(Action("Bỏ qua / Đóng",Close,true));actions.Children.Add(buttons);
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

internal sealed class NativeGuidePanel : UserControl
{
    private readonly Dictionary<string,FrameworkElement> _anchors=new();
    internal int SectionCount=>_anchors.Count;
    internal NativeGuidePanel(Window owner,string root,Action quickTips,Action studio)
    {
        Resources.MergedDictionaries.Add(owner.Resources);
        SetResourceReference(BackgroundProperty,"Surface");SetResourceReference(ForegroundProperty,"TextColor");
        var page=new StackPanel{Margin=new Thickness(0,4,8,8)};
        var header=new DockPanel{Margin=new Thickness(0,0,0,10)};
        var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        actions.Children.Add(Button("Xem lại hướng dẫn nhanh",quickTips));actions.Children.Add(Button("Ghi âm mới",studio,true));
        DockPanel.SetDock(actions,Dock.Right);header.Children.Add(actions);
        var title=new StackPanel();
        title.Children.Add(new TextBlock{Text="Hướng dẫn sử dụng",FontSize=22,FontWeight=FontWeights.SemiBold});
        title.Children.Add(new TextBlock{Text="Từ ghi âm đến biên bản đã đối chiếu. Ảnh thật từ Native TEST.28, dữ liệu kiểm thử.",TextWrapping=TextWrapping.Wrap,FontSize=12});header.Children.Add(title);page.Children.Add(header);
        var index=new WrapPanel{Margin=new Thickness(0,0,0,12)};page.Children.Add(index);
        void Add(string id,string shortTitle,string titleText,string[] steps,string? image=null,string? caption=null)
        {
            index.Children.Add(Button(shortTitle,()=>{if(_anchors.TryGetValue(id,out var target))target.BringIntoView();}));
            var stack=new StackPanel();
            stack.Children.Add(new TextBlock{Text=shortTitle,FontSize=11,FontWeight=FontWeights.SemiBold,Foreground=Brushes.DodgerBlue});
            stack.Children.Add(new TextBlock{Text=titleText,FontSize=17,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,3,0,9)});
            foreach(var step in steps)stack.Children.Add(new TextBlock{Text="• "+step,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,7)});
            if(image!=null){
                var src=new BitmapImage(new Uri("pack://application:,,,/MeetingAI.Native;component/Guide/"+image,UriKind.Absolute));
                var img=new Image{Source=src,Stretch=Stretch.Uniform,MaxHeight=420,HorizontalAlignment=HorizontalAlignment.Left,Cursor=System.Windows.Input.Cursors.Hand};
                img.MouseLeftButtonUp+=(_,_)=>{var preview=new GuideImageWindow(owner,src,caption??titleText);preview.ShowDialog();};
                stack.Children.Add(img);stack.Children.Add(new TextBlock{Text=caption??"Ảnh thật bản Native TEST.28 · nhấn để phóng to",FontSize=11,Margin=new Thickness(0,4,0,0)});
            }
            var card=new Border{Child=stack,CornerRadius=new CornerRadius(10),BorderThickness=new Thickness(1),Padding=new Thickness(13),Margin=new Thickness(0,0,0,10)};
            card.SetResourceReference(Border.BackgroundProperty,"Panel");card.SetResourceReference(Border.BorderBrushProperty,"BorderColor");page.Children.Add(card);_anchors.Add(id,card);
        }
        Add("record","1. Ghi âm","Ghi âm hoặc nhập file",new[]{"Chọn Ghi âm cuộc họp mới, đặt tiêu đề, chọn Loa + Micro hoặc nguồn riêng.","Ghi thử 20 giây, kiểm tra mức âm. Bắt đầu ghi khi có quyền; tạm dừng/tiếp tục hoặc Dừng & lưu.","Nhập ghi âm hoặc kéo thả WAV, MP3, M4A, MP4…; Dán văn bản nếu đã có lời thoại."},"studio.png","Phòng ghi âm · thiết bị và chế độ ghi");
        Add("whisper","2. Whisper Offline","Nhận diện giọng nói cục bộ",new[]{"Mở Cài đặt → Lời thoại & Whisper. Tải/chọn Tiny, Base, Small hoặc model lớn hơn tùy máy, chọn ngôn ngữ rồi Lưu.","File dài được chia tự động; lưu tiến độ từng phần, không sửa file gốc. Chạy lại cùng audio, model và cấu hình để tiếp tục.","Chọn Chuyển lời thoại hoặc Xử lý cục bộ; tải model lần đầu cần mạng, sau đó nhận diện offline."},"whisper.png","Cài đặt STT · danh sách model");
        Add("provider","3. Chọn AI","Chọn một hoặc kết hợp STT / AI",new[]{"Whisper Offline + Nội bộ Offline: giữ audio và text trên máy.","Whisper Offline + Gemini: chỉ gửi lời thoại khi xác nhận; Gemini Audio gửi bản ghi nếu được phép.","Gemini nhanh: lập biên bản trực tiếp từ audio, không tạo lời thoại đầy đủ; cần xác nhận gửi file và phí API.","Tải đủ danh sách model từ API, chọn model được cấp quyền, kiểm tra kết nối và lưu; chọn mẫu biên bản."},"provider.png","Cài đặt AI và provider");
        Add("transcript","4. Lời thoại","Kiểm tra từng đoạn và người nói",new[]{"Tìm từ khóa, chọn đoạn và Nghe từ đoạn. Đổi nhãn người nói chỉ khi đã kiểm tra.","Đánh dấu câu không chắc chắn, chỉnh lời thoại và lưu; tạo lại biên bản khi lời thoại đổi.","Sao chép cho ChatGPT chỉ chép vào clipboard."},"transcript.png","Timeline và kiểm tra lời thoại");
        Add("summary","5. Biên bản","Tóm tắt và lập biên bản",new[]{"Chọn mẫu Phan Vũ (dự thảo) hoặc mẫu khác, bấm Xử lý & tóm tắt.","Đối chiếu quyết định thật, công việc, người phụ trách, thời hạn. Không suy diễn tên và số liệu.","Sửa, lưu và kiểm tra cảnh báo biên bản cũ. Mẫu Phan Vũ chưa phải biểu mẫu được duyệt."},"minutes.png","Biên bản và nút xử lý");
        Add("export","6. Xuất file","Xuất và lưu hồ sơ",new[]{"Word DOCX, Excel XLSX, Word cũ, Markdown, HTML, TXT, SRT; chọn nơi lưu.","PDF: dùng In PDF và chọn Microsoft Print to PDF nếu đã có; không yêu cầu WebView2.","Kiểm tra bản dự thảo trước khi chia sẻ."},"minutes.png","Nút Xuất biên bản trên màn hình");
        Add("trouble","7. Lỗi thường gặp","Xử lý lỗi",new[]{"HTTP 401/403: kiểm tra đúng khóa và quyền model. HTTP 404: tải lại danh sách model, chọn model khả dụng và lưu. Không chia sẻ API key.","Không nghe được: kiểm tra loa/micro, quyền ghi, nguồn gốc file.","Nhận diện chậm: xem % và thời gian còn lại ước tính. Bấm Dừng phân tích để giữ phần đã lưu; Base/Small phù hợp hơn CPU yếu. Không xóa file gốc.","Nhận diện sai: chọn đúng ngôn ngữ, model đa ngôn ngữ lớn hơn, thêm từ khóa và nghe lại.","Không mở được: thử thư mục có quyền ghi, xem Data/logs. Bản Native không dùng WebView2.","Bấm robot Trợ lý góc dưới phải để xem trạng thái và lưu ý; bật/tắt cảnh báo hoặc giọng đọc trong Cài đặt."},"assistant.png","Trợ lý MeetingAI · ảnh Windows TEST.28");
        Add("version","Phiên bản","Thông tin phiên bản",new[]{Program.BuildInfo,"Mốc nguồn gốc: 28/12/2026 · Kênh TEST","Dữ liệu: "+root,"Native Portable WPF, giữ nguyên bản WebView cũ. Không mở cổng web nội bộ."});
        Content=new ScrollViewer{Content=page,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    }
    static Button Button(string text,Action click,bool primary=false)
    {var b=new Button{Content=text};if(primary){b.SetResourceReference(BackgroundProperty,"Blue");b.Foreground=Brushes.White;}b.Click+=(_,_)=>click();return b;}
}
internal sealed class GuideImageWindow : ThemedDetailWindow
{
    internal GuideImageWindow(Window owner,ImageSource source,string caption):base(owner,caption,1120,820)
    {Content=new ScrollViewer{Content=new Image{Source=source,Stretch=Stretch.Uniform},VerticalScrollBarVisibility=ScrollBarVisibility.Auto};}
}
