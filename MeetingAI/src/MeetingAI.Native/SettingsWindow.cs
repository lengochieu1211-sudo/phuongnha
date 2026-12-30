using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media;
using Microsoft.Win32;
using MeetingAI.Core.Models;
using MeetingAI.Core.Services;
namespace MeetingAI.Native;

internal sealed class SettingsWindow : Window
{
    readonly SettingsStore _store; readonly LocalWhisperManager _whisper; readonly LocalWebApiServer _command;
    readonly AppSettings _draft;
    readonly ComboBox _provider=new(),_stt=new(),_language=new(),_modelCatalog=new(),_template=new(),_summaryLanguage=new();
    readonly Slider _temperature=new(){Minimum=0,Maximum=1,TickFrequency=.05,IsSnapToTickEnabled=true};
    readonly TextBox _url=new(),_model=new(),_sttModel=new(),_customUrl=new(),_prompt=new(),_modelPath=new(){IsReadOnly=true},_systemGain=new(),_micGain=new(),_summaryPrompt=new();
    readonly PasswordBox _key=new(),_customKey=new();
    readonly CheckBox _assistant=new(){Content="Hiện trợ lý"},_alerts=new(){Content="Cảnh báo tự động"},_voice=new(){Content="Đọc cảnh báo bằng giọng Việt offline (không đọc khi ghi âm)"},_tray=new(){Content="Thu nhỏ xuống khay hệ thống khi đóng cửa sổ"};
    readonly TextBlock _status=new(){TextWrapping=TextWrapping.Wrap},_download=new(){TextWrapping=TextWrapping.Wrap};
    readonly DispatcherTimer _timer=new(){Interval=TimeSpan.FromSeconds(1)};
    LlmProviderType _current; bool _ready,_busy;
    string? _pendingDownloadId;
    private TabControl? _tabs;
    private readonly StackPanel _providerFields=new(),_offlineInfo=new(),_apiSpeech=new(),_customSpeech=new(),_localSpeech=new();
    private readonly Dictionary<LlmProviderType,RadioButton> _providerCards=new();
    private sealed record ProviderChoice(LlmProviderType Id,string Name);
    private sealed record SpeechChoice(SttProviderType Id,string Name);
    private sealed record LanguageChoice(string Id,string Name);
    public SettingsWindow(SettingsStore store,LocalWhisperManager whisper,LocalWebApiServer command,string root)
    {
        _store=store;_whisper=whisper;_command=command;_draft=store.GetSnapshot();
        Title="Cài đặt · MeetingAI Native"; Width=920; Height=710; MinWidth=620; MinHeight=530; WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var dock=new DockPanel{Margin=new Thickness(16)};
        var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        footer.Children.Add(Button("Lưu cài đặt",Save));footer.Children.Add(new Button{Content="Đóng",IsCancel=true,Padding=new Thickness(15,7,15,7),Margin=new Thickness(4)});
        DockPanel.SetDock(footer,Dock.Bottom);dock.Children.Add(footer);DockPanel.SetDock(_status,Dock.Bottom);dock.Children.Add(_status);
        var header=new StackPanel{Margin=new Thickness(0,0,0,10)};
        header.Children.Add(new TextBlock{Text="Cài đặt xử lý AI",FontWeight=FontWeights.SemiBold,FontSize=22});
        header.Children.Add(new TextBlock{Text="Tóm tắt Offline hoặc AI Cloud · Khóa API được mã hóa bằng Windows DPAPI",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,3,0,0)});
        DockPanel.SetDock(header,Dock.Top);dock.Children.Add(header);
        var tabs=new TabControl();_tabs=tabs;
        var ai=new StackPanel{Margin=new Thickness(13)};
        _provider.ItemsSource=Enum.GetValues<LlmProviderType>().Select(p=>new ProviderChoice(p,ProviderConfig.GetDisplayName(p))).ToArray();
        _provider.DisplayMemberPath="Name";_provider.SelectedValuePath="Id";_provider.SelectedValue=_draft.ActiveLlmProvider;
        _provider.Visibility=Visibility.Collapsed;ai.Children.Add(_provider);
        foreach(var group in new[]{(Title:"CHẠY NỘI BỘ TRÊN MÁY",Types:new[]{LlmProviderType.OfflineBuiltIn,LlmProviderType.Ollama,LlmProviderType.CustomOpenAI}),(Title:"CLOUD AI",Types:new[]{LlmProviderType.OpenAI,LlmProviderType.Gemini,LlmProviderType.Claude,LlmProviderType.Groq,LlmProviderType.DeepSeek,LlmProviderType.OpenRouter})})
        {
            ai.Children.Add(new TextBlock{Text=group.Title,FontWeight=FontWeights.SemiBold,FontSize=12,Margin=new Thickness(0,10,0,5)});
            var grid=new System.Windows.Controls.Primitives.UniformGrid{Columns=3};
            foreach(var provider in group.Types)
            {
                var card=new RadioButton{Content=new TextBlock{Text=ProviderConfig.GetDisplayName(provider),TextWrapping=TextWrapping.Wrap,FontWeight=FontWeights.SemiBold,FontSize=12.5},GroupName="SummaryProviders",MinHeight=48,Margin=new Thickness(3),Tag=provider};
                var details=new StackPanel();
                details.Children.Add(new TextBlock{Text=ProviderConfig.GetDisplayName(provider),TextWrapping=TextWrapping.Wrap,FontWeight=FontWeights.SemiBold,FontSize=12.5});
                var hint=new TextBlock{Text=provider==LlmProviderType.OfflineBuiltIn?"Không API Key":provider==LlmProviderType.Ollama||provider==LlmProviderType.CustomOpenAI?"Endpoint tùy chọn":"API Key · Cloud",FontSize=11,Margin=new Thickness(0,3,0,0)};
                hint.SetResourceReference(TextBlock.ForegroundProperty,"Muted");details.Children.Add(hint);card.Content=details;
                card.SetResourceReference(StyleProperty,"ProviderCard");
                card.Checked+=(_,_)=>{if(_ready)_provider.SelectedValue=provider;};
                _providerCards[provider]=card;grid.Children.Add(card);
            }
            ai.Children.Add(grid);
        }
        _offlineInfo.Children.Add(new TextBlock{Text="Nội bộ Offline — Không cần API Key",FontSize=16,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,15,0,6)});
        _offlineInfo.Children.Add(new TextBlock{Text="Tóm tắt, từ khóa, quyết định, đầu việc, rủi ro và hỏi đáp chạy trên máy. Không gửi lời thoại tới dịch vụ bên ngoài.",TextWrapping=TextWrapping.Wrap});
        ai.Children.Add(_offlineInfo);
        Row(_providerFields,"Base URL",_url);Row(_providerFields,"API Key",_key);Row(_providerFields,"Model AI",_model);
        _providerFields.Children.Add(Buttons(Button("Kiểm tra kết nối",async()=>await Test(false)),Button("Tải danh sách model",async()=>await Test(true))));
        ai.Children.Add(_providerFields);
        tabs.Items.Add(Tab("AI tóm tắt",ai));
        var stt=new StackPanel{Margin=new Thickness(13)};
        _stt.ItemsSource=new[]{new SpeechChoice(SttProviderType.LocalWhisper,"Whisper Offline"),new SpeechChoice(SttProviderType.GeminiAudio,"Gemini Audio"),new SpeechChoice(SttProviderType.OpenAIWhisper,"OpenAI STT"),new SpeechChoice(SttProviderType.GroqWhisper,"Groq STT"),new SpeechChoice(SttProviderType.CustomOpenAIWhisper,"Custom API")};
        _stt.DisplayMemberPath="Name";_stt.SelectedValuePath="Id";_stt.SelectedValue=_draft.ActiveSttProvider;Row(stt,"STT mặc định",_stt);
        _language.ItemsSource=MainWindow.Languages;_language.DisplayMemberPath="Name";_language.SelectedValuePath="Id";_language.SelectedValue=_draft.SttLanguage;Row(stt,"Ngôn ngữ",_language);
        _sttModel.Text=_draft.SttModel;Row(_apiSpeech,"Model STT API",_sttModel);stt.Children.Add(_apiSpeech);
        _customUrl.Text=_draft.CustomSttBaseUrl;_customKey.Password=_draft.CustomSttApiKey;Row(_customSpeech,"Custom STT URL",_customUrl);Row(_customSpeech,"Custom STT key",_customKey);stt.Children.Add(_customSpeech);
        _prompt.Text=_draft.SttInitialPrompt;_prompt.AcceptsReturn=true;_prompt.MinHeight=65;Row(stt,"Từ vựng chuyên ngành",_prompt);
        stt.Children.Add(Button("Thêm từ vựng xây dựng",()=>{AddGlossary();return Task.CompletedTask;}));
        _modelPath.Text=_draft.LocalWhisperModelPath;Row(_localSpeech,"Model Whisper đang chọn",_modelPath);
        _modelCatalog.DisplayMemberPath="Name";_modelCatalog.SelectedValuePath="Id";RefreshCatalog();Row(_localSpeech,"Model chính thức",_modelCatalog);
        _localSpeech.Children.Add(Buttons(Button("Tải model",async()=>await Download()),Button("Hủy tải",()=>{_whisper.CancelDownload();return Task.CompletedTask;}),Button("Dùng model đã tải",UseSelectedModel),Button("Chọn file .bin",PickModel)));
        _localSpeech.Children.Add(new TextBlock{Text="Tải model không tự đổi model đang dùng. Chọn model rồi bấm Lưu cài đặt.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,4)});_localSpeech.Children.Add(_download);stt.Children.Add(_localSpeech);tabs.Items.Add(Tab("Lời thoại & Whisper",stt));
        var app=new StackPanel{Margin=new Thickness(13)};
        _template.ItemsSource=SummaryTemplates.All;_template.DisplayMemberPath="Name";_template.SelectedValuePath="Id";_template.SelectedValue=_draft.DefaultTemplateId;
        Row(app,"Mẫu biên bản",_template);
        _summaryLanguage.ItemsSource=new[]{new LanguageChoice("vi","Tiếng Việt"),new LanguageChoice("en","Tiếng Anh (English)"),new LanguageChoice("same","Theo ngôn ngữ gốc")};
        _summaryLanguage.DisplayMemberPath="Name";_summaryLanguage.SelectedValuePath="Id";_summaryLanguage.SelectedValue=_draft.SummaryLanguage;
        if(_summaryLanguage.SelectedIndex<0)_summaryLanguage.SelectedValue="vi";
        Row(app,"Ngôn ngữ bản tóm tắt",_summaryLanguage);
        _temperature.Value=Math.Clamp(double.IsFinite(_draft.Temperature)?_draft.Temperature:.2,0,1);
        var temperatureValue=new TextBlock{Text=_temperature.Value.ToString("0.00")};_temperature.ValueChanged+=(_,_)=>temperatureValue.Text=_temperature.Value.ToString("0.00");
        Row(app,"Độ sáng tạo AI Cloud (Temperature)",_temperature);app.Children.Add(temperatureValue);_summaryPrompt.Text=_draft.CustomSummaryPrompt;_summaryPrompt.AcceptsReturn=true;_summaryPrompt.MinHeight=70;Row(app,"Prompt tùy chỉnh",_summaryPrompt);
        _systemGain.Text=_draft.SystemGain.ToString(System.Globalization.CultureInfo.CurrentCulture);
        _micGain.Text=_draft.MicGain.ToString(System.Globalization.CultureInfo.CurrentCulture);
        Row(app,"Gain loa",_systemGain);Row(app,"Gain micro",_micGain);
        _assistant.IsChecked=_draft.AssistantEnabled;_alerts.IsChecked=_draft.AssistantAlertsEnabled;app.Children.Add(_assistant);app.Children.Add(_alerts);
        _voice.IsChecked=_draft.AssistantVoiceEnabled;_tray.IsChecked=_draft.MinimizeToTray;
        app.Children.Add(_voice);app.Children.Add(_tray);
        app.Children.Add(new TextBlock{Text="Nếu Windows chưa có giọng Việt cục bộ, trợ lý chỉ hiện chữ. Thoát hoàn toàn từ menu biểu tượng khay.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,0)});
        app.Children.Add(new TextBlock{Text="Dữ liệu Native TEST riêng, không sửa bản WebView. Khóa API được mã hóa cho tài khoản Windows hiện tại.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,5)});
        app.Children.Add(new TextBlock{Text=root,TextWrapping=TextWrapping.Wrap});app.Children.Add(Buttons(Button("Mở thư mục ghi âm",async()=>{await Cmd("POST","/api/dialogs/open-recordings");}),Button("Mở nhật ký",async()=>{await Cmd("POST","/api/dialogs/open-logs");})));
        app.Children.Add(new TextBlock{Text=Program.BuildInfo,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,14,0,0)});
        tabs.Items.Add(Tab("Mẫu & hệ thống",app));dock.Children.Add(tabs);Content=dock;
        _current=_draft.ActiveLlmProvider;LoadProvider();UpdateSpeechPanel();_ready=true;_stt.SelectionChanged+=(_,_)=>UpdateSpeechPanel();
        _provider.SelectionChanged+=(_,_)=>{if(!_ready||_provider.SelectedValue is not LlmProviderType p)return;StoreProvider();_current=p;LoadProvider();};
        _timer.Tick+=(_,_)=>PollDownload();
        _status.Text="Chọn Lưu cài đặt để áp dụng.";
        Loaded+=(_,_)=>{ApplyTheme();_timer.Start();};Closing+=(_,e)=>{if(_busy)e.Cancel=true;else _timer.Stop();};
    }
    static TabItem Tab(string title,StackPanel panel)=>new(){Header=title,Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
    static void Row(StackPanel p,string label,Control input){p.Children.Add(new TextBlock{Text=label,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,8,0,4)});input.MinHeight=29;input.Padding=new Thickness(6);p.Children.Add(input);}
    Button Button(string text,Func<Task> action){var b=new Button{Content=text,Padding=new Thickness(12,6,12,6),Margin=new Thickness(0,6,7,3)};b.Click+=async(_,_)=>{if(_busy)return;_busy=true;b.IsEnabled=false;_provider.IsEnabled=false;foreach(var card in _providerCards.Values)card.IsEnabled=false;try{await action();}catch(Exception ex){_status.Text=ex.Message;AppLogger.Error("Native settings error",ex);}finally{b.IsEnabled=true;_provider.IsEnabled=true;foreach(var card in _providerCards.Values)card.IsEnabled=true;_busy=false;}};return b;}
    static WrapPanel Buttons(params Button[] buttons){var p=new WrapPanel();foreach(var b in buttons)p.Children.Add(b);return p;}
    Task<JsonElement> Cmd(string method,string path,object? data=null)=>Task.Run(()=>_command.InvokeNativeAsync(method,path,data));
    void LoadProvider(){var c=_draft.GetProviderConfig(_current);_url.Text=c.BaseUrl;_key.Password=c.ApiKey;_model.Text=c.SelectedModel;bool offline=_current==LlmProviderType.OfflineBuiltIn;_offlineInfo.Visibility=offline?Visibility.Visible:Visibility.Collapsed;_providerFields.Visibility=offline?Visibility.Collapsed:Visibility.Visible;if(_providerCards.TryGetValue(_current,out var card))card.IsChecked=true;}
    void UpdateSpeechPanel(){var v=_stt.SelectedValue is SttProviderType p?p:SttProviderType.LocalWhisper;_localSpeech.Visibility=v==SttProviderType.LocalWhisper?Visibility.Visible:Visibility.Collapsed;_apiSpeech.Visibility=v==SttProviderType.LocalWhisper?Visibility.Collapsed:Visibility.Visible;_customSpeech.Visibility=v==SttProviderType.CustomOpenAIWhisper?Visibility.Visible:Visibility.Collapsed;}
    void StoreProvider(){var c=_draft.GetProviderConfig(_current);c.BaseUrl=_url.Text.Trim();c.ApiKey=_key.Password;c.SelectedModel=_model.Text.Trim();}
    async Task Test(bool load)
    {
        StoreProvider();var c=_draft.GetProviderConfig(_current);var selected=_current;
        if(MessageBox.Show(this,"Kết nối đến nhà cung cấp đã chọn để "+(load?"tải model":"kiểm tra")+"?","Xác nhận",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        // Test without saving secrets or changing the active provider until explicit Save.
        var cfg=new ProviderConfig{Provider=selected,ApiKey=c.ApiKey,BaseUrl=c.BaseUrl,SelectedModel=c.SelectedModel};
        var llm=new LlmService();
        if(load)
        {
            var models=await Task.Run(()=>llm.LoadModelsAsync(cfg,CancellationToken.None));
            c.CachedModels=models;
            if(models.Count>0){var picker=new Window{Title="Chọn model",Owner=this,Width=600,Height=450,WindowStartupLocation=WindowStartupLocation.CenterOwner};var list=new ListBox{ItemsSource=models,DisplayMemberPath="Id",Margin=new Thickness(10)};list.MouseDoubleClick+=(_,_)=>{if(list.SelectedItem is ModelInfo m){c.SelectedModel=m.Id;picker.Close();}};picker.Content=list;picker.ShowDialog();if(_current==selected)_model.Text=c.SelectedModel;}
            _status.Text=$"Đã tải {models.Count} model. Chọn Lưu để áp dụng.";
        }else{var r=await Task.Run(()=>llm.TestConnectionAsync(cfg,CancellationToken.None));_status.Text=r.Item2;}
    }
    void ApplyTheme()
    {
        if(Owner==null)return;
        Resources.MergedDictionaries.Add(Owner.Resources);
        SetResourceReference(BackgroundProperty,"Surface");SetResourceReference(ForegroundProperty,"TextColor");
        FontFamily=new FontFamily("Segoe UI");FontSize=13;
        _tabs?.SetResourceReference(Control.BackgroundProperty,"Panel");
        _tabs?.SetResourceReference(Control.BorderBrushProperty,"BorderColor");
        var passwordStyle=new Style(typeof(PasswordBox));
        passwordStyle.Setters.Add(new Setter(Control.BackgroundProperty,new DynamicResourceExtension("Input")));
        passwordStyle.Setters.Add(new Setter(Control.ForegroundProperty,new DynamicResourceExtension("TextColor")));
        passwordStyle.Setters.Add(new Setter(Control.BorderBrushProperty,new DynamicResourceExtension("BorderColor")));
        passwordStyle.Setters.Add(new Setter(PasswordBox.CaretBrushProperty,new DynamicResourceExtension("TextColor")));
        Resources[typeof(PasswordBox)]=passwordStyle;
    }
    void PollDownload()
    {
        var p=_whisper.GetDownloadProgress();
        _download.Text=p.IsDownloading?$"{p.StatusMessage} {p.Percent:0.#}%":$"{p.StatusMessage} {p.Error}".Trim();
        if(_pendingDownloadId==null||p.IsDownloading||p.ModelId!=_pendingDownloadId)return;
        _pendingDownloadId=null;
        if(p.CompletedFilePath is string path&&File.Exists(path))
        {
            _modelPath.Text=path;RefreshCatalog();_status.Text="Đã tải. Bấm Lưu cài đặt để dùng model này.";
        }
    }
    void RefreshCatalog(){var selected=_modelCatalog.SelectedValue as string??"small";_modelCatalog.ItemsSource=_whisper.GetCatalog();_modelCatalog.SelectedValue=selected;if(_modelCatalog.SelectedIndex<0)_modelCatalog.SelectedIndex=0;}
    Task Download()
    {
        if(_modelCatalog.SelectedValue is string id)
        {
            var p=_whisper.BeginDownload(id);
            _pendingDownloadId=p.IsDownloading?id:null;
            if(p.CompletedFilePath is string path&&File.Exists(path)){_modelPath.Text=path;_status.Text="Model có sẵn. Bấm Lưu cài đặt.";RefreshCatalog();}
            else _status.Text="Đang tải model; có thể hủy.";
        }
        return Task.CompletedTask;
    }
    Task UseSelectedModel()
    {
        if(_modelCatalog.SelectedItem is LocalWhisperModelCatalogItem item&&item.LocalPath is string path&&File.Exists(path))
        { _pendingDownloadId=null;_modelPath.Text=path;_status.Text="Bấm Lưu cài đặt để dùng model này."; }
        else _status.Text="Model chưa tải; chọn Tải model.";
        return Task.CompletedTask;
    }
    Task PickModel()
    {
        var picker=new OpenFileDialog{Filter="Whisper model|*.bin"};
        if(picker.ShowDialog(this)==true){_pendingDownloadId=null;_modelPath.Text=picker.FileName;_status.Text="Bấm Lưu cài đặt để dùng model này.";}
        return Task.CompletedTask;
    }
    void AddGlossary()
    {
        const string terms="An Phú, trần chìm, trần nổi, thạch cao, xương chính, xương phụ, ty treo, giàn treo, vách ngăn, nghiệm thu, khối lượng, định mức, vật tư, bản vẽ, cao độ";
        var existing=_prompt.Text;
        var add=terms.Split(',').Select(x=>x.Trim()).Where(x=>!existing.Split(',').Any(y=>string.Equals(y.Trim(),x,StringComparison.CurrentCultureIgnoreCase)));
        var tail=string.Join(", ",add);if(tail.Length>0)_prompt.Text=existing.Trim().Length==0?tail:existing.TrimEnd()+", "+tail;
    }
    async Task Save()
    {
        StoreProvider();
        if(!float.TryParse(_systemGain.Text,out var sys)||!float.TryParse(_micGain.Text,out var mic)||!float.IsFinite(sys)||!float.IsFinite(mic)||sys<0||sys>4||mic<0||mic>4)throw new InvalidOperationException("Gain phải từ 0 đến 4.");
        string modelPath=_modelPath.Text.Trim();
        if(!string.IsNullOrWhiteSpace(modelPath)&&!string.Equals(modelPath,_store.GetSnapshot().LocalWhisperModelPath,StringComparison.OrdinalIgnoreCase))
        {
            if(!File.Exists(modelPath)||!modelPath.EndsWith(".bin",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Model Whisper .bin không tồn tại.");
            await Task.Run(()=>LocalWhisperManager.VerifyOfficialModelAsync(modelPath));
        }
        _store.Update(s=>{
            s.Providers=_draft.Providers;s.ActiveLlmProvider=_current;s.ActiveSttProvider=_stt.SelectedValue is SttProviderType v?v:SttProviderType.LocalWhisper;
            s.LocalWhisperModelPath=modelPath;
            s.SttLanguage=_language.SelectedValue as string??"auto";s.SttModel=_sttModel.Text.Trim();s.CustomSttBaseUrl=_customUrl.Text.Trim();s.CustomSttApiKey=_customKey.Password;
            s.SttInitialPrompt=_prompt.Text;s.SummaryLanguage=_summaryLanguage.SelectedValue as string??"vi";s.Temperature=_temperature.Value;s.DefaultTemplateId=_template.SelectedValue as string??"phanvu";s.CustomSummaryPrompt=_summaryPrompt.Text;
            s.SystemGain=sys;s.MicGain=mic;s.AssistantEnabled=_assistant.IsChecked==true;s.AssistantAlertsEnabled=_alerts.IsChecked==true;
            s.AssistantVoiceEnabled=_voice.IsChecked==true;s.MinimizeToTray=_tray.IsChecked==true;
        });
        _status.Text="Đã lưu cài đặt.";
    }
#if MEETINGAI_NATIVE_CI
    internal bool SmokeSpeechVisibility()
    {
        _stt.SelectedValue=SttProviderType.LocalWhisper;
        bool local=_localSpeech.Visibility==Visibility.Visible&&_apiSpeech.Visibility==Visibility.Collapsed&&_customSpeech.Visibility==Visibility.Collapsed;
        _stt.SelectedValue=SttProviderType.CustomOpenAIWhisper;
        bool custom=_localSpeech.Visibility==Visibility.Collapsed&&_apiSpeech.Visibility==Visibility.Visible&&_customSpeech.Visibility==Visibility.Visible;
        _stt.SelectedValue=SttProviderType.LocalWhisper;
        return local&&custom;
    }
    internal void SmokeDesktopSettings(){_voice.IsChecked=false;_tray.IsChecked=false;}
    internal void SmokeSummarySettings(){_summaryLanguage.SelectedValue="en";_temperature.Value=.35;AddGlossary();}
    internal void SmokeSttTab()=>_tabs!.SelectedIndex=1;
    internal void SmokeDraftModel(string path){_pendingDownloadId=null;_modelPath.Text=path;}
    internal string SmokeModelPath=>_modelPath.Text;
    internal Task SmokeSave()=>Save();
#endif
}
