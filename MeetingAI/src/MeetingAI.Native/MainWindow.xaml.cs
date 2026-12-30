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
    private bool _assistantAlerts, _compactLayout;
    private readonly DispatcherTimer _searchDelay = new() { Interval=TimeSpan.FromMilliseconds(300) };
    private CancellationTokenSource? _historyScan;
    private int _historyRevision;
    private bool _historyPending;
    private bool _ready, _busy, _polling, _loadingHistory, _closingApproved, _closeInProgress;
    private MeetingRecord? _selected;
    private JobStatus? _job;
    private RecordingStatusSnapshot _recording = new();
    private DateTime? _audioCheckEnd;
    private sealed record Choice<T>(T Id, string Name);
    private sealed record SegmentEntry(int Index, TranscriptSegment Segment) { public string Label => $"{TimeSpan.FromSeconds(Segment.StartSeconds):hh\\:mm\\:ss}  {(Segment.NeedsReview ? "⚠ " : "")}{Segment.Speaker}  {Segment.Text}"; }

    public MainWindow(LocalWebApiServer command, SettingsStore store, MeetingRepository repo, LocalWhisperManager whisper, string root, int recovered, int jobs)
    {
        _command = command; _store = store; _repo = repo; _whisper = whisper; _root = root;
        InitializeComponent();
        Mode.ItemsSource = new[] { new Choice<RecordingMode>(RecordingMode.Both,"Loa + Micro"), new Choice<RecordingMode>(RecordingMode.SystemOnly,"Chỉ loa"), new Choice<RecordingMode>(RecordingMode.MicOnly,"Chỉ micro") };
        SpeechProvider.ItemsSource = new[] { new Choice<SttProviderType?>(null,"STT: Tự động"), new Choice<SttProviderType?>(SttProviderType.LocalWhisper,"Whisper offline"), new Choice<SttProviderType?>(SttProviderType.GeminiAudio,"Gemini Audio"), new Choice<SttProviderType?>(SttProviderType.OpenAIWhisper,"OpenAI STT"),new Choice<SttProviderType?>(SttProviderType.GroqWhisper,"Groq STT"),new Choice<SttProviderType?>(SttProviderType.CustomOpenAIWhisper,"Custom STT") };
        LanguagePicker.ItemsSource = Languages;
        SummaryProvider.ItemsSource = Enum.GetValues<LlmProviderType>().Select(p => new Choice<LlmProviderType>(p, ProviderConfig.GetDisplayName(p))).ToArray();
        TemplatePicker.ItemsSource = SummaryTemplates.All; TemplatePicker.DisplayMemberPath = "Name"; TemplatePicker.SelectedValuePath = "Id";
        foreach (var c in new[] { Mode, SpeechProvider, LanguagePicker, SummaryProvider }) { c.DisplayMemberPath = "Name"; c.SelectedValuePath = "Id"; }
        ExportFormat.ItemsSource = new[] { "docx","xlsx","md","txt","srt","html","doc" }; ExportFormat.SelectedIndex = 0;
        SpeechProvider.SelectedIndex = 0;
        RatePicker.ItemsSource=new[]{1.0,1.25,1.5,2.0};RatePicker.SelectedIndex=0;
        SpeechProvider.SelectionChanged+=(_,_)=>UpdateProviderBadges();SummaryProvider.SelectionChanged+=(_,_)=>UpdateProviderBadges();
        LoadSettings();
        _player.MediaFailed += (_, e) => StatusText.Text = "Không phát được âm thanh: " + e.ErrorException.Message;
        _ready = true;UpdateProviderBadges();
        TranscriptText.TextChanged += (_,_)=>UpdateControls();
        _searchDelay.Tick += async (_,_)=>{_searchDelay.Stop();if(!_busy&&!HasEdits&&!_command.HasNativeJobs) await RefreshHistoryAsync();};
        UpdateControls();
        _timer.Tick += Poll;
        SizeChanged += (_,_)=>UpdateCompactLayout();
        Loaded += async (_, _) =>
        {
            _timer.Start();
            UpdateCompactLayout();
            await Run(async () => { await Devices(); await RefreshStatus(); await RefreshHistoryAsync(); });
            if (recovered + jobs > 0) StatusText.Text = $"Đã khôi phục {recovered} bản ghi và {jobs} tác vụ gián đoạn.";
            if (!_store.GetSnapshot().QuickGuideCompleted && !NativeSmoke.Enabled) ShowGuide(this, new RoutedEventArgs());
            if (NativeSmoke.Enabled) await NativeSmoke.RunAsync(this, _command, _repo, _store, _root);
        };
        Closing += OnClosing;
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
        Mode.SelectedValue = s.RecordingMode;SystemGain.Value=s.SystemGain;MicGain.Value=s.MicGain;
        SpeechProvider.SelectedValue=s.ActiveSttProvider;
        if(SpeechProvider.SelectedIndex<0)SpeechProvider.SelectedIndex=0;
        LanguagePicker.SelectedValue = s.SttLanguage;
        if (LanguagePicker.SelectedIndex < 0) LanguagePicker.SelectedIndex = 0;
        SummaryProvider.SelectedValue = s.ActiveLlmProvider;
        TemplatePicker.SelectedValue = s.DefaultTemplateId;
        if (TemplatePicker.SelectedIndex < 0) TemplatePicker.SelectedIndex = 0;
        _assistantAlerts=s.AssistantAlertsEnabled;
        AssistantButton.Visibility = s.AssistantEnabled ? Visibility.Visible : Visibility.Collapsed;
        ApplyTheme(s.Theme == "light");UpdateProviderBadges();
    }
    private void ApplyTheme(bool light)
    {
        foreach (var p in new Dictionary<string,string> { ["Sidebar"]=light?"#FFFFFF":"#0F1624",["Surface"]=light?"#F1F5F9":"#090D16",["Panel"]=light?"#FFFFFF":"#131C2E",["Input"]=light?"#F8FAFC":"#0B111E",["TextColor"]=light?"#0F172A":"#F1F5F9",["Muted"]=light?"#64748B":"#94A3B8",["BorderColor"]=light?"#CBD5E1":"#303B4B" }) Resources[p.Key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(p.Value));
        RenderSummary();
    }
    private void UpdateProviderBadges()
    {
        if(!_ready)return;
        var p=SummaryProvider.SelectedValue is LlmProviderType llm?llm:LlmProviderType.OfflineBuiltIn;
        var name=ProviderConfig.GetDisplayName(p);
        var stt=SpeechProvider.SelectedItem is Choice<SttProviderType?> st?st.Name:"Tự động";
        SttBadge.Text=stt.StartsWith("STT:")?stt:"STT: "+stt;
        AiBadge.Text="AI: "+name;AiBadge.ToolTip=AiBadge.Text;
        SettingsProviderBadge.Text=name;SettingsProviderBadge.ToolTip=name;
    }
    private void SetStudio(bool studio)
    {
        StudioView.Visibility=studio?Visibility.Visible:Visibility.Collapsed;
        MeetingView.Visibility=studio?Visibility.Collapsed:Visibility.Visible;
        ReturnMeetingButton.Visibility=studio&&_selected!=null?Visibility.Visible:Visibility.Collapsed;
    }
    private void OpenStudio(object sender,RoutedEventArgs e){if(!_ready||_busy||_command.HasNativeJobs||_recording.IsRecording||_recording.HasPendingSave)return;if(_playing!=null)_player.Pause();SetStudio(true);UpdateControls();}
    private void ReturnMeeting(object sender,RoutedEventArgs e){if(_selected!=null&&!_recording.IsRecording&&!_recording.HasPendingSave){SetStudio(false);UpdateControls();}}
    private void ToggleTheme(object sender,RoutedEventArgs e)
    {
        var s = _store.Update(x => x.Theme = x.Theme == "light" ? "dark" : "light");
        ApplyTheme(s.Theme == "light");
    }
    private async Task Devices()
    {
        var r = await Cmd("GET","/api/recorder/devices");
        var s = _store.GetSnapshot();
        static List<AudioDeviceInfo> WithDefault(JsonElement data) => new[] { new AudioDeviceInfo { Id="", Name="Mặc định Windows" } }.Concat(Read<List<AudioDeviceInfo>>(data)).ToList();
        OutputDevice.ItemsSource = WithDefault(r.GetProperty("outputDevices"));
        InputDevice.ItemsSource = WithDefault(r.GetProperty("inputDevices"));
        OutputDevice.SelectedValue = s.SelectedOutputDeviceId ?? "";
        InputDevice.SelectedValue = s.SelectedMicDeviceId ?? "";
        if (OutputDevice.SelectedIndex < 0) OutputDevice.SelectedIndex=0;
        if (InputDevice.SelectedIndex < 0) InputDevice.SelectedIndex=0;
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
            try { History.ItemsSource=records;History.SelectedItem=entry;HistoryCount.Text=records.Count.ToString(); }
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
    private bool HasEdits => _selected != null && (TranscriptText.Text != _selected.FullTranscript || SummaryText.Text != _selected.SummaryMarkdown || NotesText.Text != _selected.Notes);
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
        if (!DiscardEdits()) { _loadingHistory=true; History.SelectedItem=History.Items.Cast<MeetingHistoryEntry>().FirstOrDefault(x=>x.Id==_selected?.Id); _loadingHistory=false; return; }
        _searchDelay.Stop();
        await Run(async () => {
            var meeting=await Task.Run(()=>_repo.GetById(entry.Id));
            if(meeting==null){StatusText.Text="Không đọc được cuộc họp đã chọn.";await RefreshHistoryAsync();return;}
            ShowMeeting(meeting);await AttachJob();
        });
    }
    private void ShowMeeting(MeetingRecord m)
    {
        if (_selected?.Id != m.Id) { _player.Close(); _playing=null; _job=null; }
        _selected=m;
        MeetingTitle.Text=m.Title;
        MeetingMeta.Text=$"{m.CreatedAt:dd/MM/yyyy HH:mm} · {m.DetectedApp} · {TimeSpan.FromSeconds(m.DurationSeconds):hh\\:mm\\:ss} · {m.SttEngineUsed ?? m.Status.ToString()}";
        TranscriptText.Text=m.FullTranscript; SummaryText.Text=m.SummaryMarkdown; NotesText.Text=m.Notes;
        EditSummary.IsChecked=false; RenderSummary();
        if(!_recording.IsRecording) SetStudio(false);
        ChatText.Text=string.Join("\n\n",m.ChatHistory.Select(x=>$"{(x.Role=="user"?"Bạn":"MeetingAI")}: {x.Content}"));
        Segments.ItemsSource=m.Segments.Select((x,i)=>new SegmentEntry(i,x)).ToArray();
        JobState.Text=m.SummaryNeedsReview?"⚠ Biên bản cần kiểm tra lại.":m.LastError??"";
        UpdateControls();
    }
    private void ClearMeeting(){_selected=null;_player.Close();_playing=null;_job=null;MeetingTitle.Text="Chọn hoặc tạo cuộc họp";MeetingMeta.Text=TranscriptText.Text=SummaryText.Text=NotesText.Text=ChatText.Text=JobState.Text="";Segments.ItemsSource=null;RenderSummary();SetStudio(true);UpdateControls();}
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
        CaptionText.Text=_recording.WarningMessage??(_recording.LiveCaption==null?"":(_recording.LiveCaption.Text+" "+_recording.LiveCaption.Message).Trim());
        if (_assistantAlerts && !string.IsNullOrWhiteSpace(_recording.WarningMessage)) StatusText.Text=_recording.WarningMessage;
        UpdateControls();
    }
    private async void Poll(object? sender,EventArgs e)
    {
        if(_busy||_polling||_closeInProgress||_historyPending)return;
        _polling=true;
        try
        {
            await RefreshStatus();
            if(_audioCheckEnd.HasValue && DateTime.UtcNow>=_audioCheckEnd.Value && _recording.IsRecording)
            { _audioCheckEnd=null; await Run(StopCore); }
            if(_selected!=null && _job!=null && _job.State=="running")
            {
                var id=_selected.Id; var j=_command.GetNativeJobStatus(_job.JobId);
                if(j==null){_job=null;UpdateControls();return;}
                if (_selected?.Id!=id) return;
                _job=j; JobState.Text=j.Message+(string.IsNullOrWhiteSpace(j.Error)?"":" · "+j.Error);
                if(j.State!="running" && !HasEdits)
                {
                    await RefreshHistoryAsync(id); StatusText.Text=j.State=="completed"?"Đã xử lý xong":j.Error??j.Message;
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
        HistoryColumn.Width=new GridLength(compact?218:268);
        StageColumn.Width=new GridLength(compact?1:3,GridUnitType.Star);GapColumn.Width=new GridLength(compact?0:12);SourceColumn.Width=compact?new GridLength(0):new GridLength(2,GridUnitType.Star);
        Grid.SetColumn(SourceCard,compact?0:2);Grid.SetRow(SourceCard,compact?1:0);SourceCard.Margin=compact?new Thickness(0,12,0,0):new Thickness(0);
        PlayButton.Content=compact?"▶":"▶ Nghe";
        PauseAudioButton.Content=compact?"Ⅱ":"Tạm dừng nghe";
        StopAudioButton.Content=compact?"■":"■ Dừng nghe";
        ExportFormat.Width=compact?86:120;
        ExportButton.Content=compact?"Xuất":"Xuất file";
        PrintButton.Content=compact?"PDF":"In PDF";
        SaveButton.Content=compact?"Lưu":"Lưu nội dung";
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
        StartButton.IsEnabled=CheckButton.IsEnabled=!capture&&available;
        NavStudioButton.IsEnabled=!processing&&!_busy&&!_closeInProgress&&!capture;ReturnMeetingButton.IsEnabled=available&&!capture;
        ReturnMeetingButton.Visibility=StudioView.Visibility==Visibility.Visible&&hasMeeting?Visibility.Visible:Visibility.Collapsed;
        StartButton.Visibility=CheckButton.Visibility=capture?Visibility.Collapsed:Visibility.Visible;
        RecordTitle.IsEnabled=SystemGain.IsEnabled=MicGain.IsEnabled=!capture&&!_busy;
        CaptionToggle.IsEnabled=!_busy&&!_closeInProgress;
        AudioBar.Visibility=hasAudio?Visibility.Visible:Visibility.Collapsed;
        OfflineButton.IsEnabled=hasMeeting&&!capture&&available&&(hasAudio||!string.IsNullOrWhiteSpace(TranscriptText.Text));
        ImportButton.IsEnabled=PasteButton.IsEnabled=!capture&&available;
        Search.IsEnabled=!_busy&&!_closeInProgress&&!processing&&!capture;History.IsEnabled=available&&!capture;
        PipelineButton.IsEnabled=TranscribeButton.IsEnabled=hasAudio&&!capture&&available;
        SummarizeButton.IsEnabled=hasMeeting&&!capture&&available&&!string.IsNullOrWhiteSpace(TranscriptText.Text);
        RenameButton.IsEnabled=DeleteButton.IsEnabled=SaveButton.IsEnabled=hasMeeting&&available&&!capture;
        PlayButton.IsEnabled=PauseAudioButton.IsEnabled=StopAudioButton.IsEnabled=hasAudio&&!capture&&available;
        ExportButton.IsEnabled=PrintButton.IsEnabled=hasMeeting&&available&&!capture;
        RefreshDeviceButton.IsEnabled=!capture&&available;
        EditSummary.IsEnabled=hasMeeting&&available&&!capture;
        StopButton.IsEnabled=capture&&!_busy&&!_closeInProgress;
        CaptureActions.Visibility=capture?Visibility.Visible:Visibility.Collapsed;
        PauseButton.Visibility=StopButton.Visibility=capture?Visibility.Visible:Visibility.Collapsed;
        PauseButton.IsEnabled=_recording.IsRecording&&!_recording.HasRecordingFault&&!_busy&&!_closeInProgress;
        PauseButton.Content=_recording.IsPaused?"Tiếp tục":"Tạm dừng";
        Mode.IsEnabled=OutputDevice.IsEnabled=InputDevice.IsEnabled=!capture&&!_busy;
        CancelButton.IsEnabled=_job?.State=="running"&&!_busy;
        TranscriptText.IsReadOnly=SummaryText.IsReadOnly=NotesText.IsReadOnly=!available||capture;
    }
    private async Task StartCore(bool check)
    {
        _player.Close();_playing=null;
        if(HasEdits){StatusText.Text="Lưu nội dung đang sửa trước khi ghi âm.";return;}
        SetStudio(true);
        await Cmd("POST","/api/recorder/start",new {title=RecordTitle.Text,isAudioCheck=check, mode=Mode.SelectedValue is RecordingMode r?r:RecordingMode.Both,outputDeviceId=OutputDevice.SelectedValue as string??"",micDeviceId=InputDevice.SelectedValue as string??"",systemGain=(float)SystemGain.Value,micGain=(float)MicGain.Value,liveCaptionEnabled=CaptionToggle.IsChecked==true&&!check});
        _audioCheckEnd=check?DateTime.UtcNow.AddSeconds(20):null;
        await RefreshStatus();
    }
    private async void StartRecording(object sender,RoutedEventArgs e)=>await Run(()=>StartCore(false));
    private async void AudioCheck(object sender,RoutedEventArgs e)=>await Run(()=>StartCore(true));
    private async void PauseResume(object sender,RoutedEventArgs e)=>await Run(async()=>{await Cmd("POST",_recording.IsPaused?"/api/recorder/resume":"/api/recorder/pause");await RefreshStatus();});
    private async Task StopCore()
    {
        _audioCheckEnd=null;
        try
        {
            var r=await Cmd("POST","/api/recorder/stop");
            if(r.TryGetProperty("meeting",out var m)&&m.ValueKind==JsonValueKind.Object){var saved=Read<MeetingRecord>(m);RecordTitle.Clear();await RefreshStatus();if(!HasEdits)await RefreshHistoryAsync(saved.Id);else StatusText.Text="Đã lưu bản ghi mới; lưu nội dung đang sửa trước khi mở.";}
            foreach(var key in new[]{"silentWarning","qualityWarning"})if(r.TryGetProperty(key,out var warning)&&warning.ValueKind==JsonValueKind.String)StatusText.Text=warning.GetString();
        }
        finally{await RefreshStatus();}
    }
    private async void StopRecording(object sender,RoutedEventArgs e)=>await Run(StopCore);
    private async void CaptionChanged(object sender,RoutedEventArgs e)
    {
        if(!_ready||!_recording.IsRecording)return;
        await Run(async()=>{await Cmd("POST","/api/recorder/captions",new {enabled=CaptionToggle.IsChecked==true}); await RefreshStatus();});
    }
    private async void ImportAudio(object sender,RoutedEventArgs e)
    {
        if(!DiscardEdits())return;
        await Run(async()=>{var r=await Cmd("POST","/api/dialogs/pick-audio");if(r.TryGetProperty("meeting",out var m))await RefreshHistoryAsync(Read<MeetingRecord>(m).Id);});
    }
    private async void CreateText(object sender,RoutedEventArgs e)
    {
        if(!DiscardEdits())return;
        var d=new TextPrompt("Dán văn bản cuộc họp","Nội dung", "",true){Owner=this};
        if(d.ShowDialog()!=true)return;
        await Run(async()=>{var r=await Cmd("POST","/api/meetings/create-text",new{transcript=d.Value});await RefreshHistoryAsync(Read<MeetingRecord>(r.GetProperty("meeting")).Id);ContentTabs.SelectedIndex=1;});
    }
    private async Task StartJob(string action,bool offline=false)
    {
        if(_selected==null){StatusText.Text="Chọn cuộc họp trước.";return;}
        if(HasEdits){StatusText.Text="Lưu nội dung trước khi xử lý.";return;}
        if(_recording.IsRecording||_recording.HasPendingSave||_recording.HasRecordingFault){StatusText.Text="Dừng và lưu bản ghi trước khi phân tích.";return;}
        if(_command.HasNativeJobs){StatusText.Text="Chờ tác vụ AI hiện tại kết thúc.";return;}
        var provider=offline?LlmProviderType.OfflineBuiltIn:SummaryProvider.SelectedValue is LlmProviderType p?p:LlmProviderType.OfflineBuiltIn;
        SttProviderType? speech=offline?SttProviderType.LocalWhisper:SpeechProvider.SelectedItem is Choice<SttProviderType?> st?st.Id:null;
        var actual= speech??LocalWebApiServer.ResolveSpeechProvider(provider,_store.GetSnapshot().ActiveSttProvider);
        bool willTranscribe=action=="pipeline"||action=="transcribe";
        bool sendsAudio=willTranscribe&&actual!=SttProviderType.LocalWhisper&&!string.IsNullOrWhiteSpace(_selected.AudioFilePath);
        bool sendsText=action!="transcribe"&&provider!=LlmProviderType.OfflineBuiltIn;
        if((sendsAudio||sendsText)&&MessageBox.Show(this,$"Sử dụng nhà cung cấp đã chọn ({(sendsAudio?"âm thanh ":"")}{(sendsText?"văn bản":"")}). Tiếp tục?","Xác nhận xử lý",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        var s=_store.GetSnapshot();
        if(willTranscribe&&actual==SttProviderType.LocalWhisper&&!string.IsNullOrWhiteSpace(s.LocalWhisperModelPath)&&!File.Exists(s.LocalWhisperModelPath))
        {StatusText.Text="Không tìm thấy model Whisper đã chọn. Chọn lại trong Cài đặt.";return;}
        var r=await Cmd("POST",$"/api/meetings/{_selected.Id}/{action}",new{provider,model=s.GetProviderConfig(provider).SelectedModel,sttProvider=speech,sttLanguage=LanguagePicker.SelectedValue as string??"auto",templateId=TemplatePicker.SelectedValue as string});
        _job=Read<JobStatus>(r.GetProperty("job"));JobState.Text=_job.Message;UpdateControls();
    }
    private async void Pipeline(object sender,RoutedEventArgs e)=>await Run(()=>StartJob("pipeline"));
    private async void OfflinePipeline(object sender,RoutedEventArgs e)=>await Run(()=>StartJob(string.IsNullOrWhiteSpace(TranscriptText.Text)?"pipeline":"summarize",true));
    private async void Transcribe(object sender,RoutedEventArgs e)=>await Run(()=>StartJob("transcribe"));
    private async void Summarize(object sender,RoutedEventArgs e)=>await Run(()=>StartJob("summarize"));
    private async void CancelJob(object sender,RoutedEventArgs e)=>await Run(async()=>{if(_job!=null)await Cmd("POST",$"/api/jobs/{_job.JobId}/cancel");});
    private async void SaveEdits(object sender,RoutedEventArgs e)=>await Run(async()=>
    {
        if(_selected==null)return;
        var old=_selected;
        var summaryChanged=SummaryText.Text!=old.SummaryMarkdown;
        bool confirm=summaryChanged&&MessageBox.Show(this,"Đã kiểm tra và xác nhận bản tóm tắt mới?","Xác nhận",MessageBoxButton.YesNo)==MessageBoxResult.Yes;
        var r=await Cmd("PUT",$"/api/meetings/{old.Id}",new {fullTranscript=TranscriptText.Text==old.FullTranscript?null:TranscriptText.Text,summaryMarkdown=summaryChanged?SummaryText.Text:null,notes=NotesText.Text,expectedFullTranscript=old.FullTranscript,expectedSummaryMarkdown=old.SummaryMarkdown,confirmSummaryReview=confirm});
        ShowMeeting(Read<MeetingRecord>(r.GetProperty("meeting")));await RefreshHistoryAsync(old.Id);StatusText.Text="Đã lưu.";
    });
    private async void RenameMeeting(object sender,RoutedEventArgs e)
    {
        if(_selected==null||!DiscardEdits())return;
        var d=new TextPrompt("Đổi tên","Tên cuộc họp",_selected.Title){Owner=this};if(d.ShowDialog()!=true)return;
        await Run(async()=>{var r=await Cmd("PUT",$"/api/meetings/{_selected.Id}",new{title=d.Value});await RefreshHistoryAsync(Read<MeetingRecord>(r.GetProperty("meeting")).Id);});
    }
    private async void DeleteMeeting(object sender,RoutedEventArgs e)
    {
        if(_selected==null||MessageBox.Show(this,$"Xóa bản ghi, lời thoại và biên bản của '{_selected.Title}'? Không thể hoàn tác.","Xóa cuộc họp",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        await Run(async()=>{_player.Close();_playing=null;await Cmd("DELETE",$"/api/meetings/{_selected.Id}");ClearMeeting();await RefreshHistoryAsync();});
    }
    private async void ExportMeeting(object sender,RoutedEventArgs e)=>await Run(async()=>
    {
        if(_selected==null||HasEdits){StatusText.Text="Chọn cuộc họp và lưu chỉnh sửa trước khi xuất.";return;}
        if(_selected.SummaryNeedsReview&&MessageBox.Show(this,"Biên bản cần kiểm tra. Vẫn xuất bản dự thảo?","Xuất",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        var r=await Cmd("POST",$"/api/meetings/{_selected.Id}/export-save",new{format=ExportFormat.SelectedItem as string??"docx"});
        if(r.TryGetProperty("path",out var p))StatusText.Text="Đã xuất "+p.GetString();
    });
    private void PrintPdf(object sender,RoutedEventArgs e)
    {
        if(_selected==null||HasEdits){StatusText.Text="Lưu nội dung trước khi in.";return;}
        if(_selected.SummaryNeedsReview&&MessageBox.Show(this,"Biên bản cần kiểm tra. Vẫn in dự thảo?","In PDF",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        var dialog=new PrintDialog();
        if(dialog.ShowDialog()!=true)return;
        var doc=new FlowDocument { PagePadding=new Thickness(48),FontFamily=new FontFamily("Segoe UI"),FontSize=12,ColumnWidth=double.PositiveInfinity,PageWidth=dialog.PrintableAreaWidth,PageHeight=dialog.PrintableAreaHeight };
        doc.Blocks.Add(new Paragraph(new Run(_selected.Title)){FontSize=20,FontWeight=FontWeights.Bold});
        if(_selected.SummaryNeedsReview)doc.Blocks.Add(new Paragraph(new Run("DỰ THẢO – CẦN KIỂM TRA")));
        foreach(var line in (string.IsNullOrWhiteSpace(_selected.SummaryMarkdown)?_selected.FullTranscript:_selected.SummaryMarkdown).Split('\n'))doc.Blocks.Add(new Paragraph(new Run(line)){Margin=new Thickness(0,2,0,2)});
        dialog.PrintDocument(((IDocumentPaginatorSource)doc).DocumentPaginator,"MeetingAI – "+_selected.Title);
        StatusText.Text="Đã chuyển tài liệu đến máy in đã chọn.";
    }
    private void CopyCurrent(object sender,RoutedEventArgs e){var text=ContentTabs.SelectedIndex switch{1=>TranscriptText.Text,3=>ChatText.Text,4=>NotesText.Text,_=>SummaryText.Text};if(!string.IsNullOrEmpty(text))Clipboard.SetText(text);}
    private void PlayAudio(object sender,RoutedEventArgs e)
    {
        if(_recording.IsRecording){StatusText.Text="Dừng ghi âm trước khi nghe.";return;}
        if(_selected?.AudioFilePath is not string path||!File.Exists(path)){StatusText.Text="Không có file âm thanh.";return;}
        if(_playing!=path){_player.Open(new Uri(path));_playing=path;}
        _player.Play();
    }
    private void PlaybackRateChanged(object sender,SelectionChangedEventArgs e){if(RatePicker?.SelectedItem is double rate)_player.SpeedRatio=rate;}
    private void PauseAudio(object sender,RoutedEventArgs e)=>_player.Pause();
    private void StopAudio(object sender,RoutedEventArgs e)=>_player.Stop();
    private void PlaySegment(object sender,RoutedEventArgs e){if(Segments.SelectedItem is SegmentEntry seg){PlayAudio(sender,e);if(!_recording.IsRecording&&_playing!=null&&_playing==_selected?.AudioFilePath)_player.Position=TimeSpan.FromSeconds(seg.Segment.StartSeconds);}}
    private async void ReviewSegment(object sender,RoutedEventArgs e)
    {
        if(_selected==null||Segments.SelectedItem is not SegmentEntry seg||HasEdits||_command.HasNativeJobs)return;
        var d=new TextPrompt("Sửa đoạn thoại","Tên người nói",seg.Segment.Speaker??""){Owner=this};
        if(d.ShowDialog()!=true)return;
        bool reviewed=MessageBox.Show(this,"Anh đã nghe lại và xác minh đoạn này?","Xác nhận",MessageBoxButton.YesNo)==MessageBoxResult.Yes;
        await Run(async()=>{var r=await Cmd("POST",$"/api/meetings/{_selected.Id}/segment-review",new{index=seg.Index,speaker=d.Value,needsReview=!reviewed,expectedUpdatedAt=_selected.UpdatedAt});ShowMeeting(Read<MeetingRecord>(r.GetProperty("meeting")));});
    }
    private async void SendQuestion(object sender,RoutedEventArgs e)=>await Run(async()=>
    {
        if(_selected==null||HasEdits||_command.HasNativeJobs||_recording.IsRecording||string.IsNullOrWhiteSpace(Question.Text))return;
        var p=SummaryProvider.SelectedValue is LlmProviderType s?s:LlmProviderType.OfflineBuiltIn;
        if(p!=LlmProviderType.OfflineBuiltIn&&MessageBox.Show(this,"Gửi nội dung cuộc họp đến AI đã chọn?","Xác nhận",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        var r=await Cmd("POST",$"/api/meetings/{_selected.Id}/chat",new{question=Question.Text,provider=p});ShowMeeting(Read<MeetingRecord>(r.GetProperty("meeting")));Question.Clear();
    });
    private async void ClearChat(object sender,RoutedEventArgs e)=>await Run(async()=>{if(_selected!=null&&!HasEdits&&!_command.HasNativeJobs&&MessageBox.Show(this,"Xóa lịch sử hỏi đáp?","Xác nhận",MessageBoxButton.YesNo)==MessageBoxResult.Yes){var r=await Cmd("DELETE",$"/api/meetings/{_selected.Id}/chat");ShowMeeting(Read<MeetingRecord>(r.GetProperty("meeting")));}});
    private void OpenSettings(object sender,RoutedEventArgs e)
    {
        if(_busy||_historyPending||_command.HasNativeJobs||_recording.IsRecording||_recording.HasPendingSave){StatusText.Text="Dừng và lưu trước khi đổi cài đặt.";return;}
        var d=new SettingsWindow(_store,_whisper,_command,_root){Owner=this}; d.ShowDialog();LoadSettings();
    }
    private void ShowGuide(object sender,RoutedEventArgs e)
    {
        MessageBox.Show(this,"1. Cài đặt → chọn model Whisper Offline (Small khuyên dùng).\n2. Chọn Loa + Micro và kiểm tra âm thanh 20 giây.\n3. Ghi âm hoặc nhập file, dừng và lưu.\n4. Chọn STT, ngôn ngữ và AI tóm tắt độc lập.\n5. Nghe lại, sửa đoạn chưa chắc chắn, lưu biên bản, xuất Word/Excel hoặc in PDF.\n\nNative TEST lưu dữ liệu riêng tại:\n"+_root+"\n"+Program.BuildInfo,"Hướng dẫn · Native Portable",MessageBoxButton.OK,MessageBoxImage.Information);
        _store.Update(x=>x.QuickGuideCompleted=true);
    }
    private void ShowAssistant(object sender,RoutedEventArgs e)
    {
        var s=_store.GetSnapshot();var text=_recording.WarningMessage??_selected?.LastError??(_selected?.SummaryNeedsReview==true?"Biên bản cần nghe và kiểm tra lại.":(!File.Exists(s.LocalWhisperModelPath)?"Chưa chọn model Whisper Offline. Mở Cài đặt để tải/chọn model.":"Sẵn sàng. Kiểm tra âm thanh trước cuộc họp; dữ liệu offline giữ tại máy."));
        MessageBox.Show(this,text,"Trợ lý MeetingAI",MessageBoxButton.OK,MessageBoxImage.Information);
    }
    private async void OnClosing(object? sender,CancelEventArgs e)
    {
        if(_closingApproved)return;
        e.Cancel=true;
        if(_busy||_polling||_closeInProgress){StatusText.Text="Đang xử lý, thử đóng lại sau.";return;}
        if(!DiscardEdits())return;
        if(_command.HasNativeJobs&&MessageBox.Show(this,"Dừng tác vụ AI và giữ tiến độ đã lưu?","Thoát",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        _closeInProgress=true;_timer.Stop();_searchDelay.Stop();++_historyRevision;_historyScan?.Cancel();
        try
        {
            UpdateControls();
            if(!await Task.Run(()=>_command.DrainNativeJobsAsync(TimeSpan.FromSeconds(20))))
                throw new IOException("Tác vụ AI chưa kết thúc. Chờ dừng an toàn rồi thử đóng lại.");
            await Task.Run(()=>_command.FinalizeActiveRecordingIfAny());
            _player.Close();_closingApproved=true;Close();
        }
        catch(Exception ex){AppLogger.Error("Native close blocked",ex);MessageBox.Show(this,"Chưa lưu được bản ghi. "+ex.Message+"\nThử Dừng & lưu lại.","MeetingAI",MessageBoxButton.OK,MessageBoxImage.Warning);_closeInProgress=false;_timer.Start();UpdateControls();}
    }
    private void SummaryModeChanged(object sender,RoutedEventArgs e)
    {
        if(SummaryPreview==null||SummaryText==null)return;
        var edit=EditSummary.IsChecked==true;
        SummaryText.Visibility=edit?Visibility.Visible:Visibility.Collapsed;
        SummaryPreview.Visibility=edit?Visibility.Collapsed:Visibility.Visible;
        if(!edit)RenderSummary();
    }
    private void RenderSummary()
    {
        if(SummaryPreview==null||SummaryText==null)return;
        SummaryPreview.Document=MinutesDocument.Build(SummaryText.Text, (Brush)Resources["TextColor"]);
    }
    internal Task SmokeRefresh(string id)=>RefreshHistoryAsync(id);
#if MEETINGAI_NATIVE_CI
    internal double SmokePreviewHeight => SummaryPreview.ActualHeight;
    internal bool SmokeStudioVisible=>StudioView.IsVisible&&!MeetingView.IsVisible;
    internal bool SmokeMeetingVisible=>MeetingView.IsVisible&&!StudioView.IsVisible;
    internal bool SmokeRecordIdle=>StartButton.IsEnabled&&StartButton.IsVisible&&!_recording.IsRecording;
    internal void SmokeOpenStudio()=>OpenStudio(this,new RoutedEventArgs());
    internal void SmokeReturnMeeting()=>ReturnMeeting(this,new RoutedEventArgs());
    internal void SmokeSetEdit(bool value) => EditSummary.IsChecked=value;
    internal bool SmokeEditVisible => SummaryText.Visibility==Visibility.Visible;
    internal string SmokeSummary => SummaryText.Text;
    internal void SmokeFinish(){_timer.Stop();_player.Close();_closingApproved=true;Close();}
#endif
}

