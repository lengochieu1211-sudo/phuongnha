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

internal sealed class SettingsPanel : UserControl
{
    readonly SettingsStore _store; readonly LocalWhisperManager _whisper; readonly LocalWebApiServer _command;
    readonly AppSettings _draft;
    readonly Window _owner; readonly Action _saved; readonly Action _close;
    bool _dirty;
    readonly ComboBox _provider=new(),_stt=new(),_language=new(),_modelCatalog=new(),_loadedModels=new(),_geminiSttModels=new(),_template=new(),_summaryLanguage=new();
    readonly Slider _temperature=new(){Minimum=0,Maximum=1,TickFrequency=.05,IsSnapToTickEnabled=true};
    readonly TextBox _url=new(),_model=new(),_sttModel=new(),_customUrl=new(),_prompt=new(),_modelPath=new(){IsReadOnly=true},_systemGain=new(),_micGain=new(),_summaryPrompt=new();
    readonly PasswordBox _key=new(),_customKey=new();
    readonly TextBox _keyReveal=new(){Visibility=Visibility.Collapsed};
    readonly Button _keyToggle=new(){Content="Hiện"};
    private Button? _geminiProbeButton;
    readonly StackPanel _catalogRows=new();
    readonly ProgressBar _downloadProgress=new(){Minimum=0,Maximum=100,Height=7,Visibility=Visibility.Collapsed};
    bool _keyVisible, _loadingProvider;
    readonly CheckBox _assistant=new(){Content="Hiện trợ lý"},_alerts=new(){Content="Cảnh báo tự động"},_voice=new(){Content="Đọc cảnh báo bằng giọng Việt offline (không đọc khi ghi âm)"},_tray=new(){Content="Thu nhỏ xuống khay hệ thống khi đóng cửa sổ"};
    readonly TextBlock _status=new(){TextWrapping=TextWrapping.Wrap},_download=new(){TextWrapping=TextWrapping.Wrap};
    readonly DispatcherTimer _timer=new(){Interval=TimeSpan.FromSeconds(1)};
    LlmProviderType _current; bool _ready,_busy;
    string? _pendingDownloadId;
    private TabControl? _tabs;
    private readonly StackPanel _providerFields=new(),_offlineInfo=new(),_apiSpeech=new(),_geminiSpeech=new(),_customSpeech=new(),_localSpeech=new();
    private readonly Dictionary<LlmProviderType,RadioButton> _providerCards=new();
    private sealed record ProviderChoice(LlmProviderType Id,string Name);
    private sealed record SpeechChoice(SttProviderType Id,string Name);
    private sealed record LanguageChoice(string Id,string Name);
    public SettingsPanel(Window owner,SettingsStore store,LocalWhisperManager whisper,LocalWebApiServer command,string root,Action saved,Action close)
    {
        _owner=owner;_saved=saved;_close=close;_store=store;_whisper=whisper;_command=command;_draft=store.GetSnapshot();
        var dock=new DockPanel{Margin=new Thickness(16)};
        var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        var closeButton=new Button{Content="Quay lại",Padding=new Thickness(15,7,15,7),Margin=new Thickness(4)};closeButton.Click+=(_,_)=>_close();footer.Children.Add(closeButton);
        DockPanel.SetDock(footer,Dock.Bottom);dock.Children.Add(footer);DockPanel.SetDock(_status,Dock.Bottom);dock.Children.Add(_status);
        var header=new DockPanel{Margin=new Thickness(0,0,0,12)};
        var save=Button("Lưu cài đặt",Save);save.SetResourceReference(Control.BackgroundProperty,"Blue");save.Foreground=Brushes.White;save.VerticalAlignment=VerticalAlignment.Top;DockPanel.SetDock(save,Dock.Right);header.Children.Add(save);
        var heading=new StackPanel();
        heading.Children.Add(new TextBlock{Text="Cài đặt xử lý AI",FontWeight=FontWeights.Bold,FontSize=23});
        heading.Children.Add(new TextBlock{Text="Tóm tắt Offline hoặc AI Cloud · Khóa API được mã hóa bằng Windows DPAPI",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,3,0,0)});
        header.Children.Add(heading);DockPanel.SetDock(header,Dock.Top);dock.Children.Add(header);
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
        var apiKeyColumn=new StackPanel();var urlColumn=new StackPanel();
        apiKeyColumn.Children.Add(new TextBlock{Text="API Key",FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,8,0,4)});
        var keyRow=new DockPanel();_keyToggle.Margin=new Thickness(6,0,0,0);_keyToggle.Click+=(_,_)=>ToggleKey();
        DockPanel.SetDock(_keyToggle,Dock.Right);keyRow.Children.Add(_keyToggle);
        var keyFields=new Grid();_key.MinHeight=32;_keyReveal.MinHeight=32;keyFields.Children.Add(_key);keyFields.Children.Add(_keyReveal);keyRow.Children.Add(keyFields);apiKeyColumn.Children.Add(keyRow);
        Row(urlColumn,"API Base URL",_url);_providerFields.Children.Add(Columns(apiKeyColumn,urlColumn));
        _loadedModels.MaxDropDownHeight=340;_loadedModels.IsTextSearchEnabled=true;_loadedModels.DisplayMemberPath="Id";_loadedModels.SelectedValuePath="Id";_loadedModels.SelectionChanged+=(_,_)=>{if(!_loadingProvider&&_loadedModels.SelectedValue is string id)_model.Text=id;};
        var listedColumn=new StackPanel();var manualColumn=new StackPanel();
        Row(listedColumn,"Model từ API",_loadedModels);Row(manualColumn,"Hoặc nhập trực tiếp tên Model",_model);
        _providerFields.Children.Add(Columns(listedColumn,manualColumn));
        var loadButton=Button("↻ Tải model từ API",async()=>await Test(true));loadButton.SetResourceReference(Control.BackgroundProperty,"Blue");loadButton.Foreground=Brushes.White;
        _geminiProbeButton=Button("Thử model Gemini",ProbeGemini);_geminiProbeButton.ToolTip="Gửi một câu kiểm tra ngắn, không gửi nội dung cuộc họp; có thể tính phí API.";
        _providerFields.Children.Add(Buttons(loadButton,Button("Kiểm tra danh sách",async()=>await Test(false)),_geminiProbeButton));
        ai.Children.Add(_providerFields);
        tabs.Items.Add(Tab("AI tóm tắt",ai));
        var stt=new StackPanel{Margin=new Thickness(13)};
        _stt.ItemsSource=new[]{new SpeechChoice(SttProviderType.LocalWhisper,"Whisper Offline"),new SpeechChoice(SttProviderType.GeminiAudio,"Gemini Audio"),new SpeechChoice(SttProviderType.OpenAIWhisper,"OpenAI STT"),new SpeechChoice(SttProviderType.GroqWhisper,"Groq STT"),new SpeechChoice(SttProviderType.CustomOpenAIWhisper,"Custom API")};
        _stt.DisplayMemberPath="Name";_stt.SelectedValuePath="Id";_stt.SelectedValue=_draft.ActiveSttProvider;var sttPickerColumn=new StackPanel();Row(sttPickerColumn,"Công cụ chuyển tiếng sang Text (STT)",_stt);
        _language.ItemsSource=MainWindow.Languages;_language.DisplayMemberPath="Name";_language.SelectedValuePath="Id";_language.SelectedValue=_draft.SttLanguage;var langColumn=new StackPanel();Row(langColumn,"Ngôn ngữ cuộc họp",_language);stt.Children.Add(Columns(sttPickerColumn,langColumn));
        _sttModel.Text=_draft.SttModel;Row(_apiSpeech,"Model STT API",_sttModel);stt.Children.Add(_apiSpeech);
        _geminiSttModels.MaxDropDownHeight=340;_geminiSttModels.IsTextSearchEnabled=true;
        _geminiSttModels.DisplayMemberPath="Id";_geminiSttModels.SelectedValuePath="Id";
        _geminiSttModels.SelectionChanged+=(_,_)=>{if(!_loadingProvider&&_geminiSttModels.SelectedValue is string mid)_sttModel.Text=mid;};
        Row(_geminiSpeech,"Model Gemini Audio từ API",_geminiSttModels);
        _geminiSpeech.Children.Add(Button("Tải danh sách model Gemini",LoadGeminiSpeech));
        _geminiSpeech.Children.Add(new TextBlock{Text="Dùng API Key Gemini ở tab AI tóm tắt. Chọn model có hỗ trợ âm thanh.",TextWrapping=TextWrapping.Wrap});
        stt.Children.Add(_geminiSpeech);
        _customUrl.Text=_draft.CustomSttBaseUrl;_customKey.Password=_draft.CustomSttApiKey;Row(_customSpeech,"Custom STT URL",_customUrl);Row(_customSpeech,"Custom STT key",_customKey);stt.Children.Add(_customSpeech);
        _prompt.Text=_draft.SttInitialPrompt;_prompt.AcceptsReturn=true;_prompt.MinHeight=65;Row(stt,"Từ vựng chuyên ngành",_prompt);
        stt.Children.Add(Button("Thêm từ vựng xây dựng",()=>{AddGlossary();return Task.CompletedTask;}));
        _modelPath.Text=_draft.LocalWhisperModelPath;Row(_localSpeech,"Model Whisper đang chọn",_modelPath);
        _modelCatalog.DisplayMemberPath="Name";_modelCatalog.SelectedValuePath="Id";_localSpeech.Children.Add(new TextBlock{Text="Quản lý model chính thức",FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,8,0,4)});_modelCatalog.Visibility=Visibility.Collapsed;_localSpeech.Children.Add(_modelCatalog);_localSpeech.Children.Add(_catalogRows);RefreshCatalog();
        _localSpeech.Children.Add(Buttons(Button("Hủy tải",()=>{_whisper.CancelDownload();return Task.CompletedTask;}),Button("Nạp file .bin từ máy tính",PickModel)));
        _localSpeech.Children.Add(new TextBlock{Text="Tải model không tự đổi model đang dùng. Chọn model rồi bấm Lưu cài đặt.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,4)});_localSpeech.Children.Add(_downloadProgress);_localSpeech.Children.Add(_download);stt.Children.Add(_localSpeech);tabs.Items.Add(Tab("Lời thoại & Whisper",stt));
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
        ApplyTheme();
        foreach(var field in new[]{_url,_model,_sttModel,_customUrl,_prompt,_modelPath,_systemGain,_micGain,_summaryPrompt,_keyReveal})
            field.TextChanged+=(_,_)=>MarkDirty();
        _key.PasswordChanged+=(_,_)=>MarkDirty();
        _url.TextChanged+=(_,_)=>InvalidateProviderCatalog();
        _key.PasswordChanged+=(_,_)=>InvalidateProviderCatalog();
        _keyReveal.TextChanged+=(_,_)=>InvalidateProviderCatalog();
        _customKey.PasswordChanged+=(_,_)=>MarkDirty();
        foreach(var field in new[]{_provider,_stt,_language,_template,_summaryLanguage})field.SelectionChanged+=(_,_)=>MarkDirty();
        _temperature.ValueChanged+=(_,_)=>MarkDirty();
        foreach(var field in new[]{_assistant,_alerts,_voice,_tray}){field.Checked+=(_,_)=>MarkDirty();field.Unchecked+=(_,_)=>MarkDirty();}
        Loaded+=(_,_)=>_timer.Start();Unloaded+=(_,_)=>_timer.Stop();
    }
    static Grid Columns(UIElement left,UIElement right)
    {
        var grid=new Grid();grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(12)});grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(left);Grid.SetColumn(right,2);grid.Children.Add(right);return grid;
    }
    static TabItem Tab(string title,StackPanel panel)=>new(){Header=title,Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
    static void Row(StackPanel p,string label,Control input){p.Children.Add(new TextBlock{Text=label,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,8,0,4)});input.MinHeight=29;input.Padding=new Thickness(6);p.Children.Add(input);}
    Button Button(string text,Func<Task> action){var b=new Button{Content=text,Padding=new Thickness(12,6,12,6),Margin=new Thickness(0,6,7,3)};b.Click+=async(_,_)=>{if(_busy)return;_busy=true;b.IsEnabled=false;_provider.IsEnabled=false;foreach(var card in _providerCards.Values)card.IsEnabled=false;try{await action();}catch(Exception ex){_status.Text=ex.Message;AppLogger.Error("Native settings error",ex);}finally{b.IsEnabled=true;_provider.IsEnabled=true;foreach(var card in _providerCards.Values)card.IsEnabled=true;_busy=false;}};return b;}
    static WrapPanel Buttons(params Button[] buttons){var p=new WrapPanel();foreach(var b in buttons)p.Children.Add(b);return p;}
    Task<JsonElement> Cmd(string method,string path,object? data=null)=>Task.Run(()=>_command.InvokeNativeAsync(method,path,data));
    void LoadProvider(){_loadingProvider=true;try{var c=_draft.GetProviderConfig(_current);_url.Text=c.BaseUrl;_key.Password=c.ApiKey;_keyReveal.Clear();_keyReveal.Visibility=Visibility.Collapsed;_key.Visibility=Visibility.Visible;_keyVisible=false;_keyToggle.Content="Hiện";_model.Text=c.SelectedModel;_loadedModels.ItemsSource=c.CachedModels;_loadedModels.SelectedValue=c.SelectedModel;bool offline=_current==LlmProviderType.OfflineBuiltIn;_offlineInfo.Visibility=offline?Visibility.Visible:Visibility.Collapsed;_providerFields.Visibility=offline?Visibility.Collapsed:Visibility.Visible;if(_providerCards.TryGetValue(_current,out var card))card.IsChecked=true;if(_geminiProbeButton!=null)_geminiProbeButton.Visibility=_current==LlmProviderType.Gemini?Visibility.Visible:Visibility.Collapsed;}finally{_loadingProvider=false;}}
    void ToggleKey()
    {
        var wasDirty=_dirty;bool changed=_keyVisible&&_keyReveal.Text!=_key.Password;_loadingProvider=true;try{
        if(_keyVisible){_key.Password=_keyReveal.Text;_keyReveal.Clear();_keyReveal.Visibility=Visibility.Collapsed;_key.Visibility=Visibility.Visible;_keyToggle.Content="Hiện";_keyVisible=false;}
        else{_keyReveal.Text=_key.Password;_key.Visibility=Visibility.Collapsed;_keyReveal.Visibility=Visibility.Visible;_keyToggle.Content="Ẩn";_keyVisible=true;}
        }finally{_loadingProvider=false;_dirty=wasDirty||changed;}
    }
    void UpdateSpeechPanel(){var v=_stt.SelectedValue is SttProviderType p?p:SttProviderType.LocalWhisper;_localSpeech.Visibility=v==SttProviderType.LocalWhisper?Visibility.Visible:Visibility.Collapsed;_apiSpeech.Visibility=v==SttProviderType.LocalWhisper?Visibility.Collapsed:Visibility.Visible;_customSpeech.Visibility=v==SttProviderType.CustomOpenAIWhisper?Visibility.Visible:Visibility.Collapsed;_geminiSpeech.Visibility=v==SttProviderType.GeminiAudio?Visibility.Visible:Visibility.Collapsed;if(v==SttProviderType.GeminiAudio)RefreshGeminiSpeech();}
    void StoreProvider(){var c=_draft.GetProviderConfig(_current);c.BaseUrl=_url.Text.Trim();c.ApiKey=_keyVisible?_keyReveal.Text:_key.Password;c.SelectedModel=_model.Text.Trim();}
    private void RefreshGeminiSpeech()
    {
        bool previous=_loadingProvider;_loadingProvider=true;
        try
        {
            var cfg=_draft.GetProviderConfig(LlmProviderType.Gemini);
            _geminiSttModels.ItemsSource=cfg.CachedModels.Where(m=>m.Id.StartsWith("gemini-",StringComparison.OrdinalIgnoreCase)&&
                !m.Id.Contains("-tts",StringComparison.OrdinalIgnoreCase)&&!m.Id.Contains("-image",StringComparison.OrdinalIgnoreCase)&&
                !m.Id.Contains("-live",StringComparison.OrdinalIgnoreCase)).ToList();
            _geminiSttModels.SelectedValue=LlmService.NormalizeGeminiModel(_sttModel.Text);
        }finally{_loadingProvider=previous;}
    }
    private async Task LoadGeminiSpeech()
    {
        if(_current==LlmProviderType.Gemini)StoreProvider();
        var c=_draft.GetProviderConfig(LlmProviderType.Gemini);
        if(MessageBox.Show(_owner,"Tải danh sách bằng API Key Gemini? Không gửi âm thanh.","Xác nhận",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        var cfg=new ProviderConfig{Provider=LlmProviderType.Gemini,ApiKey=c.ApiKey,BaseUrl=c.BaseUrl,SelectedModel=c.SelectedModel};
        _status.Text="Đang tải các trang model Gemini...";
        var models=await Task.Run(()=>new LlmService().LoadModelsAsync(cfg));
        if(_current==LlmProviderType.Gemini&&(_url.Text.Trim()!=cfg.BaseUrl||(_keyVisible?_keyReveal.Text:_key.Password)!=cfg.ApiKey))
        {_status.Text="API Key hoặc URL đã thay đổi. Tải lại danh sách.";return;}
        c.CachedModels=models;_dirty=true;RefreshGeminiSpeech();
        if(_current==LlmProviderType.Gemini){_loadingProvider=true;try{_loadedModels.ItemsSource=models;_loadedModels.SelectedValue=LlmService.NormalizeGeminiModel(_model.Text);}finally{_loadingProvider=false;}}
        _status.Text=$"Đã tải {models.Count} model generateContent. Chọn model hỗ trợ audio và bấm Lưu.";
    }
    private async Task ProbeGemini()
    {
        StoreProvider();var c=_draft.GetProviderConfig(LlmProviderType.Gemini);
        var cfg=new ProviderConfig{Provider=LlmProviderType.Gemini,ApiKey=c.ApiKey,BaseUrl=c.BaseUrl,SelectedModel=c.SelectedModel};
        if(string.IsNullOrWhiteSpace(cfg.ApiKey)){_status.Text="Chưa nhập API Key Gemini.";return;}
        if(MessageBox.Show(_owner,$"Thử quyền tạo văn bản model {cfg.SelectedModel} bằng một câu ngắn? Không gửi audio hay lời thoại cuộc họp. Có thể tính phí API.","Thử model",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        _status.Text="Đang thử model Gemini (chỉ một yêu cầu)...";
        var result=await Task.Run(()=>new GeminiModelProbe().TestAsync(cfg));
        _status.Text=result.Message;
    }
    async Task Test(bool load)
    {
        StoreProvider();var c=_draft.GetProviderConfig(_current);var selected=_current;
        if(MessageBox.Show(_owner,"Kết nối đến nhà cung cấp đã chọn để "+(load?"tải model":"kiểm tra")+"? Không gửi nội dung cuộc họp.","Xác nhận",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        var cfg=new ProviderConfig{Provider=selected,ApiKey=c.ApiKey,BaseUrl=c.BaseUrl,SelectedModel=c.SelectedModel};
        var llm=new LlmService();
        _status.Text="Đang tải danh sách model từ API...";
        if(load)
        {
            var models=await Task.Run(()=>llm.LoadModelsAsync(cfg,CancellationToken.None));
            if(_url.Text.Trim()!=cfg.BaseUrl||(_keyVisible?_keyReveal.Text:_key.Password)!=cfg.ApiKey)
            {_status.Text="API Key hoặc URL đã thay đổi. Tải lại danh sách.";return;}
            c.CachedModels=models;_dirty=true;
            string currentModel=selected==LlmProviderType.Gemini?LlmService.NormalizeGeminiModel(_model.Text):_model.Text.Trim();
            if(_current==selected){_loadingProvider=true;try{_loadedModels.ItemsSource=models;_loadedModels.SelectedValue=currentModel;}finally{_loadingProvider=false;}}
            if(selected==LlmProviderType.Gemini)RefreshGeminiSpeech();
            bool found=models.Any(m=>string.Equals(m.Id,currentModel,StringComparison.OrdinalIgnoreCase));
            _status.Text=$"Đã tải {models.Count} model. "+(found?"Chọn Lưu để áp dụng.":"Model đang chọn không có trong danh sách; chọn model khác rồi Lưu.");
        }else{var r=await Task.Run(()=>llm.TestConnectionAsync(cfg,CancellationToken.None));_status.Text=r.Item2;}
    }
    void ApplyTheme()
    {
        Resources.MergedDictionaries.Add(_owner.Resources);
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
        _download.Text=p.IsDownloading?$"{p.StatusMessage} {p.Percent:0.#}% · {p.DownloadedBytes/1048576.0:0.0} / {p.TotalBytes/1048576.0:0.0} MB":$"{p.StatusMessage} {p.Error}".Trim();
        _downloadProgress.Visibility=p.IsDownloading?Visibility.Visible:Visibility.Collapsed;_downloadProgress.Value=Math.Clamp(p.Percent,0,100);
        if(_pendingDownloadId==null||p.IsDownloading||p.ModelId!=_pendingDownloadId)return;
        _pendingDownloadId=null;
        if(p.CompletedFilePath is string path&&File.Exists(path))
        {
            _modelPath.Text=path;RefreshCatalog();_status.Text="Đã tải. Bấm Lưu cài đặt để dùng model này.";
        }
    }
    void RefreshCatalog()
    {
        var selected=_modelCatalog.SelectedValue as string??"small";
        var catalog=_whisper.GetCatalog();_modelCatalog.ItemsSource=catalog;_modelCatalog.SelectedValue=selected;if(_modelCatalog.SelectedIndex<0)_modelCatalog.SelectedIndex=0;
        _catalogRows.Children.Clear();
        foreach(var item in catalog)
        {
            var row=new DockPanel();var actions=new WrapPanel{VerticalAlignment=VerticalAlignment.Center};
            if(item.IsDownloaded)
            {
                bool chosen=string.Equals(_modelPath.Text,item.LocalPath,StringComparison.OrdinalIgnoreCase);
                var use=Button(chosen?"✓ Đã chọn":"Chọn dùng",()=>{_modelCatalog.SelectedValue=item.Id;return UseSelectedModel();});
                if(chosen)use.SetResourceReference(BackgroundProperty,"GreenSoft");actions.Children.Add(use);
                // Only managed catalog paths can be removed by the manager. Ask
                // at action time, and never remove a stored active model blindly.
                var del=Button("Xóa",async()=>{
                    if(_command.HasNativeJobs||_whisper.GetDownloadProgress().IsDownloading){_status.Text="Dừng xử lý hoặc tải model trước.";return;}
                    if(string.Equals(_store.GetSnapshot().LocalWhisperModelPath,item.LocalPath,StringComparison.OrdinalIgnoreCase)){_status.Text="Chọn model khác và lưu trước khi xóa model đang dùng.";return;}
                    if(MessageBox.Show(_owner,$"Xóa file model {item.Name} ({item.SizeLabel}) khỏi ổ cứng?","Xác nhận",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
                    if(!await Task.Run(()=>_whisper.DeleteModel(item.Id)))throw new InvalidOperationException("Không xóa được model.");
                    if(string.Equals(_modelPath.Text,item.LocalPath,StringComparison.OrdinalIgnoreCase))_modelPath.Clear();
                    RefreshCatalog();_status.Text="Đã xóa model.";
                });del.Foreground=Brushes.OrangeRed;actions.Children.Add(del);
            }
            else actions.Children.Add(Button("Tải model",()=>{_modelCatalog.SelectedValue=item.Id;return Download();}));
            DockPanel.SetDock(actions,Dock.Right);row.Children.Add(actions);
            var info=new StackPanel{Margin=new Thickness(0,0,8,0)};
            info.Children.Add(new TextBlock{Text=item.Name+" · "+item.SizeLabel,FontWeight=FontWeights.SemiBold});
            var note=new TextBlock{Text=item.QualityNote,TextWrapping=TextWrapping.Wrap,FontSize=11.5};note.SetResourceReference(TextBlock.ForegroundProperty,"Muted");info.Children.Add(note);row.Children.Add(info);
            var card=new Border{Child=row,CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1),Padding=new Thickness(10,6,10,6),Margin=new Thickness(0,0,0,6)};
            card.SetResourceReference(Border.BackgroundProperty,"Input");card.SetResourceReference(Border.BorderBrushProperty,"BorderColor");_catalogRows.Children.Add(card);
        }
    }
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
        { _pendingDownloadId=null;_modelPath.Text=path;_status.Text="Bấm Lưu cài đặt để dùng model này.";RefreshCatalog(); }
        else _status.Text="Model chưa tải; chọn Tải model.";
        return Task.CompletedTask;
    }
    Task PickModel()
    {
        var picker=new OpenFileDialog{Filter="Whisper model|*.bin"};
        if(picker.ShowDialog(_owner)==true){_pendingDownloadId=null;_modelPath.Text=picker.FileName;_status.Text="Bấm Lưu cài đặt để dùng model này.";RefreshCatalog();}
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
        _dirty=false;_status.Text="Đã lưu cài đặt.";_saved();
    }
    private void InvalidateProviderCatalog()
    {
        if(!_ready||_loadingProvider)return;
        var cfg=_draft.GetProviderConfig(_current);
        if(_url.Text.Trim()==cfg.BaseUrl&&(_keyVisible?_keyReveal.Text:_key.Password)==cfg.ApiKey)return;
        cfg.CachedModels=new();_loadingProvider=true;
        try{_loadedModels.ItemsSource=cfg.CachedModels;if(_current==LlmProviderType.Gemini)_geminiSttModels.ItemsSource=null;}
        finally{_loadingProvider=false;}
    }
    private void MarkDirty(){if(_ready&&!_loadingProvider)_dirty=true;}
    internal bool CanLeave(){if(_busy){_status.Text="Đang xử lý cài đặt. Chờ hoàn tất.";return false;}return !_dirty||MessageBox.Show(_owner,"Bỏ các thay đổi cài đặt chưa lưu?","Cài đặt",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes;}
    internal void Release(){_timer.Stop();_loadingProvider=true;_keyReveal.Clear();_key.Password="";_customKey.Password="";_loadingProvider=false;}
#if MEETINGAI_NATIVE_CI
    internal bool SmokeCatalogAndKeyVisibility()
    {
        bool catalog=_catalogRows.Children.Count==_whisper.GetCatalog().Count&&_catalogRows.Children.Count>0;
        var original=_current;_provider.SelectedValue=LlmProviderType.Gemini;
        var old=_draft.GetProviderConfig(_current).ApiKey;
        _key.Password="CI-DUMMY";ToggleKey();bool revealed=_keyVisible&&_keyReveal.Text=="CI-DUMMY";
        _keyReveal.Text="CI-EDIT";ToggleKey();bool hidden=!_keyVisible&&_keyReveal.Text==""&&_key.Password=="CI-EDIT";
        _key.Password=old;_provider.SelectedValue=original;
        return catalog&&revealed&&hidden;
    }
    internal bool SmokeSpeechVisibility()
    {
        _stt.SelectedValue=SttProviderType.LocalWhisper;
        bool local=_localSpeech.Visibility==Visibility.Visible&&_apiSpeech.Visibility==Visibility.Collapsed&&_customSpeech.Visibility==Visibility.Collapsed;
        _stt.SelectedValue=SttProviderType.CustomOpenAIWhisper;
        bool custom=_localSpeech.Visibility==Visibility.Collapsed&&_apiSpeech.Visibility==Visibility.Visible&&_customSpeech.Visibility==Visibility.Visible;
        _stt.SelectedValue=SttProviderType.LocalWhisper;
        _stt.SelectedValue=SttProviderType.GeminiAudio;
        bool gemini=_geminiSpeech.Visibility==Visibility.Visible&&_apiSpeech.Visibility==Visibility.Visible&&_customSpeech.Visibility==Visibility.Collapsed;
        _stt.SelectedValue=SttProviderType.LocalWhisper;
        return local&&custom&&gemini&&_geminiSpeech.Visibility==Visibility.Collapsed;
    }
    internal void SmokeDesktopSettings(){_voice.IsChecked=false;_tray.IsChecked=false;}
    internal void SmokeSummarySettings(){_summaryLanguage.SelectedValue="en";_temperature.Value=.35;AddGlossary();}
    internal void SmokeSttTab()=>_tabs!.SelectedIndex=1;
    internal void SmokeDraftModel(string path){_pendingDownloadId=null;_modelPath.Text=path;}
    internal string SmokeModelPath=>_modelPath.Text;
    internal Task SmokeSave()=>Save();
#endif
}
