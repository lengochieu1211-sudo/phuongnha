using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MeetingAI.Core.Models;
using MeetingAI.Core.Services;

namespace MeetingAI.Native;
internal static class NativeSmoke
{
#if MEETINGAI_NATIVE_CI
    internal static string? EvidenceDirectory => Environment.GetEnvironmentVariable("MEETINGAI_NATIVE_CAPTURE_DIR");
    internal static bool Enabled => !string.IsNullOrWhiteSpace(EvidenceDirectory);
    private static void Check(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
    private static async Task Capture(FrameworkElement window,string path)
    {
        await window.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
        var bitmap=new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth),(int)Math.Ceiling(window.ActualHeight),96,96,PixelFormats.Pbgra32);
        bitmap.Render(window);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output=File.Create(path);encoder.Save(output);
    }
    internal static async Task RunAsync(MainWindow window,LocalWebApiServer api,MeetingRepository repo,SettingsStore settings,string root)
    {
        string dir=EvidenceDirectory!;
        Directory.CreateDirectory(dir);
        var checks=new List<string>();
        try
        {
            Check(api.Port==0,"Native allocated a TCP port");checks.Add("No TCP port; in-process commands");
            Check(window.SmokeNativeChrome(),"Native system title bar/minimize/maximize style missing");
            Check(WindowWorkArea.FitsMonitor(window),"Initial real window frame exceeds current monitor work area");
            foreach(double scale in new[]{1d,1.25,1.5,2d})
            {
                var work=new Rect(0,0,1366/scale,728/scale);var fit=WindowWorkArea.FitRect(work,1220,780);
                Check(work.Contains(fit)&&fit.Width<work.Width&&fit.Height<work.Height,"Scaled work area fit failed");
            }
            checks.Add("Initial real HWND frame fits monitor; 1366x728 at 100/125/150/200% bounds");
            Check(window.SmokeBuildLabel,"Sidebar/displayed version differs from compiled build");checks.Add("Sidebar shows actual compiled version");
            var table=MinutesDocument.Build("| Người phụ trách | Hạn |\n| --- | --- |\n| **Nam** | *Thứ Sáu* |",Brushes.Black,Brushes.DarkBlue,Brushes.AliceBlue);
            var rendered=table.Blocks.OfType<System.Windows.Documents.Table>().Single();
            Check(rendered.Columns.Count==2&&rendered.RowGroups[0].Rows.Count==2&&rendered.RowGroups[0].Rows[1].Cells.Count==2,"Markdown table did not render");
            checks.Add("Native renders Markdown table and inline emphasis instead of literal pipes");
            const string diagramFixture="## Sơ đồ minh họa (dữ liệu kiểm thử)\n```meeting-flow\nTiếp nhận hồ sơ → Kiểm tra kỹ thuật → Bàn giao\n```\nDẫn chứng: lời thoại kiểm thử.";
            var flowDoc=MinutesDocument.Build(diagramFixture,Brushes.Black,Brushes.DarkBlue,Brushes.AliceBlue);
            var flowTable=flowDoc.Blocks.OfType<System.Windows.Documents.Table>().Single();
            var flowRows=flowTable.RowGroups[0].Rows;
            Check(flowRows.Count==5&&flowRows[0].Cells[0].BorderThickness.Left>0&&flowRows[1].Cells[0].BorderThickness.Left==0,"Native meeting flow boxes/arrows missing");
            checks.Add("Native source-based flow renders 3 shaded nodes, 2 arrows and review caption");
            Check(window.SmokePlaybackRate(),"Segmented playback rate failed");
            checks.Add("Original four playback speed selectors change native player");
            var pasteOffline=new PasteMeetingWindow(window);Check(pasteOffline.SmokeSelect(true),"Offline paste action failed");
            var pasteDefault=new PasteMeetingWindow(window);Check(pasteDefault.SmokeSelect(false),"Default paste action failed");
            checks.Add("Paste dialog two original actions route explicitly");
            checks.Add("Win32 native title bar, system close, minimize, maximize and resize styles");
            window.WindowState=WindowState.Maximized;await window.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            Check(window.WindowState==WindowState.Maximized,"Maximize failed");
            window.WindowState=WindowState.Normal;await window.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            Check(WindowWorkArea.FitsMonitor(window),"Restored window title bar off-screen");
            Check(WindowWorkArea.NativeTitleBarDraggable(window),"Windows caption is not a draggable hit target");
            if(WindowWorkArea.CaptureFullFrame(window,Path.Combine(dir,"15-native-full-window-frame.png")))
                checks.Add("Actual full HWND frame capture includes system title bar");
            checks.Add("Real maximize and restore preserve visible and draggable title bar");
            await Capture(window,Path.Combine(dir,"01-native-home.png"));
            Check(window.SmokeStudioVisible&&window.SmokeRecordIdle,"Old-style studio must be default, ready; no auto-record");
            checks.Add("Separate recording room, explicit Record; no auto-record");
            Check(window.SmokeRestoredRecordingControls(),"Restored recording feature controls not wired");
            checks.Add("Original segmented mode, auto-process preference, audio-level display and import zone");
            Check(window.SmokeOnboardingMissingKey(),"Missing key onboarding or explicit offline switch failed");checks.Add("Original missing-cloud-key banner; Offline action switches both cloud STT and summary to local");
            Check(window.SmokeAudioCheckView(),"Audio source check phases missing");await Capture(window,Path.Combine(dir,"12-native-audio-check-synthetic.png"));window.SmokeResetAudioCheckView();
            checks.Add("Original two-step source check UI and always-visible top stop use synthetic signal status, no physical audio claim");
            window.SmokeLightTheme(true);await Capture(window,Path.Combine(dir,"13-native-light-theme.png"));window.SmokeLightTheme(false);
            var input=Environment.GetEnvironmentVariable("MEETINGAI_TEST_SPEECH_WAV")!;
            var model=Environment.GetEnvironmentVariable("MEETINGAI_TEST_WHISPER_MODEL")!;
            Check(File.Exists(input)&&File.Exists(model),"Synthetic fixture missing");
            string original=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(input)));
            settings.Update(s=>{s.LocalWhisperModelPath=model;s.SttLanguage="en";s.ActiveLlmProvider=LlmProviderType.OfflineBuiltIn;});
            var progressSamples=new List<WhisperWorkerProgress>();
            var progressRunner=new WhisperProcessRunner(Environment.ProcessPath!);
            // Worker contract requires PCM16 16k mono. Windows SpeechSynthesizer
            // emits a different WAV format; exercise production normalization
            // before repeating the synthetic PCM into a multi-window fixture.
            var normalized=Path.Combine(root,"ci-progress-normalized.wav");
            var longer=Path.Combine(root,"ci-progress-longer.wav");
            try
            {
                WavUtils.ConvertWavTo16kMono(input,normalized);
                var header=WavUtils.ReadHeader(normalized)??throw new InvalidDataException("Normalized CI input invalid");
                byte[] pcm=new byte[checked((int)header.DataLength)];
                using(var source=File.OpenRead(normalized)){source.Position=header.DataOffset;source.ReadExactly(pcm);}
                int samples=pcm.Length/2;var repeated=new float[checked(samples*12)];
                for(int i=0;i<repeated.Length;i++)repeated[i]=System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan((i%samples)*2,2))/32768f;
                WavUtils.Write16kMonoPcmWav(longer,repeated);
                Check(SttService.CanUseNativePcmDirectly(longer)&&WavUtils.GetDurationSeconds(longer)>40,"Progress test fixture not native PCM or too short");
                await progressRunner.RunAsync(new WhisperChunkRequest(model,longer,"en",null,2),CancellationToken.None,p=>progressSamples.Add(p));
                var cancelledMeeting=await api.ImportNativeAudioAsync(longer);
                var cancelledAudioHash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(cancelledMeeting.AudioFilePath!)));
                await window.SmokeRefresh(cancelledMeeting.Id);
                var cancelJob=await window.SmokeClickPipeline()??throw new InvalidOperationException("Cancel fixture failed to start");
                Check(cancelJob.State=="running","Cancel fixture was not running");
                Check(window.SmokeRunningRouteAndTheme(),"Running status must reflect actual offline route and preserve dark history background");
                await Capture(window,Path.Combine(dir,"07-native-running-cancel.png"));
                Check(window.SmokeGuideStopVisible(),"Opening guide hides running analysis Stop button");
                checks.Add("Running analysis Stop remains available from guide view");
                Check(await window.SmokeCancelRunningAnalysis(),"Visible Stop analysis button failed to cancel");
                Check(cancelledAudioHash==Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(cancelledMeeting.AudioFilePath!))),"Cancellation modified audio");
                Check(await window.SmokeAwaitAnalysisIdle(),"UI did not recover after cancelling");
                checks.Add("Real WPF Stop analysis button cancels running Whisper and keeps audio SHA");
            }
            finally {File.Delete(normalized);File.Delete(longer);}
            Check(progressSamples.Count>1&&progressSamples.Any(x=>x.Percent.HasValue),"No real native worker progress callback reached host");
            var percentages=progressSamples.Where(x=>x.Percent.HasValue).Select(x=>x.Percent!.Value).ToArray();
            Check(percentages.All(p=>p is >=0 and <=100)&&percentages.SequenceEqual(percentages.OrderBy(p=>p)),"Invalid or regressing worker progress");
            Check(percentages.Any(p=>p>0&&p<100),"No intermediate progress delivered for multi-window recognition");
            checks.Add("Real isolated worker intermediate progress callback and elapsed time reach host");
            Check(window.SmokeResolvedNotice(),"Stale assistant notice after model selected");
            checks.Add("Assistant clears stale missing-model notice on resolution");
            var dropped=await api.ImportNativeAudioAsync(input);
            Check(dropped.AudioFilePath!=input&&File.Exists(dropped.AudioFilePath),"Native dropped file not copied");
            Check(original==Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(dropped.AudioFilePath!))),"Dropped file changed");
            checks.Add("Native drag/drop import uses validated copy; original SHA unchanged");
            var r=await Task.Run(()=>api.InvokeNativeAsync("POST","/api/dialogs/pick-audio"));
            var meeting=MainWindow.Read<MeetingRecord>(r.GetProperty("meeting"));
            Check(meeting.AudioFilePath!=input&&File.Exists(meeting.AudioFilePath),"Native import failed");checks.Add("Native audio import; owned copy");
            await window.SmokeRefresh(meeting.Id);
            Check(window.SmokeMeetingVisible,"Import should open meeting detail");
            Check(window.SmokeExportMenu(),"Empty meeting export menu does not expose safe scope/empty actions");
            Check(await window.SmokeGeminiDirectMissingKey(),"Gemini direct visible button must block with no saved key, no network");checks.Add("Gemini nhanh native button blocks safely before consent when key missing");
            window.SmokeOpenStudio();
            await Capture(window,Path.Combine(dir,"02-native-recording.png"));
            Check(window.SmokeStudioVisible&&window.SmokeRecordIdle,"Studio navigation lost recorder readiness");
            window.SmokeReturnMeeting();
            Check(window.SmokeMeetingVisible,"Return to selected meeting failed");
            checks.Add("Studio / selected meeting navigation preserves imported record");
            settings.Update(s=>s.LocalWhisperModelPath=Path.Combine(root,"missing-model.bin"));
            Check(await window.SmokeClickPipeline()==null&&window.SmokeAnalysisMessage.Contains("Không tìm thấy model Whisper"),"Missing model: analysis button failed silently");
            Check(!api.HasNativeJobs,"Missing model started a job");
            settings.Update(s=>{s.LocalWhisperModelPath=model;s.DefaultTemplateId="phanvu";});
            checks.Add("Real analysis button explains missing model, does not start job");
            var job=await window.SmokeClickPipeline()??throw new InvalidOperationException("Real WPF analysis click did not start a job: "+window.SmokeAnalysisMessage);
            checks.Add("Real WPF analysis click starts local worker pipeline");
            var same=await Task.Run(()=>api.InvokeNativeAsync("GET",$"/api/meetings/{meeting.Id}/active-job"));
            if(same.GetProperty("active").GetBoolean())Check(MainWindow.Read<JobStatus>(same.GetProperty("job")).JobId==job.JobId,"Wrong active job");
            var timer=Stopwatch.StartNew();
            while(job.State=="running"&&timer.Elapsed<TimeSpan.FromMinutes(4))
            {
                await Task.Delay(500);
                job=MainWindow.Read<JobStatus>((await Task.Run(()=>api.InvokeNativeAsync("GET",$"/api/jobs/{job.JobId}"))).GetProperty("job"));
            }
            Check(job.State=="completed","Native worker pipeline: "+job.Error+" "+job.Message);
            var done=repo.GetById(meeting.Id)!;
            Check(!string.IsNullOrWhiteSpace(done.FullTranscript)&&!string.IsNullOrWhiteSpace(done.SummaryMarkdown),"Native pipeline missing output");
            Check(original==Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(input))),"Source modified");
            Check(original==Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(done.AudioFilePath!))),"Owned audio modified");
            checks.Add("Isolated real Whisper worker + offline summary; source SHA unchanged");
            Check(await window.SmokeAwaitAnalysisIdle(),"Analysis controls or prior model warning stayed stale after completion");
            checks.Add("Completed UI clears busy button and prior missing-model status");
            await window.SmokeRefresh(done.Id);
            await Capture(window,Path.Combine(dir,"03-native-summary.png"));
            // Synthetic fixture, not AI output or user audio. Restore exact real-smoke summary.
            repo.Update(done.Id,m=>m.SummaryMarkdown=diagramFixture);
            await window.SmokeRefresh(done.Id);
            await Capture(window,Path.Combine(dir,"16-native-diagram-fixture.png"));
            File.WriteAllBytes(Path.Combine(dir,"CI diagram fixture.docx"),OfficeExportService.Export(repo.GetById(done.Id)!,"docx",false,false).Bytes);
            repo.Update(done.Id,m=>m.SummaryMarkdown=done.SummaryMarkdown);
            await window.SmokeRefresh(done.Id);
            Check(window.SmokePreviewHeight>=120,"Summary reading area is too small: "+window.SmokePreviewHeight);
            window.SmokeSetEdit(true);
            Check(window.SmokeEditVisible&&window.SmokeSummary==done.SummaryMarkdown,"Summary editor changed original Markdown");
            window.SmokeSetEdit(false);
            window.Width=850;window.Height=600;
            await Capture(window,Path.Combine(dir,"05-native-compact.png"));
            Check(window.SmokePreviewHeight>=65,"Compact summary reading area unavailable: "+window.SmokePreviewHeight);
            checks.Add("Native preview/edit preserves Markdown; 850 × 600 layout");
            repo.Update(done.Id,m=>{m.SummaryNeedsReview=true;m.LastError="CI lỗi Gemini";});
            await window.SmokeRefresh(done.Id);
            Check(window.SmokeReviewAndErrorVisible(),"Draft review button or persisted API error hidden");
            await Capture(window,Path.Combine(dir,"10-native-review.png"));
            checks.Add("Compact draft review button and persisted API error visible together");
            repo.Update(done.Id,m=>{m.SummaryNeedsReview=false;m.LastError=null;});
            await window.SmokeRefresh(done.Id);
            window.Width=1220;window.Height=780;
            Check(window.SmokeTranscriptTimeline(),"Timeline or editable transcript mode missing");
            await Capture(window,Path.Combine(dir,"08-native-transcript.png"));
            var originalReview=repo.GetById(done.Id)!.SummaryNeedsReview;
            Check(await window.SmokeSegmentFlag(),"Per-segment flag failed or changed speaker evidence");
            // Restore synthetic fixture's flag and review state after exercising the real mutation.
            Check(await window.SmokeSegmentFlag(),"Second per-segment flag toggle failed");
            repo.Update(done.Id,m=>m.SummaryNeedsReview=originalReview);await window.SmokeRefresh(done.Id);
            checks.Add("Original per-row needs-review action preserves speaker and inferred label");
            checks.Add("Transcript timeline and explicit edit mode in same tab");
            Check(await window.SmokeTitleSave("CI cuộc họp kiểm thử"),"Inline title was not saved");
            Check(repo.GetById(done.Id)?.Title=="CI cuộc họp kiểm thử","Inline title persistence mismatch");
            checks.Add("Inline title saved without rewriting transcript");
            Check(await window.SmokeDraftSave(),"Summary edit did not preserve explicit draft review");checks.Add("Save edited summary as draft without implicit review confirmation");
            Check(await window.SmokeGlobalSaveAndIsolation(dropped.Id),"Global Save or cross-meeting context isolation failed");
            checks.Add("Dirty note on Hoi dap tab: global Save, safe disabled controls, clears search/question when switching meeting");
            Check(window.SmokeAssistant(),"Assistant popover did not open and close");
            checks.Add("Non-modal assistant popover");
            var assistantPanel=window.SmokeOpenAssistantPanel();
            await Capture(assistantPanel,Path.Combine(dir,"11-native-assistant-expanded.png"));
            window.SmokeCloseAssistantPanel();
            checks.Add("Original-style assistant robot, expanded status/history rendered");
            Check(window.SmokeDesktopExtras(),"Desktop voice guard/tray restoration failed");
            checks.Add("Voice guard prevents recording/pending/busy speech; tray restore or safe visible fallback");
            var guide=window.SmokeOpenGuide();
            Check(window.SmokeAuxVisible(false)&&guide.SectionCount==8,"Original in-page guide sections missing");
            await Capture(window,Path.Combine(dir,"09-native-guide.png"));window.SmokeDiscardAux();
            checks.Add("Eight original guide sections in main window, actual WPF screenshots");
            foreach(var fmt in new[]{"docx","xlsx","srt","md"})
            {
                var output=await Task.Run(()=>api.InvokeNativeAsync("POST",$"/api/meetings/{done.Id}/export-save",new{format=fmt}));
                string path=output.GetProperty("path").GetString()!;
                Check(new FileInfo(path).Length>0,"Export empty: "+fmt);
                if(fmt is "docx" or "xlsx"){using var zip=System.IO.Compression.ZipFile.OpenRead(path);Check(zip.Entries.Count>2,"Invalid Office export");}
            }
            checks.Add("Native export-save Word, Excel, SRT, Markdown");
            Check(window.SmokeExportMenu(),"Completed meeting native export menu scope/row counts incorrect");
            checks.Add("Native Word/PDF scope choices and Excel row availability on empty/completed records");
            // Real native entry point: simulate an interrupted summary after a durable STT commit.
            // The retry must work even without an installed STT model.
            repo.Update(done.Id,m=>{m.PipelineSummaryPending=true;m.Status=MeetingStatus.Error;m.LastError="Kiểm thử: lập biên bản bị gián đoạn. Lời thoại đã lưu.";});
            await window.SmokeRefresh(done.Id);
            settings.Update(s=>s.LocalWhisperModelPath=Path.Combine(root,"missing-model.bin"));
            Check(window.SmokeResumeSummaryVisible(),"Resume summary button not available");
            await Capture(window,Path.Combine(dir,"17-native-resume-summary.png"));
            var retryJob=await window.SmokeClickPipeline()??throw new InvalidOperationException("Resume button blocked by absent STT model: "+window.SmokeAnalysisMessage);
            var retryTimer=Stopwatch.StartNew();
            while(retryJob.State=="running"&&retryTimer.Elapsed<TimeSpan.FromSeconds(30)){
                await Task.Delay(150);retryJob=MainWindow.Read<JobStatus>((await api.InvokeNativeAsync("GET",$"/api/jobs/{retryJob.JobId}")).GetProperty("job"));
            }
            Check(retryJob.State=="completed"&&retryJob.Type=="summarize"&&repo.GetById(done.Id)?.PipelineSummaryPending==false&&repo.GetById(done.Id)?.FullTranscript==done.FullTranscript,"Retry reran STT or lost committed transcript");
            Check(await window.SmokeAwaitAnalysisIdle(),"Resume summary remained busy");
            settings.Update(s=>s.LocalWhisperModelPath=model);
            checks.Add("Real native resume button completes summary without STT model or repeated recognition");
            var text=await api.InvokeNativeAsync("POST","/api/meetings/create-text",new{title="Cuộc họp mẫu",transcript="Chúng ta thống nhất hoàn thành công việc vào thứ Sáu.\nAnh Nam gửi báo cáo ngày mai."});
            var tm=MainWindow.Read<MeetingRecord>(text.GetProperty("meeting"));
            await api.InvokeNativeAsync("PUT",$"/api/meetings/{tm.Id}",new{notes="Kiểm tra bản nháp",expectedFullTranscript=tm.FullTranscript});
            Check(repo.GetById(tm.Id)?.Notes=="Kiểm tra bản nháp","Native text edit failed");checks.Add("Paste transcript and persist notes");
            await window.SmokeRefresh(tm.Id);
            var textJob=await window.SmokeClickPipeline()??throw new InvalidOperationException("Text-only analysis did not start: "+window.SmokeAnalysisMessage);
            var textTimer=Stopwatch.StartNew();
            while(textJob.State=="running"&&textTimer.Elapsed<TimeSpan.FromSeconds(30)){
                await Task.Delay(150);textJob=MainWindow.Read<JobStatus>((await api.InvokeNativeAsync("GET",$"/api/jobs/{textJob.JobId}")).GetProperty("job"));
            }
            Check(textJob.State=="completed"&&textJob.Type=="summarize"&&!string.IsNullOrWhiteSpace(repo.GetById(tm.Id)?.SummaryMarkdown),"Text-only analysis failed: "+textJob.Error);
            checks.Add("Text-only multiline transcript uses real analysis button without STT");
            Check(await window.SmokeAwaitAnalysisIdle(),"Text analysis controls stayed busy after completion");
            await window.SmokeRefresh(tm.Id);
            await Capture(window,Path.Combine(dir,"04-native-text.png"));
            Check(await window.SmokeChatBubbles(),"Original chat bubble/real offline question failed");await Capture(window,Path.Combine(dir,"14-native-chat.png"));checks.Add("Actual Offline chat saved and rendered as Markdown table in separate role bubbles");
            var pasteJob=await window.SmokePasteAndSummarize("CI Paste direct","Đội thi công gửi báo cáo vào ngày mai.",true)??throw new InvalidOperationException("Paste did not start offline summary");
            var pasteClock=Stopwatch.StartNew();
            while(pasteJob.State=="running"&&pasteClock.Elapsed<TimeSpan.FromSeconds(30)){
                await Task.Delay(150);pasteJob=MainWindow.Read<JobStatus>((await api.InvokeNativeAsync("GET",$"/api/jobs/{pasteJob.JobId}")).GetProperty("job"));
            }
            Check(pasteJob.State=="completed"&&pasteJob.Type=="summarize"&&!string.IsNullOrWhiteSpace(repo.GetById(pasteJob.MeetingId)?.SummaryMarkdown),"Paste automatic summary failed");
            Check(await window.SmokeAwaitAnalysisIdle(),"Paste analysis controls stayed busy");
            checks.Add("Paste and process action creates meeting and summarizes without STT");
            // Exercise the real settings window, draft/close vs explicit save.
            var manager=new LocalWhisperManager(root);
            var initialPath=settings.GetSnapshot().LocalWhisperModelPath;
            var settingsDialog=window.SmokeOpenSettings();
            Check(window.SmokeAuxVisible(true),"Settings not embedded in main window");
            await Capture(window,Path.Combine(dir,"07-native-ai-settings.png"));
            settingsDialog.SmokeSttTab();
            Check(settingsDialog.SmokeSpeechVisibility(),"STT field visibility differs from provider");
            Check(settingsDialog.SmokeCatalogAndKeyVisibility(),"Model catalog or API key reveal/hide missing");checks.Add("Model catalog rows and API key reveal/hide are local draft only");
            checks.Add("Provider cards and conditional offline/custom STT fields");
            await Capture(window,Path.Combine(dir,"06-native-settings.png"));
            settingsDialog.SmokeDraftModel("");
            Check(settings.GetSnapshot().LocalWhisperModelPath==initialPath,"Draft mutated stored model");
            window.SmokeDiscardAux();
            Check(settings.GetSnapshot().LocalWhisperModelPath==initialPath,"Close changed model without Save");
            var settingsDialog2=window.SmokeOpenSettings();
            Check(window.SmokeAuxVisible(true),"Settings did not reopen inline");settingsDialog2.SmokeDesktopSettings();settingsDialog2.SmokeSummarySettings();settingsDialog2.SmokeDraftModel("");
            await settingsDialog2.SmokeSave();
            Check(settings.GetSnapshot().SummaryLanguage=="en"&&Math.Abs(settings.GetSnapshot().Temperature-.35)<.001&&settings.GetSnapshot().SttInitialPrompt.Contains("xương phụ"),"Summary settings/glossary lost");
            checks.Add("Language, temperature and glossary save");
            Check(!settings.GetSnapshot().AssistantVoiceEnabled&&!settings.GetSnapshot().MinimizeToTray,"Desktop preferences failed");
            checks.Add("Voice and tray settings persist explicitly");
            Check(string.IsNullOrEmpty(settings.GetSnapshot().LocalWhisperModelPath),"Explicit clearing model did not save");
            settingsDialog2.SmokeDraftModel(model);
            await settingsDialog2.SmokeSave();
            Check(settings.GetSnapshot().LocalWhisperModelPath==model,"Saved model mismatch");
            window.SmokeDiscardAux();
            checks.Add("Native inline Settings theme, draft/close preserves selected model, explicit save persists");
            File.WriteAllText(Path.Combine(dir,"native-smoke.json"),JsonSerializer.Serialize(new{status="PASS",checks,source=Program.BuildInfo,elapsedSeconds=timer.Elapsed.TotalSeconds,port=api.Port}));
            Environment.ExitCode=0;
        }
        catch(Exception ex){File.WriteAllText(Path.Combine(dir,"native-smoke.json"),JsonSerializer.Serialize(new{status="FAIL",error=ex.ToString(),checks}));Environment.ExitCode=1;}
        window.SmokeFinish();
    }
#else
    internal static bool Enabled=>false;
    internal static Task RunAsync(MainWindow w,LocalWebApiServer a,MeetingRepository r,SettingsStore s,string root)=>Task.CompletedTask;
#endif
}

