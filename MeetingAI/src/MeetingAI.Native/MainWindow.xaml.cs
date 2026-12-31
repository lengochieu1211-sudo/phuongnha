using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using MeetingAI.Core.Interfaces;
using MeetingAI.Core.Models;
using MeetingAI.Core.Services;

namespace MeetingAI.Native;
public partial class MainWindow : Window
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, Converters = { new JsonStringEnumConverter() } };
    private readonly LocalWebApiServer _command;
    private readonly SettingsStore _store;
    private readonly MeetingRepository _repo;
    private readonly LocalWhisperManager _whisper;
    private readonly string _root;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly MediaPlayer _player = new();
    private string? _playing;
    private TimeSpan? _pendingSeek;
    private bool _playerOpened,_updatingSeek;
    private readonly Queue<LevelBar> _levels = new();
    private sealed record LevelBar(double System,double Mic);
    private bool _loadingSettings;
    private bool _updatingModels;
    private readonly DispatcherTimer _playerClock = new() { Interval=TimeSpan.FromMilliseconds(300) };
    private bool _assistantAlerts, _compactLayout;
    private SettingsPanel? _settingsPanel;
    private NativeGuidePanel? _guidePanel;
    private bool _auxReturnStudio;
    private bool AuxVisible=>_settingsPanel!=null||_guidePanel!=null;
    private bool _assistantEnabled,_voiceEnabled,_trayEnabled,_fullExit,_sessionEnding;
    private readonly DesktopVoice _voice=new();
    private NativeTray? _tray;
    private string? _lastNotice,_dismissedNotice;
    private DateTime _noticeTime;
    private readonly List<string> _assistantHistory=new();
    private readonly AssistantSignalMonitor _assistantSignal=new();
    private string? _signalNotice;
    private readonly DispatcherTimer _assistantNoticeTimer=new(){Interval=TimeSpan.FromSeconds(9)};
    private readonly DispatcherTimer _searchDelay = new() { Interval=TimeSpan.FromMilliseconds(300) };
    private CancellationTokenSource? _historyScan;
    private int _historyRevision;
    private bool _historyPending;
    private bool _ready, _busy, _polling, _loadingHistory, _closingApproved, _closeInProgress;
    private MeetingRecord? _selected;
    private JobStatus? _job;
    private string? _cancelRequestedJobId;
    private RecordingStatusSnapshot _recording = new();
    private readonly AudioCheckMonitor _audioCheckMonitor=new();
    private readonly DispatcherTimer _gainDebounce=new(){Interval=TimeSpan.FromMilliseconds(120)};
    private bool _gainSending;
    private bool _audioCheckComplete;
    private readonly HashSet<string> _availableOutputs=new(),_availableInputs=new();
    private sealed record ChatEntry(string Role,string Content,DateTimeOffset Timestamp){public string RoleLabel=>Role=="user"?"Bạn":"MeetingAI";}
    private sealed record Choice<T>(T Id, string Name);
    private sealed record SegmentEntry(int Index, TranscriptSegment Segment) { public string Label => $"{TimeSpan.FromSeconds(Segment.StartSeconds):hh\\:mm\\:ss}  {(Segment.NeedsReview ? "⚠ " : "")}{Segment.Speaker}  {Segment.Text}";  public string StartLabel=>TimeSpan.FromSeconds(Math.Max(0,Segment.StartSeconds)).ToString(@"hh\:mm\:ss"); public string SpeakerLabel=>(Segment.SpeakerInferred?"Nhãn giọng dự kiến":Segment.Speaker??"Người nói chưa rõ")+(Segment.NeedsReview?" · Cần xác minh":""); public string FlagLabel=>Segment.NeedsReview?"Bỏ đánh dấu":"Cần xác minh"; }

    public MainWindow(LocalWebApiServer command, SettingsStore store, MeetingRepository repo, LocalWhisperManager whisper, string root, int recovered, int jobs)
    {
        _command = command; _store = store; _repo = repo; _whisper = whisper; _root = root;
        InitializeComponent();
        WindowWorkArea.Configure(this);
        _gainDebounce.Tick+=async(_,_)=>await ApplyLiveGains();
        SystemGain.ValueChanged+=(_,_)=>ScheduleLiveGains();MicGain.ValueChanged+=(_,_)=>ScheduleLiveGains();
        _assistantNoticeTimer.Tick+=(_,_)=>{_assistantNoticeTimer.Stop();AssistantNoticePopup.IsOpen=false;};
        VersionLabel.Text="v"+Program.BuildInfo.Split('·')[0].Trim()+" · Native";
        PreviewKeyDown+=SaveShortcut;
        Mode.ItemsSource = new[] { new Choice<RecordingMode>(RecordingMode.Both,"Loa + Micro"), new Choice<RecordingMode>(RecordingMode.SystemOnly,"Chỉ loa"), new Choice<RecordingMode>(RecordingMode.MicOnly,"Chỉ micro") };
        SpeechProvider.ItemsSource = new[] { new Choice<SttProviderType?>(null,"STT: Tự động"), new Choice<SttProviderType?>(SttProviderType.LocalWhisper,"Whisper offline"), new Choice<SttProviderType?>(SttProviderType.GeminiAudio,"Gemini Audio"), new Choice<SttProviderType?>(SttProviderType.OpenAIWhisper,"OpenAI STT"),new Choice<SttProviderType?>(SttProviderType.GroqWhisper,"Groq STT"),new Choice<SttProviderType?>(SttProviderType.CustomOpenAIWhisper,"Custom STT") };
        LanguagePicker.ItemsSource = Languages;
        SummaryProvider.ItemsSource = Enum.GetValues<LlmProviderType>().Select(p => new Choice<LlmProviderType>(p, ProviderConfig.GetDisplayName(p))).ToArray();
        TemplatePicker.ItemsSource = SummaryTemplates.All; TemplatePicker.DisplayMemberPath = "Name"; TemplatePicker.SelectedValuePath = "Id";
        foreach (var c in new[] { Mode, SpeechProvider, LanguagePicker, SummaryProvider }) { c.DisplayMemberPath = "Name"; c.SelectedValuePath = "Id"; }
        ExportFormat.ItemsSource = new[] { "docx","xlsx","md","txt","srt","html","doc" }; ExportFormat.SelectedIndex = 0;
        SpeechProvider.SelectedIndex = 0;
        RatePicker.ItemsSource=new[]{1.0,1.25,1.5,2.0};RatePicker.SelectedIndex=0;Rate1.IsChecked=true;
        SpeechProvider.SelectionChanged+=(_,_)=>UpdateProviderBadges();SummaryProvider.SelectionChanged+=(_,_)=>{RefreshQuickModels();UpdateProviderBadges();};
        for(int i=0;i<48;i++)_levels.Enqueue(new LevelBar(2,2));
        LevelsHistory.ItemsSource=_levels.ToArray();
        LoadSettings();
        _player.MediaOpened+=(_,_)=>{_playerOpened=true;if(_pendingSeek is TimeSpan seek){_player.Position=seek;_pendingSeek=null;}UpdatePlayback();};
        _player.MediaEnded+=(_,_)=>{_player.Stop();UpdatePlayback();};
        _playerClock.Tick+=(_,_)=>UpdatePlayback();_playerClock.Start();
        _player.MediaFailed += (_, e) => { _player.Close();_playing=null;_playerOpened=false;_pendingSeek=null;StatusText.Text = "Không phát được âm thanh: " + e.ErrorException.Message; };
        _ready = true;UpdateProviderBadges();
        TranscriptText.TextChanged += (_,_)=>UpdateControls();SummaryText.TextChanged+=(_,_)=>UpdateControls();NotesText.TextChanged+=(_,_)=>UpdateControls();Question.TextChanged+=(_,_)=>UpdateControls();
        _searchDelay.Tick += async (_,_)=>{_searchDelay.Stop();if(!_busy&&!HasEdits&&!_command.HasNativeJobs) await RefreshHistoryAsync();};
        UpdateControls();
        _timer.Tick += Poll;
        SizeChanged += (_,_)=>UpdateCompactLayout();
        Loaded += async (_, _) =>
        {
            _timer.Start();
            if(_trayEnabled)EnsureTray();
            UpdateCompactLayout();
            await Run(async () => { await Devices(); await RefreshStatus(); await RefreshHistoryAsync(); });
            if (recovered + jobs > 0) StatusText.Text = $"Đã khôi phục {recovered} bản ghi và {jobs} tác vụ gián đoạn.";
            if (!_store.GetSnapshot().QuickGuideCompleted && !NativeSmoke.Enabled) ShowQuickGuide();
            if (NativeSmoke.Enabled) await NativeSmoke.RunAsync(this, _command, _repo, _store, _root);
        };
        Closing += OnClosing;
        Application.Current.SessionEnding+=(_,_)=>{_sessionEnding=true;_fullExit=true;};
        Closed+=(_,_)=>{_gainDebounce.Stop();_assistantNoticeTimer.Stop();_tray?.Dispose();_voice.Dispose();};
    }
    public static readonly object[] Languages = new object[] { new Choice<string>("auto","Tự động"),new Choice<string>("vi","Tiếng Việt"),new Choice<string>("en","English"),new Choice<string>("ja","日本語"),new Choice<string>("zh","中文"),new Choice<string>("ko","한국어"),new Choice<string>("fr","Français"),new Choice<string>("de","Deutsch"),new Choice<string>("es","Español"),new Choice<string>("th","ไทย"),new Choice<string>("id","Indonesia"),new Choice<string>("ru","Русский"),new Choice<string>("pt","Português"),new Choice<string>("it","Italiano"),new Choice<string>("ar","العربية") };
    internal static T Read<T>(JsonElement value) => value.Deserialize<T>(Json) ?? throw new InvalidDataException("Kết quả không hợp lệ.");
    private Task<JsonElement> Cmd(string method,string path,object? body=null) => Task.Run(() => _command.InvokeNativeAsync(method,path,body));
    private async Task Run(Func<Task> action)
    {
        if (_busy) return;
        _busy = true; UpdateControls();
        try { await action(); }
        catch (Exception ex) { AppLogger.Error("Native command failed", ex); StatusText.Text = ex.Message; MessageBox.Show(this, ex.Message, "MeetingAI", MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally { _busy = false; UpdateControls(); }
    }
    private void LoadSettings()
    {
        var s = _store.GetSnapshot();
        _loadingSettings=true;Mode.SelectedValue = s.RecordingMode;ModeBoth.IsChecked=s.RecordingMode==RecordingMode.Both;ModeSystem.IsChecked=s.RecordingMode==RecordingMode.SystemOnly;ModeMic.IsChecked=s.RecordingMode==RecordingMode.MicOnly;AutoProcess.IsChecked=s.AutoSummarizeAfterTranscribe;SystemGain.Value=s.SystemGain;MicGain.Value=s.MicGain;
        SpeechProvider.SelectedValue=s.ActiveSttProvider;
        if(SpeechProvider.SelectedIndex<0)SpeechProvider.SelectedIndex=0;
        LanguagePicker.SelectedValue = s.SttLanguage;
        if (LanguagePicker.SelectedIndex < 0) LanguagePicker.SelectedIndex = 0;
        SummaryProvider.SelectedValue = s.ActiveLlmProvider;
        TemplatePicker.SelectedValue = s.DefaultTemplateId;
        if (TemplatePicker.SelectedIndex < 0) TemplatePicker.SelectedIndex = 0;
        _assistantAlerts=s.AssistantAlertsEnabled;_assistantEnabled=s.AssistantEnabled;_voiceEnabled=s.AssistantVoiceEnabled;_trayEnabled=s.MinimizeToTray;
        if(!_assistantEnabled||!_assistantAlerts){AssistantPopup.IsOpen=false;AssistantNoticePopup.IsOpen=false;_assistantNoticeTimer.Stop();_lastNotice=null;_dismissedNotice=null;AssistantBadge.Visibility=Visibility.Collapsed;AssistantButton.ToolTip="Trợ lý MeetingAI";}
        if(!_voiceEnabled||!_assistantEnabled)_voice.Dispose();
        if(!_trayEnabled){_tray?.Dispose();_tray=null;}else if(_ready)EnsureTray();
        AssistantButton.Visibility = s.AssistantEnabled ? Visibility.Visible : Visibility.Collapsed;
        ApplyTheme(s.Theme == "light");_loadingSettings=false;RefreshQuickModels();UpdateProviderBadges();UpdateOnboarding();
    }
    private void ApplyTheme(bool light)
    {
        foreach (var p in new Dictionary<string,string> { ["Sidebar"]=light?"#FFFFFF":"#0F1624",["Surface"]=light?"#F1F5F9":"#090D16",["Panel"]=light?"#FFFFFF":"#131C2E",["Input"]=light?"#F8FAFC":"#0B111E",["TextColor"]=light?"#0F172A":"#F1F5F9",["Muted"]=light?"#64748B":"#94A3B8",["BorderColor"]=light?"#E2E8F0":"#293344",["GreenSoft"]=light?"#E6F7F0":"#11352F",["Green"]=light?"#047857":"#10B981",["Warn"]=light?"#92400E":"#FBBF24",["WarnSoft"]=light?"#FFF4D6":"#3D301A",["AccentSoft"]=light?"#E5EFFF":"#203C61",["Blue"]=light?"#2563EB":"#3B82F6" }) Resources[p.Key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(p.Value));
        RenderSummary();
    }
    private void UpdateProviderBadges()
    {
        if(!_ready)return;
        var p=SummaryProvider.SelectedValue is LlmProviderType llm?llm:LlmProviderType.OfflineBuiltIn;
        var name=ProviderConfig.GetDisplayName(p);
        var stt=SpeechProvider.SelectedItem is Choice<SttProviderType?> st?st.Name:"Tự động";
        var chosen=SpeechProvider.SelectedItem is Choice<SttProviderType?> explicitStt?explicitStt.Id:null;
        var route=chosen??LocalWebApiServer.ResolveSpeechProvider(p,_store.GetSnapshot().ActiveSttProvider);
        ProcessingPlan.Text=$"{ProcessingReadiness.SpeechName(route)} → {name} · {(route==SttProviderType.LocalWhisper?"Âm thanh giữ trên máy":"Âm thanh gửi đến STT đã chọn")} · {(p==LlmProviderType.OfflineBuiltIn?"Text giữ trên máy":"Text gửi đến AI đã chọn")}";
        ProcessingPlan.ToolTip=ProcessingPlan.Text;ProcessingPlan.Foreground=(Brush)Resources[route==SttProviderType.LocalWhisper&&p==LlmProviderType.OfflineBuiltIn?"Muted":"TextColor"];
        SttBadge.Text=stt.StartsWith("STT:")?stt:"STT: "+stt;
        AiBadge.Text="AI: "+name;AiBadge.ToolTip=AiBadge.Text;
        SettingsProviderBadge.Text=name;SettingsProviderBadge.ToolTip=name;
    }
    private void RefreshQuickModels()
    {
        if(_updatingModels||SummaryProvider.SelectedValue is not LlmProviderType p)return;
        _updatingModels=true;
        try{var cfg=_store.GetSnapshot().GetProviderConfig(p);QuickModel.ItemsSource=new[]{cfg.SelectedModel}.Concat(cfg.CachedModels.Select(m=>m.Id)).Where(m=>!string.IsNullOrWhiteSpace(m)).Distinct().ToArray();QuickModel.SelectedIndex=0;QuickModel.IsEnabled=p!=LlmProviderType.OfflineBuiltIn;}
        finally{_updatingModels=false;}
    }
    private void ModeChanged(object sender,RoutedEventArgs e){if(sender is RadioButton b&&Enum.TryParse<RecordingMode>(b.Tag as string,out var mode)&&Mode!=null)Mode.SelectedValue=mode;}
    private void AutoProcessChanged(object sender,RoutedEventArgs e){if(_ready&&!_loadingSettings)_store.Update(s=>s.AutoSummarizeAfterTranscribe=AutoProcess.IsChecked==true);}
    private void SetStudio(bool studio)
    {
        if(AuxVisible)return;
        StudioView.Visibility=studio?Visibility.Visible:Visibility.Collapsed;
        MeetingView.Visibility=studio?Visibility.Collapsed:Visibility.Visible;
        ReturnMeetingButton.Visibility=studio&&_selected!=null?Visibility.Visible:Visibility.Collapsed;
    }
    private void OpenStudio(object sender,RoutedEventArgs e){if(!_ready||_busy||_command.HasNativeJobs||!TryLeaveAux())return;if(_playing!=null)_player.Pause();SetStudio(true);UpdateControls();}
    private void ReturnMeeting(object sender,RoutedEventArgs e){if(_selected!=null&&!_recording.IsRecording&&!_recording.HasPendingSave&&TryLeaveAux()){SetStudio(false);UpdateControls();}}
    private void ToggleTheme(object sender,RoutedEventArgs e)
    {
        var s = _store.Update(x => x.Theme = x.Theme == "light" ? "dark" : "light");
        ApplyTheme(s.Theme == "light");
    }
    private void UpdateOnboarding()
    {
        var s=_store.GetSnapshot();var p=s.ActiveLlmProvider;var cfg=s.GetProviderConfig(p);
        OnboardingBanner.Visibility=!ProviderConfig.IsLocalProvider(p)&&string.IsNullOrWhiteSpace(cfg.ApiKey)?Visibility.Visible:Visibility.Collapsed;
    }
    private void UseOfflineNow(object sender,RoutedEventArgs e)
    {
        if(_busy||_recording.IsRecording||_command.HasNativeJobs)return;
        _store.Update(s=>{s.ActiveLlmProvider=LlmProviderType.OfflineBuiltIn;s.ActiveSttProvider=SttProviderType.LocalWhisper;});
        LoadSettings();StatusText.Text="Đã chọn Nội bộ Offline. Kiểm tra model Whisper trước khi nhận diện.";
    }
    private void ScheduleLiveGains()
    {
        if(!_ready||_loadingSettings||!_recording.IsRecording||_recording.HasRecordingFault||_closeInProgress)return;
        _gainDebounce.Stop();_gainDebounce.Start();
    }
    private async Task ApplyLiveGains()
    {
        _gainDebounce.Stop();
        if(!_recording.IsRecording||_recording.HasRecordingFault||_closeInProgress||_busy)return;
        if(_gainSending){_gainDebounce.Start();return;}
        _gainSending=true;
        try{await Cmd("POST","/api/recorder/gains",new{systemGain=(float)SystemGain.Value,micGain=(float)MicGain.Value});}
        catch(Exception ex){AppLogger.Error("Native live gains",ex);StatusText.Text="Chưa cập nhật được âm lượng thu; thử lại.";}
        finally{_gainSending=false;}
    }
    private void PopulateDevice(ComboBox control,JsonElement data,string? requested,string defaultName,HashSet<string> available)
    {
        var devices=Read<List<AudioDeviceInfo>>(data);
        available.Clear();available.Add("");foreach(var d in devices)available.Add(d.Id);
        var choices=new List<AudioDeviceInfo>{new(){Id="",Name=defaultName}};choices.AddRange(devices);
        if(!string.IsNullOrWhiteSpace(requested)&&!available.Contains(requested))
            choices.Add(new(){Id=requested,Name="Thiết bị đã chọn không còn khả dụng — chọn lại"});
        control.ItemsSource=choices;control.SelectedValue=requested??"";
    }
    private void UpdateDetectedApp(string? name)
    {
        DetectedApp.Visibility=string.IsNullOrWhiteSpace(name)?Visibility.Collapsed:Visibility.Visible;
        DetectedApp.Text=string.IsNullOrWhiteSpace(name)?"":"● Phát hiện: "+name;
    }
    private async Task Devices()
    {
        var s=_store.GetSnapshot();
        string? output=OutputDevice.ItemsSource==null?s.SelectedOutputDeviceId:OutputDevice.SelectedValue as string;
        string? input=InputDevice.ItemsSource==null?s.SelectedMicDeviceId:InputDevice.SelectedValue as string;
        var r=await Cmd("GET","/api/recorder/devices");
        PopulateDevice(OutputDevice,r.GetProperty("outputDevices"),output,"Loa mặc định (Windows)",_availableOutputs);
        PopulateDevice(InputDevice,r.GetProperty("inputDevices"),input,"Micro mặc định (Windows)",_availableInputs);
        if(r.TryGetProperty("detectedMeetingApp",out var app)&&app.ValueKind==JsonValueKind.String)UpdateDetectedApp(app.GetString());
    }
    private async void RefreshDevices(object sender,RoutedEventArgs e) => await Run(Devices);
    private async Task RefreshHistoryAsync(string? select = null)
    {
        _searchDelay.Stop();
        var id=select??_selected?.Id;
        // A newly saved/imported record must be reachable even if an old filter excludes it.
        if(select!=null&&!string.IsNullOrWhiteSpace(Search.Text)) {
            _loadingHistory=true; Search.Text=""; _loadingHistory=false;
        }
        var revision=++_historyRevision;
        _historyScan?.Cancel();
        using var cts=new CancellationTokenSource();
        _historyScan=cts;_historyPending=true;UpdateControls();
        var query=Search.Text;
        try
        {
            var records=await Task.Run(()=>_repo.ListHistory(query,cts.Token),cts.Token);
            if(revision!=_historyRevision||_closeInProgress||cts.IsCancellationRequested||select==null&&HasEdits)return;
            var entry=records.FirstOrDefault(x=>x.Id==id);
            MeetingRecord? full=null;
            if(entry!=null&&(_selected?.Id!=entry.Id||select!=null))
                full=await Task.Run(()=>_repo.GetById(entry.Id),cts.Token);
            if(revision!=_historyRevision||cts.IsCancellationRequested||_closeInProgress||select==null&&HasEdits)return;
            _loadingHistory=true;
            try { History.ItemsSource=records;History.SelectedItem=entry;HistoryCount.Text=records.Count.ToString();EmptyHistory.Visibility=records.Count==0?Visibility.Visible:Visibility.Collapsed;EmptyHistory.Text=string.IsNullOrWhiteSpace(query)?"Chưa có cuộc họp nào. Bấm Ghi âm cuộc họp mới, Nhập ghi âm hoặc Dán văn bản.":"Không tìm thấy cuộc họp phù hợp."; }
            finally { _loadingHistory=false; }
            if(full!=null)ShowMeeting(full);
            else if(entry==null&&_selected!=null || entry!=null&&_selected?.Id!=entry.Id)ClearMeeting();
        }
        catch(OperationCanceledException) when(cts.IsCancellationRequested){}
        catch(Exception ex){AppLogger.Error("Native history scan",ex);StatusText.Text="Không đọc được lịch sử cuộc họp: "+ex.Message;}
        finally
        {
            if(ReferenceEquals(_historyScan,cts)){_historyScan=null;_historyPending=false;UpdateControls();}
        }
    }
    private static bool SameText(string? a,string? b)=>string.Equals((a??"").Replace("\r\n","\n").Replace("\r","\n"),(b??"").Replace("\r\n","\n").Replace("\r","\n"),StringComparison.Ordinal);
    private bool HasEdits => _selected != null && (!SameText(MeetingTitle.Text,_selected.Title) || !SameText(TranscriptText.Text,_selected.FullTranscript) || !SameText(SummaryText.Text,_selected.SummaryMarkdown) || !SameText(NotesText.Text,_selected.Notes));
    private bool DiscardEdits() => !HasEdits || MessageBox.Show(this,"Bỏ các chỉnh sửa chưa lưu?","MeetingAI",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes;
    private void SearchChanged(object sender,TextChangedEventArgs e)
    {
        if(!_ready||_loadingHistory||_busy||_command.HasNativeJobs)return;
        if(HasEdits){StatusText.Text="Lưu nội dung trước khi tìm cuộc họp khác.";return;}
        ++_historyRevision;_historyScan?.Cancel();
        _searchDelay.Stop();_searchDelay.Start();
    }
    private async void SelectMeeting(object sender,SelectionChangedEventArgs e)
    {
        if (!_ready || _loadingHistory || _busy || _historyPending || _command.HasNativeJobs || History.SelectedItem is not MeetingHistoryEntry entry) return;
        if (!TryLeaveAux()||!DiscardEdits()) { _loadingHistory=true; History.SelectedItem=History.Items.Cast<MeetingHistoryEntry>().FirstOrDefault(x=>x.Id==_selected?.Id); _loadingHistory=false; return; }
        _searchDelay.Stop();
        await Run(async () => {
            var meeting=await Task.Run(()=>_repo.GetById(entry.Id));
            if(meeting==null){StatusText.Text="Không đọc được cuộc họp đã chọn.";await RefreshHistoryAsync();return;}
            ShowMeeting(meeting);await AttachJob();
        });
    }
    private static string StatusLabel(MeetingStatus status,bool review)=>status switch
    {MeetingStatus.Recorded=>"Đã ghi âm",MeetingStatus.Transcribing=>"Đang nhận diện",MeetingStatus.Transcribed=>"Đã có lời thoại",MeetingStatus.Summarizing=>"Đang tóm tắt",MeetingStatus.Completed=>review?"Cần kiểm tra":"Đã tóm tắt",_=>"Cần kiểm tra"};
    private void ShowMeeting(MeetingRecord m)
    {
        if (_selected?.Id != m.Id) { _player.Close(); _playing=null;_playerOpened=false;_pendingSeek=null; _job=null; Question.Clear(); TranscriptSearch.Clear(); }
        _selected=m;
        MeetingTitle.Text=m.Title;
        StepAudio.Foreground=(Brush)Resources["Green"];StepTranscript.Foreground=(Brush)Resources[string.IsNullOrWhiteSpace(m.FullTranscript)?"Muted":"Green"];StepSummary.Foreground=(Brush)Resources[string.IsNullOrWhiteSpace(m.SummaryMarkdown)||m.SummaryNeedsReview?"Muted":"Green"];
        SummarySource.Text=string.IsNullOrWhiteSpace(m.SummaryMarkdown)?"":m.SummaryNeedsReview?(m.SummaryProviderUsed=="Google Gemini Audio trực tiếp"?"Gemini Audio · Dự thảo cần kiểm tra":"Biên bản cần cập nhật"):$"Tạo bởi {m.SummaryProviderUsed} · {m.SummaryModelUsed}";
        SummarySource.MaxWidth=220;SummarySource.ToolTip=SummarySource.Text;
        TotalTime.Text=TimeSpan.FromSeconds(Math.Max(0,m.DurationSeconds)).ToString(@"hh\:mm\:ss");
        if(_playing==null){_updatingSeek=true;try{Seek.Maximum=Math.Max(1,m.DurationSeconds);Seek.Value=0;PlayTime.Text="00:00";}finally{_updatingSeek=false;}}
        MeetingMeta.Text=$"{m.CreatedAt:dd/MM/yyyy HH:mm} · {m.DetectedApp} · {TimeSpan.FromSeconds(m.DurationSeconds):hh\\:mm\\:ss} · {m.SttEngineUsed ?? StatusLabel(m.Status,m.SummaryNeedsReview)}";
        TranscriptText.Text=m.FullTranscript; SummaryText.Text=m.SummaryMarkdown; NotesText.Text=m.Notes;
        EditSummary.IsChecked=false; RenderSummary();
        if(!_recording.IsRecording) SetStudio(false);
        ChatText.Text=string.Join("\n\n",m.ChatHistory.Select(x=>$"{(x.Role=="user"?"Bạn":"MeetingAI")}: {x.Content}"));
        ChatBubbles.ItemsSource=m.ChatHistory.Select(x=>new ChatEntry(x.Role,x.Content,x.Timestamp)).ToArray();EmptyChat.Visibility=m.ChatHistory.Count==0?Visibility.Visible:Visibility.Collapsed;
        if(ChatBubbles.Items.Count>0)ChatBubbles.ScrollIntoView(ChatBubbles.Items[ChatBubbles.Items.Count-1]);
        EditTranscript.IsChecked=false;TranscriptModeChanged(EditTranscript,new RoutedEventArgs());RefreshSegments();
        JobState.Text=m.SummaryNeedsReview?"⚠ Biên bản cần kiểm tra lại.":"";
        UpdateControls();
    }
    private void ClearMeeting(){_selected=null;_player.Close();_playing=null;_playerOpened=false;_pendingSeek=null;_job=null;Question.Clear();TranscriptSearch.Clear();MeetingTitle.Text="Chọn hoặc tạo cuộc họp";MeetingMeta.Text=TranscriptText.Text=SummaryText.Text=NotesText.Text=ChatText.Text=JobState.Text="";Segments.ItemsSource=null;ChatBubbles.ItemsSource=null;EmptyChat.Visibility=Visibility.Visible;RenderSummary();SetStudio(true);UpdateControls();}
    private async Task AttachJob()
    {
        if(_selected==null) return;
        var result=await Cmd("GET",$"/api/meetings/{_selected.Id}/active-job");
        _job=result.GetProperty("active").GetBoolean()?Read<JobStatus>(result.GetProperty("job")):null;
        UpdateControls();
    }
    private async Task RefreshStatus()
    {
        _recording=Read<RecordingStatusSnapshot>(await Cmd("GET","/api/recorder/status"));
        Elapsed.Text=TimeSpan.FromSeconds(_recording.ElapsedSeconds).ToString("hh\\:mm\\:ss");
        RecordingState.Text=_recording.HasPendingSave?"Chưa lưu · bấm Dừng & lưu":_recording.HasRecordingFault?"Lỗi ghi âm · thử lưu":_recording.IsPaused?"Đã tạm dừng":_recording.IsRecording?"Đang ghi âm":"Sẵn sàng";
        SpeakerLevel.Value=Math.Clamp(_recording.SystemLevel,0,1);MicLevel.Value=Math.Clamp(_recording.MicLevel,0,1);
        if(_recording.IsRecording){_levels.Dequeue();_levels.Enqueue(new LevelBar(2+26*SpeakerLevel.Value,2+26*MicLevel.Value));LevelsHistory.ItemsSource=_levels.ToArray();}
        else if(_levels.Any(x=>x.System>2||x.Mic>2)){_levels.Clear();for(int i=0;i<48;i++)_levels.Enqueue(new LevelBar(2,2));LevelsHistory.ItemsSource=_levels.ToArray();}
        CaptionText.Text=_recording.WarningMessage??(_recording.LiveCaption==null?"":(_recording.LiveCaption.Text+" "+_recording.LiveCaption.Message).Trim());
        if(_tray!=null)try{_tray.Update(_recording.IsRecording,Elapsed.Text);}catch(Exception ex){AppLogger.Error("Tray status failed",ex);}
        UpdateDetectedApp(_recording.DetectedMeetingApp);
        UpdateAudioCheckUi(_recording);
        _signalNotice=_assistantEnabled&&_assistantAlerts?_assistantSignal.Observe(_recording):null;
        if(!_assistantEnabled||!_assistantAlerts)_assistantSignal.Reset();
        ObserveAssistant();
        UpdateControls();
    }
    private void UpdateAudioCheckUi(RecordingStatusSnapshot status)
    {
        var view=_audioCheckMonitor.Observe(status);
        AudioSourceStatus.Visibility=status.IsRecording?Visibility.Visible:Visibility.Collapsed;
        SystemSourceStatus.Text="Loa: "+AudioCheckMonitor.SourceState(status,true);SystemSourceStatus.ToolTip=status.SystemDeviceName;
        MicSourceStatus.Text="Micro: "+AudioCheckMonitor.SourceState(status,false);MicSourceStatus.ToolTip=status.MicDeviceName;
        AudioCheckPanel.Visibility=status.IsRecording&&status.IsAudioCheck?Visibility.Visible:Visibility.Collapsed;
        AudioCheckInstruction.Text=view.Instruction;AudioCheckSystem.Text="Loa — "+view.SystemStatus;AudioCheckMic.Text="Micro — "+view.MicStatus;
        _audioCheckComplete=view.Complete;
    }
    private async void Poll(object? sender,EventArgs e)
    {
        if(_busy||_polling||_closeInProgress||_historyPending)return;
        _polling=true;
        try
        {
            await RefreshStatus();
            if(_audioCheckComplete&&_recording.IsRecording&&_recording.IsAudioCheck)
            { _audioCheckComplete=false; await Run(StopCore); }
            if(_selected!=null && _job!=null && _job.State=="running")
            {
                var id=_selected.Id; var j=_command.GetNativeJobStatus(_job.JobId);
                if(j==null){_job=null;UpdateControls();return;}
                if (_selected?.Id!=id) return;
                _job=j; JobState.Text=j.Message;
                if(j.State=="running")
                {
                    JobState.Text=$"Đã chạy {TimeSpan.FromSeconds(Math.Max(0,(DateTimeOffset.UtcNow-j.StartedAtUtc).TotalSeconds)):hh\\:mm\\:ss} · {j.Message}";
                    StatusText.Text=JobState.Text;
                }
                if(j.State!="running" && !HasEdits)
                {
                    _cancelRequestedJobId=null;
                    await RefreshHistoryAsync(id);UpdateProviderBadges(); StatusText.Text=j.State=="completed"?"Đã xử lý xong":j.Error??j.Message;
                    if(j.State=="cancelled")JobState.Text=j.Message;
                }
                UpdateControls();
            }
        }
        catch(Exception ex){AppLogger.Error("Native status poll",ex);StatusText.Text=ex.Message;}
        finally{_polling=false;}
    }
    private void UpdateCompactLayout()
    {
        if(!_ready)return;
        bool compact=ActualWidth<960 || ActualHeight<660;
        if(compact==_compactLayout)return;
        _compactLayout=compact;
        if(compact)ProcessingExpander.IsExpanded=false;
        HistoryColumn.Width=new GridLength(compact?218:286);
        MainContent.Margin=compact?new Thickness(14,8,14,6):new Thickness(22,12,22,10);
        TopBar.Padding=compact?new Thickness(0,0,0,5):new Thickness(0,0,0,10);
        TopBar.Margin=compact?new Thickness(0,0,0,6):new Thickness(0,0,0,14);
        SummarySource.Visibility=compact?Visibility.Collapsed:Visibility.Visible;
        ProcessingPlan.MaxHeight=compact?15:40;ProcessingPlan.TextWrapping=compact?TextWrapping.NoWrap:TextWrapping.Wrap;ProcessingPlan.TextTrimming=TextTrimming.CharacterEllipsis;ProcessingPlan.ToolTip=ProcessingPlan.Text;
        StageColumn.Width=new GridLength(compact?1:1.1,GridUnitType.Star);GapColumn.Width=new GridLength(compact?0:12);SourceColumn.Width=compact?new GridLength(0):new GridLength(1,GridUnitType.Star);
        Grid.SetColumn(SourceCard,compact?0:2);Grid.SetRow(SourceCard,compact?1:0);SourceCard.Margin=compact?new Thickness(0,12,0,0):new Thickness(0);Grid.SetColumn(Dropzone,compact?0:2);Grid.SetRow(Dropzone,compact?2:1);
        PlayButton.Content=compact?"▶":"▶ Nghe";
        PauseAudioButton.Content=compact?"Ⅱ":"Tạm dừng nghe";
        StopAudioButton.Content=compact?"■":"■ Dừng nghe";
        ExportFormat.Width=compact?86:120;
        ExportButton.Content=compact?"Xuất ▾":"Xuất biên bản ▾";
        PrintButton.Content=compact?"PDF":"In PDF";
        SaveButton.Content=compact?"Lưu":"Lưu thay đổi";
        CopyButton.Content=compact?"Chép":"Sao chép";
        UpdateControls();
    }
    private void UpdateControls()
    {
        if(!_ready)return;
        bool capture=_recording.IsRecording||_recording.HasPendingSave||_recording.HasRecordingFault;
        bool processing=_command.HasNativeJobs || _job?.State=="running";
        bool available=!_busy&&!_closeInProgress&&!processing&&!_historyPending;
        bool hasMeeting=_selected!=null;
        bool hasAudio=_selected?.AudioFilePath is string path && File.Exists(path);
        bool dirty=HasEdits;
        bool canProcess=hasMeeting&&available&&!capture&&!dirty;
        bool hasTranscript=!string.IsNullOrWhiteSpace(TranscriptText.Text);
        bool hasSummary=!string.IsNullOrWhiteSpace(SummaryText.Text);
        StartButton.IsEnabled=CheckButton.IsEnabled=!capture&&available;
        NavStudioButton.IsEnabled=!processing&&!_busy&&!_closeInProgress&&(!capture||AuxVisible);ReturnMeetingButton.IsEnabled=available&&!capture;
        ReturnRecordingButton.Visibility=capture&&AuxVisible?Visibility.Visible:Visibility.Collapsed;ReturnRecordingButton.Content="Quay lại phòng ghi âm · "+Elapsed.Text;
        TopStopRecordingButton.Visibility=capture?Visibility.Visible:Visibility.Collapsed;TopStopRecordingButton.IsEnabled=capture&&!_busy&&!_closeInProgress;
        ReturnMeetingButton.Visibility=(StudioView.Visibility==Visibility.Visible||AuxVisible)&&hasMeeting?Visibility.Visible:Visibility.Collapsed;
        StartButton.Visibility=CheckButton.Visibility=capture?Visibility.Collapsed:Visibility.Visible;
        RecordTitle.IsEnabled=!capture&&!_busy;
        SystemGain.IsEnabled=MicGain.IsEnabled=!_busy&&!_closeInProgress&&(!capture||_recording.IsRecording&&!_recording.HasRecordingFault);
        CaptionToggle.IsEnabled=!_busy&&!_closeInProgress&&!_recording.IsAudioCheck;
        UseOfflineButton.IsEnabled=available&&!capture;
        AudioBar.Visibility=hasAudio?Visibility.Visible:Visibility.Collapsed;
        OfflineButton.IsEnabled=canProcess&&(hasAudio||hasTranscript);
        ImportButton.IsEnabled=PasteButton.IsEnabled=Dropzone.IsEnabled=!capture&&available;AutoProcess.IsEnabled=!capture&&available;
        Search.IsEnabled=!_busy&&!_closeInProgress&&!processing&&!capture&&!dirty;History.IsEnabled=available&&!capture;
        bool resumeSummary=_selected?.CanResumePipelineSummary()==true&&hasTranscript;
        PipelineButton.Content=resumeSummary?"✦ Tiếp tục tóm tắt":"✦ Xử lý & tóm tắt";
        PipelineButton.ToolTip=resumeSummary?"Lời thoại đã lưu. Chỉ tóm tắt, không nhận diện lại hoặc gửi âm thanh. Muốn nhận diện lại, chọn Chuyển lời thoại.":"Nhận diện file ghi âm rồi lập biên bản. Nếu đã có lời thoại, dùng Tóm tắt để không nhận diện lại.";
        PipelineButton.IsEnabled=canProcess&&(resumeSummary||hasAudio||string.IsNullOrWhiteSpace(_selected?.AudioFilePath)&&hasTranscript);
        EmptyAiButton.IsEnabled=PipelineButton.IsEnabled;EmptyOfflineButton.IsEnabled=OfflineButton.IsEnabled;
        var lastError=_selected?.LastError;
        ErrorBanner.Visibility=!processing&&!string.IsNullOrWhiteSpace(lastError)?Visibility.Visible:Visibility.Collapsed;
        ErrorBannerText.Text=string.IsNullOrWhiteSpace(lastError)?"":"Lỗi gần nhất: "+lastError;
        ErrorOfflineButton.IsEnabled=OfflineButton.IsEnabled;
        Segments.IsEnabled=available&&!capture&&!HasEdits;
        Question.IsEnabled=canProcess&&(hasTranscript||hasSummary);
        QuestionTasks.IsEnabled=QuestionEmail.IsEnabled=QuestionRisks.IsEnabled=Question.IsEnabled;
        SendChatButton.IsEnabled=Question.IsEnabled&&!string.IsNullOrWhiteSpace(Question.Text);
        ClearChatButton.IsEnabled=Question.IsEnabled&&_selected?.ChatHistory.Count>0;
        var progressMatch=processing?System.Text.RegularExpressions.Regex.Match(_job?.Message??"",@"(?:Nhận diện|đang tải âm thanh) (\d{1,3})%"):null;
        int progressValue=0;
        bool validProgress=progressMatch?.Success==true&&int.TryParse(progressMatch.Groups[1].Value,out progressValue)&&progressValue is >=0 and <=100;
        JobActivity.Visibility=processing?Visibility.Visible:Visibility.Collapsed;JobActivity.IsIndeterminate=processing&&!validProgress;JobActivity.Value=validProgress?progressValue:0;
        TranscribeButton.IsEnabled=hasAudio&&canProcess;
        GeminiDirectButton.IsEnabled=hasAudio&&canProcess;
        SpeechProvider.IsEnabled=LanguagePicker.IsEnabled=SummaryProvider.IsEnabled=TemplatePicker.IsEnabled=available&&!capture;
        QuickModel.IsEnabled=available&&!capture&&SummaryProvider.SelectedValue is LlmProviderType pr&&pr!=LlmProviderType.OfflineBuiltIn;
        SummarizeButton.IsEnabled=canProcess&&hasTranscript;
        RenameButton.IsEnabled=DeleteButton.IsEnabled=ReviewSpeaker.IsEnabled=EditTranscript.IsEnabled=hasMeeting&&available&&!capture;MeetingTitle.IsReadOnly=!hasMeeting||!available||capture;
        bool canSave=hasMeeting&&available&&!capture&&HasEdits;
        SaveButton.IsEnabled=SaveTranscript.IsEnabled=SaveNotes.IsEnabled=GlobalSaveButton.IsEnabled=canSave;
        UnsavedBar.Visibility=dirty?Visibility.Visible:Visibility.Collapsed;
        SaveButton.Visibility=EditSummary.IsChecked==true||HasEdits?Visibility.Visible:Visibility.Collapsed;
        SaveTranscript.Visibility=EditTranscript.IsChecked==true||HasEdits?Visibility.Visible:Visibility.Collapsed;
        CopyButton.IsEnabled=hasMeeting&&!dirty&&hasSummary;
        PlayButton.IsEnabled=PauseAudioButton.IsEnabled=StopAudioButton.IsEnabled=hasAudio&&!capture&&available;
        ExportButton.IsEnabled=PrintButton.IsEnabled=canProcess&&(hasSummary||hasTranscript||!string.IsNullOrWhiteSpace(NotesText.Text));
        RefreshDeviceButton.IsEnabled=!capture&&available;
        EditSummary.IsEnabled=hasMeeting&&available&&!capture;
        ConfirmSummaryButton.Visibility=_selected?.SummaryNeedsReview==true&&!string.IsNullOrWhiteSpace(_selected.SummaryMarkdown)?Visibility.Visible:Visibility.Collapsed;
        ConfirmSummaryButton.IsEnabled=hasMeeting&&available&&!capture&&!HasEdits;
        StopButton.IsEnabled=capture&&!_busy&&!_closeInProgress;
        CaptureActions.Visibility=capture?Visibility.Visible:Visibility.Collapsed;
        PauseButton.Visibility=StopButton.Visibility=capture?Visibility.Visible:Visibility.Collapsed;
        PauseButton.IsEnabled=_recording.IsRecording&&!_recording.HasRecordingFault&&!_busy&&!_closeInProgress;
        PauseButton.Content=_recording.IsPaused?"Tiếp tục":"Tạm dừng";
        Mode.IsEnabled=ModeChoices.IsEnabled=OutputDevice.IsEnabled=InputDevice.IsEnabled=!capture&&!_busy;
        bool canCancel=_job!=null&&(_job.State=="running"||_command.GetNativeJobStatus(_job.JobId)?.State=="running");
        bool stopping=canCancel&&_cancelRequestedJobId==_job?.JobId;
        CancelButton.IsEnabled=canCancel&&!stopping&&!_closeInProgress;CancelButton.Visibility=canCancel?Visibility.Visible:Visibility.Collapsed;
        CancelButton.Content=stopping?"Đang dừng…":"■ Dừng phân tích";
        TopCancelButton.Visibility=canCancel&&AuxVisible?Visibility.Visible:Visibility.Collapsed;TopCancelButton.IsEnabled=CancelButton.IsEnabled;TopCancelButton.Content=CancelButton.Content;
        TranscriptText.IsReadOnly=!available||capture||EditTranscript.IsChecked!=true;SummaryText.IsReadOnly=NotesText.IsReadOnly=!available||capture;
    }
    private async Task StartCore(bool check)
    {
        AssistantPopup.IsOpen=false;AssistantNoticePopup.IsOpen=false;
        if(!await _voice.StopBeforeCaptureAsync()){StatusText.Text="Trợ lý vẫn đang đọc. Chờ dừng giọng nói rồi bấm ghi âm lại.";return;}
        _player.Close();_playing=null;
        if(HasEdits){StatusText.Text="Lưu nội dung đang sửa trước khi ghi âm.";return;}
        var mode=Mode.SelectedValue is RecordingMode selectedMode?selectedMode:RecordingMode.Both;
        if((mode!=RecordingMode.MicOnly&&!_availableOutputs.Contains(OutputDevice.SelectedValue as string??""))||
            (mode!=RecordingMode.SystemOnly&&!_availableInputs.Contains(InputDevice.SelectedValue as string??"")))
        {StatusText.Text="Thiết bị thu đã chọn không còn khả dụng. Chọn lại loa/micro trước khi ghi.";return;}
        _audioCheckMonitor.Reset();_audioCheckComplete=false;_gainDebounce.Stop();
        SetStudio(true);
        await Cmd("POST","/api/recorder/start",new {title=RecordTitle.Text,isAudioCheck=check, mode=Mode.SelectedValue is RecordingMode r?r:RecordingMode.Both,outputDeviceId=OutputDevice.SelectedValue as string??"",micDeviceId=InputDevice.SelectedValue as string??"",systemGain=(float)SystemGain.Value,micGain=(float)MicGain.Value,liveCaptionEnabled=CaptionToggle.IsChecked==true&&!check});
        _audioCheckComplete=false;
        await RefreshStatus();
    }
    private async void StartRecording(object sender,RoutedEventArgs e)=>await Run(()=>StartCore(false));
    private async void AudioCheck(object sender,RoutedEventArgs e)=>await Run(()=>StartCore(true));
    private async void PauseResume(object sender,RoutedEventArgs e)=>await Run(async()=>{await Cmd("POST",_recording.IsPaused?"/api/recorder/resume":"/api/recorder/pause");await RefreshStatus();});
    private async Task StopCore()
    {
        _audioCheckComplete=false;_gainDebounce.Stop();
        try
        {
            var r=await Cmd("POST","/api/recorder/stop");
            if(r.TryGetProperty("meeting",out var m)&&m.ValueKind==JsonValueKind.Object)
            {
                var saved=Read<MeetingRecord>(m);
                if(!saved.IsAudioCheck){RecordTitle.Clear();CaptionToggle.IsChecked=false;}
                await RefreshStatus();
                if(!HasEdits)
                {
                    await RefreshHistoryAsync(saved.Id);
                    bool silent=r.TryGetProperty("silentWarning",out var sw)&&sw.ValueKind==JsonValueKind.String;
                    if(!saved.IsAudioCheck&&!silent&&AutoProcess.IsChecked==true&&_selected?.Id==saved.Id)
                        await StartJob("pipeline");
                }
                else StatusText.Text="Đã lưu bản ghi mới; lưu nội dung đang sửa trước khi mở.";
            }
            foreach(var key in new[]{"silentWarning","qualityWarning"})if(r.TryGetProperty(key,out var warning)&&warning.ValueKind==JsonValueKind.String)StatusText.Text=warning.GetString();
        }
        finally{await RefreshStatus();}
    }
    private async void StopRecording(object sender,RoutedEventArgs e)=>await Run(StopCore);
    private async void CaptionChanged(object sender,RoutedEventArgs e)
    {
        if(!_ready||!_recording.IsRecording||_recording.IsAudioCheck)return;
        await Run(async()=>{await Cmd("POST","/api/recorder/captions",new {enabled=CaptionToggle.IsChecked==true}); await RefreshStatus();});
    }
    private async void ImportAudio(object sender,RoutedEventArgs e)
    {
        if(!TryLeaveAux()||!DiscardEdits())return;
        await Run(async()=>{var r=await Cmd("POST","/api/dialogs/pick-audio");if(r.TryGetProperty("meeting",out var m))await RefreshHistoryAsync(Read<MeetingRecord>(m).Id);});
    }
    private void AudioDragOver(object sender,DragEventArgs e){e.Effects=Dropzone.IsEnabled&&e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;}
    private async void AudioDrop(object sender,DragEventArgs e)
    {
        e.Handled=true;
        if(!Dropzone.IsEnabled||e.Data.GetData(DataFormats.FileDrop) is not string[] files||files.Length!=1||!DiscardEdits())return;
        await Run(async()=>{var meeting=await Task.Run(()=>_command.ImportNativeAudioAsync(files[0]));await RefreshHistoryAsync(meeting.Id);});
    }
    private async void CreateText(object sender,RoutedEventArgs e)
    {
        if(!TryLeaveAux()||!DiscardEdits())return;
        var d=new PasteMeetingWindow(this);
        if(d.ShowDialog()!=true)return;
        await Run(()=>CreateTextCore(d.MeetingName,d.Transcript,d.UseOffline));
    }
    private async Task CreateTextCore(string title,string transcript,bool offline)
    {
        var r=await Cmd("POST","/api/meetings/create-text",new{title,transcript});
        var id=Read<MeetingRecord>(r.GetProperty("meeting")).Id;
        await RefreshHistoryAsync(id);ContentTabs.SelectedIndex=0;
        if(_selected?.Id==id)await StartJob("summarize",offline);
    }
    private void ProcessingBlocked(string message)
    {
        StatusText.Text=message;JobState.Text=message;
        AppLogger.Warn("Native analysis blocked: "+message);
    }
    private async Task StartJob(string action,bool offline=false)
    {
        if(_selected==null){ProcessingBlocked("Chọn cuộc họp trước.");return;}
        if(HasEdits){ProcessingBlocked("Lưu nội dung trước khi xử lý.");return;}
        if(_recording.IsRecording||_recording.HasPendingSave||_recording.HasRecordingFault){ProcessingBlocked("Dừng và lưu bản ghi trước khi phân tích.");return;}
        if(_command.HasNativeJobs){ProcessingBlocked("Chờ tác vụ AI hiện tại kết thúc.");return;}
        if(action=="pipeline"&&(_selected.CanResumePipelineSummary()||string.IsNullOrWhiteSpace(_selected.AudioFilePath))&&!string.IsNullOrWhiteSpace(TranscriptText.Text))action="summarize";
        var provider=offline?LlmProviderType.OfflineBuiltIn:SummaryProvider.SelectedValue is LlmProviderType p?p:LlmProviderType.OfflineBuiltIn;
        var s=_store.GetSnapshot();
        SttProviderType? speech=offline?SttProviderType.LocalWhisper:SpeechProvider.SelectedItem is Choice<SttProviderType?> st?st.Id:null;
        var actual=speech??LocalWebApiServer.ResolveSpeechProvider(provider,s.ActiveSttProvider);
        bool willTranscribe=action=="pipeline"||action=="transcribe";
        bool willSummarize=action!="transcribe";
        if(willTranscribe&&(_selected.AudioFilePath is not string audioPath||!File.Exists(audioPath)))
        {ProcessingBlocked("Không tìm thấy file ghi âm. Kiểm tra thư mục Data hoặc nhập lại bản ghi.");return;}
        if(!willTranscribe&&string.IsNullOrWhiteSpace(TranscriptText.Text))
        {ProcessingBlocked("Chưa có lời thoại để tóm tắt. Bấm Chuyển lời thoại trước.");return;}
        var problem=ProcessingReadiness.Check(s,actual,provider,willTranscribe,willSummarize);
        if(problem!=null){ProcessingBlocked(problem);return;}
        if(willTranscribe&&actual==SttProviderType.LocalWhisper)
        {
            if(!string.IsNullOrWhiteSpace(s.LocalWhisperModelPath)&&!File.Exists(s.LocalWhisperModelPath))
            {ProcessingBlocked("Không tìm thấy model Whisper đã chọn. Vào Cài đặt → STT & Whisper để chọn lại và Lưu.");return;}
            if(string.IsNullOrWhiteSpace(_whisper.ResolveInstalledModel(s.LocalWhisperModelPath)))
            {ProcessingBlocked("Chưa có model Whisper Offline. Vào Cài đặt → STT & Whisper để tải/chọn model và Lưu.");return;}
        }
        bool sendsAudio=willTranscribe&&actual!=SttProviderType.LocalWhisper;
        bool sendsText=willSummarize&&provider!=LlmProviderType.OfflineBuiltIn;
        var summaryModel=offline?s.GetProviderConfig(provider).SelectedModel:(QuickModel.SelectedItem as string??s.GetProviderConfig(provider).SelectedModel);
        if(sendsAudio||sendsText)
        {
            string audio=willTranscribe?(sendsAudio?"• Âm thanh → "+ProcessingReadiness.SpeechName(actual):"• Âm thanh giữ trên máy (Whisper Offline)"):"• Không gửi file âm thanh";
            string text=willSummarize?(sendsText?"• Lời thoại → "+ProviderConfig.GetDisplayName(provider)+" / "+summaryModel:"• Tóm tắt nội bộ trên máy"):"• Không chạy tóm tắt";
            if(MessageBox.Show(this,audio+"\n"+text+"\n\nCó thể phát sinh phí API nếu dùng dịch vụ Cloud. Tiếp tục?","Xác nhận xử lý",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        }
        var r=await Cmd("POST",$"/api/meetings/{_selected.Id}/{action}",new{provider,model=summaryModel,sttProvider=speech,sttLanguage=LanguagePicker.SelectedValue as string??"auto",templateId=TemplatePicker.SelectedValue as string});
        _job=Read<JobStatus>(r.GetProperty("job"));
        ProcessingPlan.Text=action=="summarize"?$"Tóm tắt bằng {ProviderConfig.GetDisplayName(provider)} · Không chạy lại STT":
            $"{ProcessingReadiness.SpeechName(actual)} → {(action=="transcribe"?"Lời thoại":ProviderConfig.GetDisplayName(provider))} · {(sendsAudio?"Gửi audio đã xác nhận":"Âm thanh giữ trên máy")}"+(sendsText?" · Gửi text đã xác nhận":"");
        ProcessingPlan.ToolTip=ProcessingPlan.Text;SttBadge.Text=action=="summarize"?"STT: Không chạy":actual==SttProviderType.LocalWhisper?"STT: Whisper Offline":"STT: "+ProcessingReadiness.SpeechName(actual);AiBadge.Text=action=="transcribe"?"AI: Không tóm tắt":"AI: "+ProviderConfig.GetDisplayName(provider);
        JobState.Text=_job.Message;StatusText.Text=_job.Message;UpdateControls();
    }
    private async void GeminiDirect(object sender,RoutedEventArgs e)=>await Run(StartGeminiDirectAsync);
    private async Task StartGeminiDirectAsync()
    {
        if(_selected==null||HasEdits||_recording.IsRecording||_recording.HasPendingSave||_recording.HasRecordingFault||_command.HasNativeJobs)
        {ProcessingBlocked("Chọn cuộc họp đã lưu, lưu chỉnh sửa và dừng tác vụ trước khi phân tích.");return;}
        var cfg=_store.GetSnapshot().GetProviderConfig(LlmProviderType.Gemini);
        if(SummaryProvider.SelectedValue is LlmProviderType p&&p==LlmProviderType.Gemini&&QuickModel.SelectedItem is string model)cfg.SelectedModel=model;
        try{GeminiDirectAudioService.Validate(cfg,_selected.AudioFilePath??"",_selected.DurationSeconds);}
        catch(InvalidOperationException ex){ProcessingBlocked(ex.Message);return;}
        var size=new FileInfo(_selected.AudioFilePath!).Length/1024d/1024d;
        if(MessageBox.Show(this,$"Gửi bản ghi {size:F1} MB tới Google Gemini ({cfg.SelectedModel}) để lập biên bản trực tiếp? Không chạy Whisper, không tạo bản gỡ băng đầy đủ; có thể tính phí API. File lớn được tải lên Files API và yêu cầu xóa sau xử lý; nếu xóa không thành công, Google có thể giữ file đến 48 giờ. Tiếp tục?","Xác nhận Gemini nhanh",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        var r=await Cmd("POST",$"/api/meetings/{_selected.Id}/gemini-direct",new{provider=LlmProviderType.Gemini,model=cfg.SelectedModel,audioConsent=true,templateId=TemplatePicker.SelectedValue as string});
        ProcessingPlan.Text=$"Gemini nhanh · {cfg.SelectedModel} · Gửi audio đã xác nhận · Không chạy Whisper";ProcessingPlan.ToolTip=ProcessingPlan.Text;SttBadge.Text="STT: Không chạy Whisper";AiBadge.Text="AI: Google Gemini";
        _job=Read<JobStatus>(r.GetProperty("job"));JobState.Text=_job.Message;StatusText.Text=_job.Message;UpdateControls();
    }
    private async void Pipeline(object sender,RoutedEventArgs e)=>await Run(()=>StartJob("pipeline"));
    private async void OfflinePipeline(object sender,RoutedEventArgs e)=>await Run(()=>StartJob(string.IsNullOrWhiteSpace(TranscriptText.Text)?"pipeline":"summarize",true));
    private async void Transcribe(object sender,RoutedEventArgs e)=>await Run(()=>StartJob("transcribe"));
    private async void Summarize(object sender,RoutedEventArgs e)=>await Run(()=>StartJob("summarize"));
    private async void CancelJob(object sender,RoutedEventArgs e)
    {
        var job=_job;
        if(job==null||_cancelRequestedJobId==job.JobId)return;
        _cancelRequestedJobId=job.JobId;UpdateControls();
        try
        {
            var result=await Cmd("POST",$"/api/jobs/{job.JobId}/cancel");
            if(result.GetProperty("ok").GetBoolean())
            {StatusText.Text="Đang dừng phân tích… Bản ghi và phần đã lưu được giữ.";JobState.Text=StatusText.Text;}
            else{_cancelRequestedJobId=null;StatusText.Text="Tác vụ đã kết thúc.";}
        }
        catch(Exception ex){_cancelRequestedJobId=null;AppLogger.Error("Native cancellation failed",ex);StatusText.Text="Chưa dừng được tác vụ. Thử lại.";}
        finally{UpdateControls();}
    }
    private async void SaveEdits(object sender,RoutedEventArgs e)=>await SaveEditsCore();
    private Task SaveEditsCore()=>Run(async()=>
    {
        if(_selected==null)return;
        if(string.IsNullOrWhiteSpace(MeetingTitle.Text)){StatusText.Text="Tên cuộc họp không được để trống.";return;}
        var old=_selected;
        var summaryChanged=!SameText(SummaryText.Text,old.SummaryMarkdown);
        bool confirm=false; // Save edits as draft; review confirmation is a separate, explicit action.
        var r=await Cmd("PUT",$"/api/meetings/{old.Id}",new {title=MeetingTitle.Text.Trim()==old.Title?null:MeetingTitle.Text.Trim(),fullTranscript=SameText(TranscriptText.Text,old.FullTranscript)?null:TranscriptText.Text,summaryMarkdown=summaryChanged?SummaryText.Text:null,notes=NotesText.Text,expectedFullTranscript=old.FullTranscript,expectedSummaryMarkdown=old.SummaryMarkdown,confirmSummaryReview=confirm});
        ShowMeeting(Read<MeetingRecord>(r.GetProperty("meeting")));await RefreshHistoryAsync(old.Id);StatusText.Text=_selected?.SummaryNeedsReview==true?"Đã lưu dự thảo. Xác nhận sau khi đối chiếu.":"Đã lưu.";
    });
    private async void ConfirmSummary(object sender,RoutedEventArgs e)=>await Run(async()=>
    {
        if(_selected==null||!_selected.SummaryNeedsReview||string.IsNullOrWhiteSpace(_selected.SummaryMarkdown))return;
        if(HasEdits){ProcessingBlocked("Lưu các chỉnh sửa trước khi xác nhận biên bản.");return;}
        if(MessageBox.Show(this,"Anh/chị đã nghe đối chiếu các nội dung, thời hạn và người phụ trách trong biên bản? Xác nhận chỉ cho biên bản này, không tự xác minh lời thoại.","Xác nhận biên bản",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        var old=_selected;
        var r=await Cmd("PUT",$"/api/meetings/{old.Id}",new{summaryMarkdown=old.SummaryMarkdown,expectedFullTranscript=old.FullTranscript,expectedSummaryMarkdown=old.SummaryMarkdown,confirmSummaryReview=true});
        ShowMeeting(Read<MeetingRecord>(r.GetProperty("meeting")));await RefreshHistoryAsync(old.Id);StatusText.Text="Đã xác nhận biên bản.";
    });
    private async void RenameMeeting(object sender,RoutedEventArgs e)
    {
        if(_selected==null||!DiscardEdits())return;
        var d=new TextPrompt("Đổi tên","Tên cuộc họp",_selected.Title){Owner=this};if(d.ShowDialog()!=true)return;
        await Run(async()=>{var r=await Cmd("PUT",$"/api/meetings/{_selected.Id}",new{title=d.Value});await RefreshHistoryAsync(Read<MeetingRecord>(r.GetProperty("meeting")).Id);});
    }
    private async void DeleteMeeting(object sender,RoutedEventArgs e)
    {
        if(_selected==null||MessageBox.Show(this,$"Xóa bản ghi, lời thoại và biên bản của '{_selected.Title}'? Không thể hoàn tác.","Xóa cuộc họp",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        await Run(async()=>{_player.Close();_playing=null;await Cmd("DELETE",$"/api/meetings/{_selected.Id}");ClearMeeting();await RefreshHistoryAsync();});
    }
    private ContextMenu BuildExportMenu()
    {
        var menu=new ContextMenu{PlacementTarget=ExportButton,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
        menu.SetResourceReference(Control.BackgroundProperty,"Panel");menu.SetResourceReference(Control.ForegroundProperty,"TextColor");
        var preview=_selected==null?null:OfficeExportService.PreviewActions(_selected);
        var hasSummary=!string.IsNullOrWhiteSpace(SummaryText.Text);
        foreach(var item in new[]{("Word (.docx) · Chỉ biên bản","docx",false),("Word (.docx) · Kèm lời thoại & ghi chú","docx",true),("PDF · Chỉ biên bản","pdf",false),("PDF · Kèm lời thoại & ghi chú","pdf",true),($"Danh sách công việc (.xlsx) · {preview?.Rows.Count??0} dòng","xlsx",false),("Word cũ (.doc) · Đầy đủ","doc",true),("Markdown (.md) · Đầy đủ","md",true),("Trang Web (.html) · Đầy đủ","html",true),("Văn bản (.txt) · Đầy đủ","txt",true),("Phụ đề (.srt)","srt",false),("Sao chép biên bản","copy",false)})
        {
            var entry=new MenuItem{Header=item.Item1,IsEnabled=item.Item2 switch{"srt"=>_selected?.Segments.Count>0,"xlsx"=>preview?.Rows.Count>0,"copy"=>hasSummary,"docx" or "pdf"=>item.Item3||hasSummary,_=>true}};
            if(!entry.IsEnabled)entry.ToolTip=item.Item2 switch{"srt"=>"Cần lời thoại có mốc thời gian để xuất phụ đề.","xlsx"=>"Chưa có đầu việc hợp lệ trong bảng phân công. Kiểm tra biên bản.","copy"=>"Chưa có biên bản.",_=>"Chưa có biên bản. Chọn bản đầy đủ để xuất lời thoại/ghi chú."};
            ToolTipService.SetShowOnDisabled(entry,true);
            entry.Click+=(_,_)=>{if(item.Item2=="pdf")PrintPdfCore(item.Item3);else if(item.Item2=="copy")CopySummary(this,new RoutedEventArgs());else{ExportFormat.SelectedItem=item.Item2;ExportMeetingCore(item.Item3);}};
            menu.Items.Add(entry);
        }
        return menu;
    }
    private void OpenExportMenu(object sender,RoutedEventArgs e)=>BuildExportMenu().IsOpen=true;
    private void ExportMeeting(object sender,RoutedEventArgs e)=>ExportMeetingCore(false);
    private async void ExportMeetingCore(bool includeFull)=>await Run(async()=>
    {
        if(_selected==null||HasEdits){StatusText.Text="Chọn cuộc họp và lưu chỉnh sửa trước khi xuất.";return;}
        var format=ExportFormat.SelectedItem as string??"docx";
        if(format=="xlsx")
        {
            var preview=OfficeExportService.PreviewActions(_selected);
            if(preview.Rows.Count==0){StatusText.Text="Không có đầu việc hợp lệ để xuất Excel. Kiểm tra bảng phân công.";return;}
            if(preview.SkippedRows>0&&MessageBox.Show(this,$"Có {preview.Rows.Count} dòng hợp lệ và {preview.SkippedRows} dòng không đọc được. Chỉ xuất dòng hợp lệ?","Kiểm tra Excel",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        }
        if(_selected.SummaryNeedsReview&&MessageBox.Show(this,"Biên bản cần kiểm tra. Vẫn xuất bản dự thảo?","Xuất",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        var r=await Cmd("POST",$"/api/meetings/{_selected.Id}/export-save",new{format,includeTranscript=includeFull,includeNotes=includeFull,requireActionRows=true});
        if(r.TryGetProperty("path",out var p))StatusText.Text="Đã xuất "+p.GetString();
        else if(r.TryGetProperty("cancelled",out var c)&&c.GetBoolean())StatusText.Text="Đã hủy xuất.";
    });
    private void PrintPdf(object sender,RoutedEventArgs e)=>PrintPdfCore(false);
    private void PrintPdfCore(bool includeFull)
    {
        if(_selected==null||HasEdits){StatusText.Text="Lưu nội dung trước khi in.";return;}
        if(!includeFull&&string.IsNullOrWhiteSpace(_selected.SummaryMarkdown)){StatusText.Text="Chưa có biên bản để in.";return;}
        if(_selected.SummaryNeedsReview&&MessageBox.Show(this,"Biên bản cần kiểm tra. Vẫn in dự thảo?","In PDF",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        var dialog=new PrintDialog();
        if(dialog.ShowDialog()!=true){StatusText.Text="Đã hủy in.";return;}
        var markdown=_selected.SummaryMarkdown;
        if(includeFull&&!string.IsNullOrWhiteSpace(_selected.Notes))markdown+="\n\n## Ghi chú\n"+_selected.Notes;
        if(includeFull&&!string.IsNullOrWhiteSpace(_selected.FullTranscript))markdown+="\n\n## Phụ lục lời thoại\n"+_selected.FullTranscript;
        var doc=MinutesDocument.Build(markdown,Brushes.Black,Brushes.DarkBlue,Brushes.AliceBlue);
        doc.PagePadding=new Thickness(48);doc.FontSize=12;doc.PageWidth=dialog.PrintableAreaWidth;doc.PageHeight=dialog.PrintableAreaHeight;
        var first=doc.Blocks.FirstBlock;
        if(first!=null){doc.Blocks.InsertBefore(first,new Paragraph(new Run(_selected.Title)){FontSize=20,FontWeight=FontWeights.Bold});doc.Blocks.InsertBefore(first,new Paragraph(new Run($"{_selected.CreatedAt:dd/MM/yyyy HH:mm} · {(_selected.SummaryProviderUsed??"Lời thoại")} · {_selected.SummaryModelUsed}")){FontSize=10});if(_selected.SummaryNeedsReview)doc.Blocks.InsertBefore(first,new Paragraph(new Run("DỰ THẢO – CẦN KIỂM TRA")));}
        dialog.PrintDocument(((IDocumentPaginatorSource)doc).DocumentPaginator,"MeetingAI – "+_selected.Title);
        StatusText.Text="Đã chuyển tài liệu đến máy in đã chọn.";
    }
    private void CopyCurrent(object sender,RoutedEventArgs e){var text=ContentTabs.SelectedIndex switch{1=>TranscriptText.Text,2=>ChatText.Text,3=>NotesText.Text,_=>SummaryText.Text};if(!string.IsNullOrEmpty(text))Clipboard.SetText(text);}
    private void PlayAudio(object sender,RoutedEventArgs e)
    {
        if(_recording.IsRecording){StatusText.Text="Dừng ghi âm trước khi nghe.";return;}
        if(_selected?.AudioFilePath is not string path||!File.Exists(path)){StatusText.Text="Không có file âm thanh.";return;}
        if(_playing!=path){_playerOpened=false;_pendingSeek=TimeSpan.FromSeconds(Seek.Value);_player.Open(new Uri(path));_playing=path;}
        _player.Play();
    }
    private void PlaybackRateChanged(object sender,SelectionChangedEventArgs e){if(RatePicker?.SelectedItem is double rate)_player.SpeedRatio=rate;}
    private void RateChoiceChanged(object sender,RoutedEventArgs e){if(RatePicker!=null&&sender is RadioButton b&&double.TryParse(b.Tag as string,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double rate))RatePicker.SelectedItem=rate;}
    private void PauseAudio(object sender,RoutedEventArgs e)=>_player.Pause();
    private void StopAudio(object sender,RoutedEventArgs e)=>_player.Stop();
    private void PlaySegment(object sender,RoutedEventArgs e){if(Segments.SelectedItem is SegmentEntry seg){PlayAudio(sender,e);if(!_recording.IsRecording&&_playing!=null&&_playing==_selected?.AudioFilePath){var seek=TimeSpan.FromSeconds(seg.Segment.StartSeconds);if(_playerOpened)_player.Position=seek;else _pendingSeek=seek;}}}
    private void UpdatePlayback()
    {
        if(!_ready||_playing==null||!_playerOpened||Seek.IsMouseCaptureWithin)return;
        _updatingSeek=true;try{Seek.Maximum=_player.NaturalDuration.HasTimeSpan?Math.Max(1,_player.NaturalDuration.TimeSpan.TotalSeconds):Math.Max(1,_selected?.DurationSeconds??1);Seek.Value=Math.Clamp(_player.Position.TotalSeconds,0,Seek.Maximum);PlayTime.Text=_player.Position.ToString(@"hh\:mm\:ss");}finally{_updatingSeek=false;}
    }
    private void SeekChanged(object sender,RoutedPropertyChangedEventArgs<double> e){if(!_ready||_updatingSeek)return;var seek=TimeSpan.FromSeconds(e.NewValue);PlayTime.Text=seek.ToString(@"hh\:mm\:ss");if(_playing!=null&&_playerOpened)_player.Position=seek;else _pendingSeek=seek;}
    private void CopyForChatGpt(object sender,RoutedEventArgs e){if(string.IsNullOrWhiteSpace(TranscriptText.Text))return;Clipboard.SetText("Hãy lập biên bản họp dựa hoàn toàn vào lời thoại. Gồm nội dung, quyết định, đầu việc / người phụ trách / thời hạn / mốc thời gian, rủi ro. Không bịa tên, số liệu hay quyết định; đánh dấu cần xác minh.\n\n--- LỜI THOẠI GỐC ---\n"+TranscriptText.Text);StatusText.Text="Đã sao chép. Chỉ chia sẻ nội dung khi được phép.";}
    private void FindTranscript(object sender,TextChangedEventArgs e){if(!_ready)return;if(SegmentPane.Visibility==Visibility.Visible)RefreshSegments();else SelectTranscriptMatch(0);}
    private void RefreshSegments(){if(_selected==null)return;var query=TranscriptSearch.Text.Trim();var matches=_selected.Segments.Select((x,i)=>new SegmentEntry(i,x)).Where(x=>query.Length==0||x.Label.Contains(query,StringComparison.CurrentCultureIgnoreCase)).ToArray();Segments.ItemsSource=matches;TranscriptStats.Text=$"{matches.Length}/{_selected.Segments.Count} đoạn";}
    private void TranscriptModeChanged(object sender,RoutedEventArgs e){if(TranscriptText==null||SegmentPane==null)return;bool edit=EditTranscript.IsChecked==true;bool hasSegments=_selected?.Segments.Count>0;bool dirty=_selected!=null&&!SameText(TranscriptText.Text,_selected.FullTranscript);bool showText=edit||dirty||!hasSegments;SegmentPane.Visibility=showText?Visibility.Collapsed:Visibility.Visible;TranscriptText.Visibility=showText?Visibility.Visible:Visibility.Collapsed;UpdateControls();}
    private void CopySummary(object sender,RoutedEventArgs e){if(HasEdits){StatusText.Text="Lưu nội dung trước khi sao chép biên bản.";return;}if(!string.IsNullOrWhiteSpace(SummaryText.Text))Clipboard.SetText((_selected?.SummaryNeedsReview==true?"CẢNH BÁO: Biên bản cần cập nhật.\n\n":"")+SummaryText.Text);}
    private void CopyTranscript(object sender,RoutedEventArgs e){if(!string.IsNullOrWhiteSpace(TranscriptText.Text))Clipboard.SetText(TranscriptText.Text);}
    private void MeetingTitleChanged(object sender,TextChangedEventArgs e){if(_ready&&_selected!=null&&MeetingTitle.Text!=_selected.Title)StatusText.Text="Tên cuộc họp đã sửa · Ctrl+S để lưu.";if(_ready)UpdateControls();}
    private void QuestionKeyDown(object sender,System.Windows.Input.KeyEventArgs e){if(e.Key==System.Windows.Input.Key.Enter){e.Handled=true;SendQuestion(sender,new RoutedEventArgs());}}
    private void SaveShortcut(object sender,System.Windows.Input.KeyEventArgs e){if(e.Key==System.Windows.Input.Key.S&&(System.Windows.Input.Keyboard.Modifiers&System.Windows.Input.ModifierKeys.Control)!=0&&SaveButton.IsEnabled){e.Handled=true;SaveEdits(sender,new RoutedEventArgs());}}
    private void NextTranscriptMatch(object sender,RoutedEventArgs e){if(SegmentPane.Visibility==Visibility.Visible){if(Segments.Items.Count>0){Segments.SelectedIndex=(Segments.SelectedIndex+1)%Segments.Items.Count;Segments.ScrollIntoView(Segments.SelectedItem);}}else SelectTranscriptMatch(TranscriptText.SelectionStart+TranscriptText.SelectionLength);}
    private void SelectTranscriptMatch(int start){var q=TranscriptSearch.Text;if(string.IsNullOrWhiteSpace(q))return;var text=TranscriptText.Text;int index=text.IndexOf(q,Math.Min(start,text.Length),StringComparison.CurrentCultureIgnoreCase);if(index<0&&start>0)index=text.IndexOf(q,StringComparison.CurrentCultureIgnoreCase);if(index>=0){TranscriptText.Select(index,q.Length);TranscriptText.ScrollToLine(TranscriptText.GetLineIndexFromCharacterIndex(index));}else StatusText.Text="Không tìm thấy từ khóa.";}
    private void FillQuestion(object sender,RoutedEventArgs e){if(sender is Button b&&b.Tag is string q){if(!Question.IsEnabled)return;Question.Text=q;Question.Focus();}}
    private void PlaySegmentRow(object sender,RoutedEventArgs e){if(sender is Button{Tag:SegmentEntry seg}){Segments.SelectedItem=seg;PlaySegment(sender,e);}}
    private async void ReviewSegmentRow(object sender,RoutedEventArgs e){if(sender is Button{Tag:SegmentEntry seg})await ReviewSegmentCore(seg);}
    private async void ReviewSegment(object sender,RoutedEventArgs e){if(Segments.SelectedItem is SegmentEntry seg)await ReviewSegmentCore(seg);}
    private async Task ReviewSegmentCore(SegmentEntry seg)
    {
        if(_selected==null||HasEdits||_command.HasNativeJobs||_recording.IsRecording||_busy)return;
        var meeting=_selected;
        var d=new SpeakerReviewWindow(this,seg.Segment.Speaker??"",seg.Segment.NeedsReview);
        if(d.ShowDialog()!=true||_selected?.Id!=meeting.Id)return;
        await Run(async()=>{var r=await Cmd("POST",$"/api/meetings/{meeting.Id}/segment-review",new{index=seg.Index,speaker=d.Speaker,applySameSpeaker=d.ApplySameSpeaker,needsReview=!d.Reviewed,expectedUpdatedAt=meeting.UpdatedAt});ShowMeeting(Read<MeetingRecord>(r.GetProperty("meeting")));});
    }
    private async void ToggleSegmentFlag(object sender,RoutedEventArgs e)
    {
        if(sender is Button{Tag:SegmentEntry seg})await ToggleSegmentFlagCore(seg);
    }
    private async Task ToggleSegmentFlagCore(SegmentEntry seg)
    {
        if(_selected==null||HasEdits||_command.HasNativeJobs||_recording.IsRecording||_busy)return;
        var meeting=_selected;
        await Run(async()=>{var r=await Cmd("POST",$"/api/meetings/{meeting.Id}/segment-review",new{index=seg.Index,speaker=seg.Segment.Speaker,flagOnly=true,needsReview=!seg.Segment.NeedsReview,expectedUpdatedAt=meeting.UpdatedAt});ShowMeeting(Read<MeetingRecord>(r.GetProperty("meeting")));ContentTabs.SelectedIndex=1;});
    }
    private async void SendQuestion(object sender,RoutedEventArgs e)=>await Run(async()=>
    {
        if(_selected==null||HasEdits||_command.HasNativeJobs||_recording.IsRecording||_recording.HasPendingSave||_recording.HasRecordingFault||string.IsNullOrWhiteSpace(Question.Text)||string.IsNullOrWhiteSpace(_selected.FullTranscript)&&string.IsNullOrWhiteSpace(_selected.SummaryMarkdown))return;
        var p=SummaryProvider.SelectedValue is LlmProviderType s?s:LlmProviderType.OfflineBuiltIn;
        var cfg=_store.GetSnapshot();var error=ProcessingReadiness.Check(cfg,SttProviderType.LocalWhisper,p,false,true);
        if(error!=null){StatusText.Text=error;return;}
        var model=QuickModel.SelectedItem as string??cfg.GetProviderConfig(p).SelectedModel;
        if(p!=LlmProviderType.OfflineBuiltIn&&MessageBox.Show(this,$"Gửi nội dung cuộc họp và câu hỏi đến {ProviderConfig.GetDisplayName(p)} ({model})? Có thể tính phí Cloud.","Xác nhận",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        var r=await Cmd("POST",$"/api/meetings/{_selected.Id}/chat",new{question=Question.Text,provider=p,model});ShowMeeting(Read<MeetingRecord>(r.GetProperty("meeting")));Question.Clear();
    });
    private async void ClearChat(object sender,RoutedEventArgs e)=>await Run(async()=>{if(_selected!=null&&!HasEdits&&!_command.HasNativeJobs&&MessageBox.Show(this,"Xóa lịch sử hỏi đáp?","Xác nhận",MessageBoxButton.YesNo)==MessageBoxResult.Yes){var r=await Cmd("DELETE",$"/api/meetings/{_selected.Id}/chat");ShowMeeting(Read<MeetingRecord>(r.GetProperty("meeting")));}});
    private void OpenSettings(object sender,RoutedEventArgs e)
    {
        if(_busy||_historyPending||_command.HasNativeJobs||_recording.IsRecording||_recording.HasPendingSave){StatusText.Text="Dừng và lưu trước khi đổi cài đặt.";return;}
        if(_settingsPanel!=null)return;
        if(!TryLeaveAux())return;
        _auxReturnStudio=StudioView.Visibility==Visibility.Visible||_selected==null;
        _settingsPanel=new SettingsPanel(this,_store,_whisper,_command,_root,()=>LoadSettings(),()=>CloseAux());
        SettingsHost.Content=_settingsPanel;SettingsHost.Visibility=Visibility.Visible;
        StudioView.Visibility=MeetingView.Visibility=Visibility.Collapsed;UpdateControls();
    }
    private void ShowGuide(object sender,RoutedEventArgs e)
    {
        if(_guidePanel!=null)return;
        if(_busy||!TryLeaveAux())return;
        _auxReturnStudio=StudioView.Visibility==Visibility.Visible||_selected==null;
        _guidePanel=new NativeGuidePanel(this,_root,ShowQuickGuide,()=>OpenStudio(this,new RoutedEventArgs()));
        GuideHost.Content=_guidePanel;GuideHost.Visibility=Visibility.Visible;
        StudioView.Visibility=MeetingView.Visibility=Visibility.Collapsed;UpdateControls();
    }
    private void ShowQuickGuide()
    {
        var guide=new NativeGuideWindow(this,_root);guide.ShowDialog();_store.Update(x=>x.QuickGuideCompleted=true);
    }
    private bool TryLeaveAux()
    {
        if(!AuxVisible)return true;
        if(_settingsPanel!=null&&!_settingsPanel.CanLeave())return false;
        RemoveAux();SetStudio(_auxReturnStudio||_selected==null);UpdateControls();return true;
    }
    private void CloseAux()=>TryLeaveAux();
    private void RemoveAux()
    {
        _settingsPanel?.Release();_settingsPanel=null;_guidePanel=null;
        SettingsHost.Content=GuideHost.Content=null;SettingsHost.Visibility=GuideHost.Visibility=Visibility.Collapsed;
    }
    private string? AssistantContextNotice()
    {
        if(!string.IsNullOrWhiteSpace(_recording.WarningMessage))return _recording.WarningMessage;
        if(!string.IsNullOrWhiteSpace(_signalNotice))return _signalNotice;
        // Do not warn about an old failure while a new processing job is active.
        if(_command.HasNativeJobs)return null;
        if(MeetingView.Visibility==Visibility.Visible&&!string.IsNullOrWhiteSpace(_selected?.LastError))
        {
            string error=_selected.LastError;
            if(error.Contains("404",StringComparison.OrdinalIgnoreCase))return "Model AI không khả dụng. Vào Cài đặt AI, tải danh sách model, chọn model được cấp quyền rồi lưu.";
            if(error.Contains("401",StringComparison.OrdinalIgnoreCase)||error.Contains("403",StringComparison.OrdinalIgnoreCase))return "Kiểm tra đúng API Key, nhà cung cấp và quyền model. Không dán khóa công khai.";
            if(error.Contains("429",StringComparison.OrdinalIgnoreCase))return "API đang giới hạn yêu cầu. Kiểm tra hạn mức; cân nhắc xử lý Offline.";
            return "Xử lý chưa hoàn thành. Kiểm tra thông báo lỗi và thử lại; bản ghi gốc vẫn được giữ.";
        }
        if(_selected?.SummaryNeedsReview==true&&MeetingView.Visibility==Visibility.Visible)return "Biên bản cần nghe và kiểm tra lại.";
        if(!_recording.IsRecording&&StudioView.Visibility==Visibility.Visible&&_store.GetSnapshot().ActiveSttProvider==SttProviderType.LocalWhisper&&!File.Exists(_store.GetSnapshot().LocalWhisperModelPath))return "Chưa chọn model Whisper Offline. Mở Cài đặt để tải/chọn model.";
        return null;
    }
    private string AssistantCurrentContext()
    {
        if(_command.HasNativeJobs)return "Đang phân tích. "+JobState.Text+" Bạn có thể bấm Dừng phân tích để giữ phần đã lưu.";
        if(_recording.IsRecording)return (_recording.IsPaused?"Đang tạm dừng ghi âm.":$"Đang ghi âm · {Elapsed.Text}.") + (_signalNotice==null?" Em theo dõi tín hiệu và lỗi thiết bị.":" "+_signalNotice);
        if(AuxVisible)return "Anh đang cấu hình hoặc xem hướng dẫn. Kiểm tra đúng nhà cung cấp, model và quyền truy cập.";
        return AssistantContextNotice()??"Sẵn sàng. Kiểm tra âm thanh trước cuộc họp; dữ liệu offline giữ tại máy.";
    }
    private void ObserveAssistant()
    {
        if(!_assistantEnabled)return;
        if(AssistantPopup.IsOpen)AssistantTip.Text=AssistantCurrentContext();
        if(!_assistantAlerts)return;
        var notice=AssistantContextNotice();
        if(string.IsNullOrWhiteSpace(notice))
        {
            if(_lastNotice!=null&&StatusText.Text=="Trợ lý: "+_lastNotice)StatusText.Text="Sẵn sàng";
            _lastNotice=null;_dismissedNotice=null;AssistantBadge.Visibility=Visibility.Collapsed;AssistantButton.ToolTip="Trợ lý MeetingAI";
            AssistantNoticePopup.IsOpen=false;_assistantNoticeTimer.Stop();return;
        }
        if(notice==_dismissedNotice||notice==_lastNotice)return;
        _lastNotice=notice;AssistantBadge.Visibility=Visibility.Visible;AssistantButton.ToolTip=notice;AssistantTip.Text=notice;
        _assistantHistory.Insert(0,DateTime.Now.ToString("HH:mm")+" · "+notice);
        if(_assistantHistory.Count>5)_assistantHistory.RemoveAt(5);
        AssistantHistory.ItemsSource=_assistantHistory.ToArray();
        if(IsActive&&!AuxVisible&&!AssistantPopup.IsOpen&&!NativeSmoke.Enabled)
        {
            AssistantNoticeText.Text=notice;AssistantNoticePopup.IsOpen=true;
            _assistantNoticeTimer.Stop();_assistantNoticeTimer.Start();
        }
        StatusText.Text="Trợ lý: "+notice;
        if(DateTime.UtcNow-_noticeTime>TimeSpan.FromSeconds(30)&&DesktopVoice.CanSpeak(_voiceEnabled,_busy||_command.HasNativeJobs,_recording.IsRecording,_recording.HasPendingSave,_closeInProgress))
        { _noticeTime=DateTime.UtcNow;_voice.TrySpeak(notice); }
    }
    private void ShowAssistant(object sender,RoutedEventArgs e)
    {
        AssistantNoticePopup.IsOpen=false;_assistantNoticeTimer.Stop();
        AssistantTip.Text=AssistantCurrentContext();
        AssistantHistory.ItemsSource=_assistantHistory.Count>0?_assistantHistory.ToArray():new[]{"Chưa có lưu ý mới."};
        AssistantPopup.IsOpen=!AssistantPopup.IsOpen;
    }
    private void DismissAssistantNotice(object sender,RoutedEventArgs e){_dismissedNotice=_lastNotice;if(_lastNotice!=null&&StatusText.Text=="Trợ lý: "+_lastNotice)StatusText.Text="Sẵn sàng";AssistantBadge.Visibility=Visibility.Collapsed;AssistantPopup.IsOpen=false;AssistantNoticePopup.IsOpen=false;_assistantNoticeTimer.Stop();}
    private void EnsureTray()
    {
        if(_tray!=null||!NativeTray.ShellAvailable)return;
        try{_tray=new NativeTray(this,()=>{_fullExit=true;Close();if(!_closingApproved&&!_closeInProgress)_fullExit=false;});}
        catch(Exception ex){AppLogger.Error("Native tray setup failed",ex);}
    }
    private void CloseAssistant(object sender,RoutedEventArgs e)=>AssistantPopup.IsOpen=false;
    private void AssistantSettings(object sender,RoutedEventArgs e){AssistantPopup.IsOpen=false;AssistantNoticePopup.IsOpen=false;_assistantNoticeTimer.Stop();OpenSettings(sender,e);}
    private void AssistantGuide(object sender,RoutedEventArgs e){AssistantPopup.IsOpen=false;AssistantNoticePopup.IsOpen=false;_assistantNoticeTimer.Stop();ShowGuide(sender,e);}
    private async void OnClosing(object? sender,CancelEventArgs e)
    {
        if(_closingApproved)return;
        e.Cancel=true;
        if(!_fullExit&&!_sessionEnding&&_trayEnabled)
        {
            EnsureTray();
            if(_tray?.TryHide(_recording.IsRecording)==true)return;
        }
        if(_busy||_polling||_closeInProgress){StatusText.Text="Đang xử lý, thử đóng lại sau.";return;}
        if(!TryLeaveAux()||!DiscardEdits())return;
        if(_command.HasNativeJobs&&MessageBox.Show(this,"Dừng tác vụ AI và giữ tiến độ đã lưu?","Thoát",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        _closeInProgress=true;_voice.Dispose();_timer.Stop();_playerClock.Stop();_searchDelay.Stop();++_historyRevision;_historyScan?.Cancel();
        try
        {
            UpdateControls();
            if(!await Task.Run(()=>_command.DrainNativeJobsAsync(TimeSpan.FromSeconds(20))))
                throw new IOException("Tác vụ AI chưa kết thúc. Chờ dừng an toàn rồi thử đóng lại.");
            await Task.Run(()=>_command.FinalizeActiveRecordingIfAny());
            _player.Close();_closingApproved=true;Close();
        }
        catch(Exception ex){AppLogger.Error("Native close blocked",ex);MessageBox.Show(this,"Chưa lưu được bản ghi. "+ex.Message+"\nThử Dừng & lưu lại.","MeetingAI",MessageBoxButton.OK,MessageBoxImage.Warning);_closeInProgress=false;_fullExit=false;_timer.Start();_playerClock.Start();UpdateControls();}
    }
    private void SummaryModeChanged(object sender,RoutedEventArgs e)
    {
        if(SummaryPreview==null||SummaryText==null)return;
        var edit=EditSummary.IsChecked==true;
        SummaryText.Visibility=edit?Visibility.Visible:Visibility.Collapsed;
        SummaryPreview.Visibility=edit?Visibility.Collapsed:Visibility.Visible;
        if(!edit)RenderSummary();else EmptySummaryPanel.Visibility=Visibility.Collapsed;UpdateControls();
    }
    private void RenderSummary()
    {
        if(SummaryPreview==null||SummaryText==null)return;
        bool empty=string.IsNullOrWhiteSpace(SummaryText.Text)&&EditSummary.IsChecked!=true;
        EmptySummaryPanel.Visibility=empty?Visibility.Visible:Visibility.Collapsed;
        SummaryPreview.Visibility=empty||EditSummary.IsChecked==true?Visibility.Collapsed:Visibility.Visible;
        SummaryPreview.Document=MinutesDocument.Build(SummaryText.Text, (Brush)Resources["TextColor"],(Brush)Resources["Blue"],(Brush)Resources["AccentSoft"]);
    }
    internal Task SmokeRefresh(string id)=>RefreshHistoryAsync(id);
#if MEETINGAI_NATIVE_CI
    internal async Task<JobStatus?> SmokeClickPipeline()
    {
        LoadSettings();UpdateControls();
        if(!PipelineButton.IsEnabled||!PipelineButton.IsVisible)throw new InvalidOperationException("Analysis button is not enabled/visible.");
        PipelineButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var deadline=DateTime.UtcNow.AddSeconds(20);
        while(_busy&&DateTime.UtcNow<deadline)await Task.Delay(50);
        if(_busy)throw new TimeoutException("Analysis button did not return.");
        return _job;
    }
    internal bool SmokeResumeSummaryVisible()=>PipelineButton.IsEnabled&&PipelineButton.Content?.ToString()?.Contains("Tiếp tục tóm tắt")==true;
    internal bool SmokeRunningRouteAndTheme()
    {
        History.ApplyTemplate();
        var surface=History.Template.FindName("ListSurface",History) as Border;
        return !History.IsEnabled&&surface?.Background is SolidColorBrush brush&&brush.Color==((SolidColorBrush)Resources["Sidebar"]).Color&&SttBadge.Text.Contains("Whisper")&&ProcessingPlan.Text.Contains("Whisper Offline");
    }
    internal bool SmokeExportMenu()
    {
        var menu=BuildExportMenu();var rows=menu.Items.OfType<MenuItem>().ToArray();
        bool Has(string title,bool enabled)=>rows.Any(r=>r.Header is string h&&h.StartsWith(title,StringComparison.Ordinal)&&r.IsEnabled==enabled);
        bool has=_selected!=null&&OfficeExportService.ActionRows(_selected).Count>0;
        return Has("Word (.docx) · Chỉ biên bản",!string.IsNullOrWhiteSpace(SummaryText.Text))
            &&Has("Word (.docx) · Kèm lời thoại",true)&&Has("PDF · Chỉ biên bản",!string.IsNullOrWhiteSpace(SummaryText.Text))
            &&Has("PDF · Kèm lời thoại",true)&&Has("Danh sách công việc (.xlsx)",has);
    }
    internal bool SmokeGuideStopVisible()
    {
        ShowGuide(this,new RoutedEventArgs());UpdateLayout();
        bool visible=GuideHost.IsVisible&&TopCancelButton.IsVisible&&TopCancelButton.IsEnabled;
        SmokeDiscardAux();return visible&&MeetingView.IsVisible&&!TopCancelButton.IsVisible;
    }
    internal async Task<bool> SmokeGlobalSaveAndIsolation(string otherId)
    {
        if(_selected==null)return false;
        var id=_selected.Id;var original=_selected.Notes;
        ContentTabs.SelectedIndex=2;
        NotesText.Text=original+"\nCI unsaved note";
        UpdateLayout();
        bool dirty=HasEdits&&UnsavedBar.IsVisible&&GlobalSaveButton.IsEnabled&&
            !Search.IsEnabled&&!PipelineButton.IsEnabled&&!OfflineButton.IsEnabled&&
            !CopyButton.IsEnabled&&!ExportButton.IsEnabled&&!Question.IsEnabled&&!QuestionTasks.IsEnabled;
        GlobalSaveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var deadline=DateTime.UtcNow.AddSeconds(10);while(_busy&&DateTime.UtcNow<deadline)await Task.Delay(50);
        bool saved=!_busy&&!HasEdits&&!UnsavedBar.IsVisible&&_repo.GetById(id)?.Notes.EndsWith("CI unsaved note")==true;
        Question.Text="CI draft question for old meeting";TranscriptSearch.Text="CI old search";
        await RefreshHistoryAsync(otherId);
        bool isolated=_selected?.Id==otherId&&Question.Text==""&&TranscriptSearch.Text=="";
        _repo.Update(id,m=>m.Notes=original);
        await RefreshHistoryAsync(id);
        return dirty&&saved&&isolated;
    }
    internal async Task<bool> SmokeCancelRunningAnalysis()
    {
        if(!CancelButton.IsVisible||!CancelButton.IsEnabled||CancelButton.ActualWidth<100||_job?.State!="running")return false;
        var id=_job.JobId;
        CancelButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var deadline=DateTime.UtcNow.AddSeconds(25);
        while(DateTime.UtcNow<deadline)
        {
            var state=_command.GetNativeJobStatus(id);
            if(state?.State=="cancelled")return true;
            if(state!=null&&state.State!="running")return false;
            await Task.Delay(100);
        }
        return false;
    }
    internal async Task<bool> SmokeGeminiDirectMissingKey()
    {
        UpdateControls();
        if(!GeminiDirectButton.IsEnabled || !GeminiDirectButton.IsVisible)return false;
        GeminiDirectButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var deadline=DateTime.UtcNow.AddSeconds(5);
        while(_busy&&DateTime.UtcNow<deadline)await Task.Delay(50);
        return !_busy&&!_command.HasNativeJobs&&JobState.Text.Contains("Chưa có API Key Gemini");
    }
    internal bool SmokeReviewAndErrorVisible() => ConfirmSummaryButton.IsVisible&&ConfirmSummaryButton.IsEnabled&&ErrorBanner.IsVisible&&ErrorBannerText.Text.Contains("CI lỗi Gemini")&&JobState.Text.Contains("cần kiểm tra");
    internal string SmokeAnalysisMessage=>JobState.Text;
    internal bool SmokePlaybackRate()
    {
        Rate125.IsChecked=true;bool changed=Math.Abs(_player.SpeedRatio-1.25)<.001;
        Rate1.IsChecked=true;return changed&&Math.Abs(_player.SpeedRatio-1)<.001;
    }
    internal async Task<JobStatus?> SmokePasteAndSummarize(string title,string transcript,bool offline)
    {
        await Run(()=>CreateTextCore(title,transcript,offline));return _job;
    }
    internal SettingsPanel SmokeOpenSettings()
    {
        OpenSettings(this,new RoutedEventArgs());
        return _settingsPanel??throw new InvalidOperationException("Settings host did not open");
    }
    internal NativeGuidePanel SmokeOpenGuide()
    {
        ShowGuide(this,new RoutedEventArgs());
        return _guidePanel??throw new InvalidOperationException("Guide host did not open");
    }
    internal bool SmokeAuxVisible(bool settings)=>settings?SettingsHost.IsVisible&&!StudioView.IsVisible&&!MeetingView.IsVisible:GuideHost.IsVisible&&!StudioView.IsVisible&&!MeetingView.IsVisible;
    internal void SmokeDiscardAux(){RemoveAux();SetStudio(_auxReturnStudio||_selected==null);UpdateControls();}
    internal bool SmokeBuildLabel=>VersionLabel.Text=="v"+Program.BuildInfo.Split('·')[0].Trim()+" · Native";
    internal async Task<bool> SmokeAwaitAnalysisIdle()
    {
        var deadline=DateTime.UtcNow.AddSeconds(10);
        while((_busy||_polling||_historyPending||_job?.State=="running"||_command.HasNativeJobs)&&DateTime.UtcNow<deadline)await Task.Delay(100);
        return !_busy&&!_polling&&!_historyPending&&_job?.State!="running"&&!_command.HasNativeJobs&&PipelineButton.IsEnabled&&CancelButton.Visibility==Visibility.Collapsed&&!StatusText.Text.Contains("Không tìm thấy model Whisper");
    }
    internal async Task<bool> SmokeTitleSave(string title)
    {
        if(_selected==null)return false;
        MeetingTitle.Text=title;
        await SaveEditsCore();
        return _selected.Title==title;
    }
    internal async Task<bool> SmokeDraftSave()
    {
        if(_selected==null||string.IsNullOrWhiteSpace(_selected.SummaryMarkdown))return false;
        var old=_selected;var changed=old.SummaryMarkdown+"\n\nCI draft revision";
        ContentTabs.SelectedIndex=0;await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        EditSummary.IsChecked=true;SummaryText.Text=changed;UpdateControls();UpdateLayout();
        await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        if(!SaveButton.IsEnabled||!SaveButton.IsVisible)
            throw new InvalidOperationException($"Draft Save button state: enabled={SaveButton.IsEnabled}, visible={SaveButton.IsVisible}, editing={EditSummary.IsChecked}, dirty={HasEdits}, busy={_busy}");
        await SaveEditsCore();
        var result=_repo.GetById(old.Id);
        bool saved=result!=null&&SameText(result.SummaryMarkdown,changed)&&result.SummaryNeedsReview;
        // Synthetic fixture only: restore initial content for the export checks.
        _repo.Update(old.Id,m=>{m.SummaryMarkdown=old.SummaryMarkdown;m.SummaryNeedsReview=old.SummaryNeedsReview;});await RefreshHistoryAsync(old.Id);
        return saved;
    }
    internal bool SmokeTranscriptTimeline()
    {
        ContentTabs.SelectedIndex=1;
        EditTranscript.IsChecked=false;
        bool timeline=Segments.Items.Count>0&&SegmentPane.Visibility==Visibility.Visible;
        EditTranscript.IsChecked=true;
        bool editor=TranscriptText.Visibility==Visibility.Visible&&SegmentPane.Visibility==Visibility.Collapsed;
        EditTranscript.IsChecked=false;
        return timeline&&editor;
    }
    internal bool SmokeAssistant()
    {
        ShowAssistant(AssistantButton,new RoutedEventArgs());
        bool open=AssistantButton.IsVisible&&AssistantButton.ActualHeight>=40&&AssistantPopup.IsOpen&&!string.IsNullOrWhiteSpace(AssistantTip.Text)&&AssistantHistory.Items.Count>0;
        CloseAssistant(AssistantButton,new RoutedEventArgs());
        return open&&!AssistantPopup.IsOpen;
    }
    internal FrameworkElement SmokeOpenAssistantPanel()
    {
        if(!AssistantPopup.IsOpen)ShowAssistant(AssistantButton,new RoutedEventArgs());
        return AssistantPopup.Child as FrameworkElement??throw new InvalidOperationException("Assistant panel not rendered");
    }
    internal void SmokeCloseAssistantPanel()=>CloseAssistant(AssistantButton,new RoutedEventArgs());
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint="GetWindowLongPtrW",SetLastError=true)]
    private static extern IntPtr GetWindowStyle(IntPtr window,int index);
    internal bool SmokeNativeChrome()
    {
        long style=GetWindowStyle(new System.Windows.Interop.WindowInteropHelper(this).Handle,-16).ToInt64();
        const long caption=0x00C00000,systemMenu=0x00080000,thickFrame=0x00040000,minimize=0x00020000,maximize=0x00010000;
        long required=caption|systemMenu|thickFrame|minimize|maximize;
        return (style&required)==required&&ResizeMode==ResizeMode.CanResize&&WindowStyle==WindowStyle.SingleBorderWindow;
    }
    internal bool SmokeResolvedNotice()
    {
        ObserveAssistant();
        return _lastNotice==null&&AssistantBadge.Visibility==Visibility.Collapsed&&!StatusText.Text.StartsWith("Trợ lý: Chưa chọn model",StringComparison.Ordinal);
    }
    internal bool SmokeDesktopExtras()
    {
        var guard=DesktopVoice.CanSpeak(true,false,false,false,false)
            && !DesktopVoice.CanSpeak(false,false,false,false,false)
            && !DesktopVoice.CanSpeak(true,false,true,false,false)
            && !DesktopVoice.CanSpeak(true,false,false,true,false)
            && !DesktopVoice.CanSpeak(true,true,false,false,false)
            && !DesktopVoice.CanSpeak(true,false,false,false,true);
        if(NativeTray.ShellAvailable)
        {
            EnsureTray();if(_tray==null)return false;
            if(!_tray.TryHide(false))return false;
            var hidden=!IsVisible;_tray.Restore();return guard&&hidden&&IsVisible;
        }
        return guard&&IsVisible;
    }
    internal double SmokePreviewHeight => SummaryPreview.ActualHeight;
    internal bool SmokeStudioVisible=>StudioView.IsVisible&&!MeetingView.IsVisible;
    internal bool SmokeMeetingVisible=>MeetingView.IsVisible&&!StudioView.IsVisible;
    internal bool SmokeOnboardingMissingKey()
    {
        var old=_store.GetSnapshot();
        _store.Update(s=>{s.ActiveLlmProvider=LlmProviderType.Gemini;s.ActiveSttProvider=SttProviderType.GeminiAudio;});LoadSettings();UpdateControls();
        bool shown=OnboardingBanner.IsVisible&&UseOfflineButton.IsEnabled;
        UseOfflineButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var offline=_store.GetSnapshot();
        bool switched=offline.ActiveLlmProvider==LlmProviderType.OfflineBuiltIn&&offline.ActiveSttProvider==SttProviderType.LocalWhisper&&!OnboardingBanner.IsVisible&&ProcessingPlan.Text.Contains("Âm thanh giữ trên máy")&&ProcessingPlan.Text.Contains("Text giữ trên máy");
        _store.Update(s=>{s.ActiveLlmProvider=old.ActiveLlmProvider;s.ActiveSttProvider=old.ActiveSttProvider;});LoadSettings();UpdateControls();
        return shown&&switched;
    }
    private RecordingStatusSnapshot? _smokeRecordingBefore;
    internal bool SmokeAudioCheckView()
    {
        _smokeRecordingBefore=_recording;_timer.Stop();
        var sample=new RecordingStatusSnapshot{IsRecording=true,IsAudioCheck=true,Mode=RecordingMode.Both,ElapsedSeconds=3,SystemSourceActive=true,MicSourceActive=true,SystemLevel=.2f,SystemDeviceName="CI Loa",MicDeviceName="CI Micro"};
        _recording=sample;UpdateAudioCheckUi(sample);UpdateControls();bool first=TopStopRecordingButton.IsVisible&&TopStopRecordingButton.IsEnabled&&AudioCheckPanel.IsVisible&&AudioCheckInstruction.Text.Contains("Bước Loa")&&AudioCheckSystem.Text.Contains("Đã thấy tín hiệu");
        sample.ElapsedSeconds=12;sample.SystemLevel=0;sample.MicLevel=.2f;UpdateAudioCheckUi(sample);
        return first&&AudioCheckInstruction.Text.Contains("Bước Micro")&&AudioCheckMic.Text.Contains("Đã thấy tín hiệu");
    }
    internal void SmokeResetAudioCheckView(){_recording=_smokeRecordingBefore??new RecordingStatusSnapshot();_smokeRecordingBefore=null;UpdateAudioCheckUi(_recording);UpdateControls();_timer.Start();}
    internal async Task<bool> SmokeSegmentFlag()
    {
        ContentTabs.SelectedIndex=1;
        if(Segments.Items.Count==0||Segments.Items[0] is not SegmentEntry seg)return false;
        var id=_selected?.Id;var expected=!seg.Segment.NeedsReview;var speaker=seg.Segment.Speaker;var inferred=seg.Segment.SpeakerInferred;
        await ToggleSegmentFlagCore(seg);
        var after=id==null?null:_repo.GetById(id)?.Segments.ElementAtOrDefault(seg.Index);
        return after!=null&&after.NeedsReview==expected&&after.Speaker==speaker&&after.SpeakerInferred==inferred;
    }
    internal async Task<bool> SmokeChatBubbles()
    {
        ContentTabs.SelectedIndex=2;Question.Text="Tóm tắt đầu việc";SendChatButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var deadline=DateTime.UtcNow.AddSeconds(20);while(_busy&&DateTime.UtcNow<deadline)await Task.Delay(50);
        if(_busy||ChatBubbles.Items.Count<2||_selected?.ChatHistory.Count<2)return false;
        ChatBubbles.ScrollIntoView(ChatBubbles.Items[ChatBubbles.Items.Count-1]);UpdateLayout();
        await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        var row=ChatBubbles.ItemContainerGenerator.ContainerFromIndex(ChatBubbles.Items.Count-1);
        return row is DependencyObject obj&&FindVisual<ChatMarkdownView>(obj)?.Document.Blocks.OfType<Table>().Any()==true;
    }
    private static T? FindVisual<T>(DependencyObject root) where T:DependencyObject
    {
        if(root is T item)return item;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            if(FindVisual<T>(VisualTreeHelper.GetChild(root,i)) is T matched)return matched;
        return null;
    }
    internal void SmokeLightTheme(bool light)=>ApplyTheme(light);
    internal bool SmokeRestoredRecordingControls()
    {
        bool initial=AutoProcess.IsChecked==true;
        AutoProcess.IsChecked=!initial;bool saved=_store.GetSnapshot().AutoSummarizeAfterTranscribe==!initial;AutoProcess.IsChecked=initial;
        ModeSystem.IsChecked=true;bool system=Mode.SelectedValue is RecordingMode m&&m==RecordingMode.SystemOnly;ModeBoth.IsChecked=true;
        return saved&&system&&Mode.SelectedValue is RecordingMode finalMode&&finalMode==RecordingMode.Both&&Dropzone.IsVisible&&LevelsHistory.Items.Count==48;
    }
    internal bool SmokeRecordIdle=>StartButton.IsEnabled&&StartButton.IsVisible&&!_recording.IsRecording;
    internal void SmokeOpenStudio()=>OpenStudio(this,new RoutedEventArgs());
    internal void SmokeReturnMeeting()=>ReturnMeeting(this,new RoutedEventArgs());
    internal void SmokeSetEdit(bool value) => EditSummary.IsChecked=value;
    internal bool SmokeEditVisible => SummaryText.Visibility==Visibility.Visible;
    internal string SmokeSummary => SummaryText.Text;
    internal void SmokeFinish(){_timer.Stop();_playerClock.Stop();_player.Close();_closingApproved=true;Close();}
#endif
}

