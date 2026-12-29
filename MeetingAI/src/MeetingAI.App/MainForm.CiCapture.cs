#if MEETINGAI_CI_CAPTURE
using System.Text.Json;
using MeetingAI.Core.Services;
using Microsoft.Web.WebView2.Core;

namespace MeetingAI.App;

// Built only into the isolated CI capture executable. The shipping artifact
// is rebuilt without this symbol and cannot start this test harness.
public sealed partial class MainForm
{
    private bool _captureStarted;
    private async void StartGuideCaptureIfRequested()
    {
        var dir = Environment.GetEnvironmentVariable("MEETINGAI_CI_CAPTURE_DIR");
        if (_captureStarted || string.IsNullOrWhiteSpace(dir)) return;
        _captureStarted = true;
        Directory.CreateDirectory(dir);
        try
        {
            async Task<JsonElement> Eval(string expression)
            {
                var json = await _webView.CoreWebView2.ExecuteScriptAsync(expression);
                using var doc = JsonDocument.Parse(json);
                return doc.RootElement.Clone();
            }
            async Task Wait(string expression, string label)
            {
                for (var attempt = 0; attempt < 100; attempt++)
                {
                    if ((await Eval(expression)).ValueKind == JsonValueKind.True) return;
                    await Task.Delay(200);
                }
                throw new InvalidOperationException("UI smoke timed out: " + label);
            }
            async Task Capture(string filename)
            {
                await Wait("document.querySelectorAll('#toastContainer .toast').length===0", "toast settled");
                await Task.Delay(450);
                await using var stream = File.Create(Path.Combine(dir, filename + ".png"));
                await _webView.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
            }

            await Wait("!!sessionStorage.getItem('meetingai.session') && document.querySelector('#quickSttLanguage')?.value === 'auto' && document.querySelector('#quickTemplateSelect')?.options.length > 1", "bootstrap");
            await Wait("document.querySelector('#quickTipsDialog').open && document.querySelector('#quickTipsImage').complete && document.querySelector('#quickTipsImage').naturalWidth>0", "first-launch quick guide with real image");
            await Wait("getComputedStyle(document.querySelector('#quickTipsCounter')).whiteSpace==='nowrap' && getComputedStyle(document.querySelector('#quickTipsCounter')).flexShrink==='0'", "tip counter single-line layout");
            await Capture("09-first-launch");
            await Eval("document.querySelector('#quickTipsNext').click();true");
            await Wait("document.querySelector('#quickTipsCounter').textContent==='2 / 6' && document.querySelector('#quickTipsImage').naturalWidth>0", "tip next");
            await Eval("document.querySelector('#quickTipsBack').click();true");
            await Wait("document.querySelector('#quickTipsCounter').textContent==='1 / 6'", "tip back");
            await Eval("document.querySelector('#quickTipsSkip').click();true");
            await Wait("!document.querySelector('#quickTipsDialog').open", "tip skip");
            await Eval("window.__qaGuideReload=true;location.reload();true");
            await Wait("!window.__qaGuideReload && !!sessionStorage.getItem('meetingai.session') && document.querySelector('#quickTemplateSelect')?.options.length>1 && !document.querySelector('#quickTipsDialog').open", "tip completed after reload");
            await Eval("document.querySelector('#navHelpBtn').click();document.querySelector('#helpQuickTips').click();true");
            await Wait("document.querySelector('#quickTipsDialog').open", "reopen from guide");
            await Eval("document.querySelector('#quickTipsSkip').click();document.querySelector('#navStudioBtn').click();true");
            await Wait("!document.querySelector('#quickTipsDialog').open", "reopened guide close");
            await Wait("!document.querySelector('#audioCheckBtn').classList.contains('hidden') && document.querySelector('#audioCheckPanel').classList.contains('hidden') && document.querySelector('#outputDeviceSelect option').value===''", "voluntary audio check and explicit default route");
            await Wait("!document.querySelector('#liveCaptionCheckbox').checked && document.querySelector('#liveCaptionPanel').classList.contains('hidden')", "live captions default off");
            await Eval("document.querySelector('#liveCaptionCheckbox').click();true");
            await Wait("document.querySelector('#liveCaptionCheckbox').checked && document.querySelector('#liveCaptionPanel').classList.contains('hidden')", "live captions opt-in before recording");
            await Eval("document.querySelector('#liveCaptionCheckbox').click();true");
            await Wait("!document.querySelector('#assistantWidget').classList.contains('hidden') && document.querySelector('#assistantPanel').classList.contains('hidden')", "assistant collapsed");
            await Wait("!document.querySelector('#assistantBubble').classList.contains('hidden') && document.querySelector('#assistantBubbleTitle').textContent.includes('Whisper')", "proactive missing local model");
            await Capture("11-assistant-warning");
            await Eval("document.querySelector('#assistantBubbleAction').click();true");
            await Wait("!document.querySelector('#stabStt').classList.contains('hidden')", "assistant guidance opens STT");
            await Eval("document.querySelector('#navStudioBtn').click();true");
            await Capture("10-assistant-collapsed");
            await Eval("document.querySelector('#assistantLauncher').click();true");
            await Wait("!document.querySelector('#assistantPanel').classList.contains('hidden') && document.querySelector('#assistantHistory').innerText.includes('Whisper')", "assistant expanded history");
            await Capture("12-assistant-expanded");
            await Eval("document.querySelector('#assistantSettingsBtn').click();true");
            await Wait("!document.querySelector('#stabPrompt').classList.contains('hidden') && document.querySelector('#assistantEnabled').checked && !document.querySelector('#assistantVoice').checked", "assistant settings defaults");
            await Capture("13-assistant-settings");
            await Eval("document.querySelector('#assistantEnabled').click();true");
            await Wait("document.querySelector('#assistantWidget').classList.contains('hidden') && !document.querySelector('#assistantEnabled').disabled", "disable assistant persists");
            await Eval("document.querySelector('#assistantEnabled').click();true");
            await Wait("!document.querySelector('#assistantWidget').classList.contains('hidden') && !document.querySelector('#assistantEnabled').disabled", "enable assistant persists");
            await Eval("document.querySelector('#navStudioBtn').click();true");
            await Wait("(() => { const a=document.querySelector('#startRecBtn').getBoundingClientRect(), b=document.querySelector('#audioCheckBtn').getBoundingClientRect(), c=document.querySelector('#audioDropzone').getBoundingClientRect(), r=document.querySelector('#assistantLauncher').getBoundingClientRect(); return a.width>100 && b.width>100 && a.bottom<innerHeight && c.right<=innerWidth && r.bottom<=document.querySelector('.topbar').getBoundingClientRect().bottom+2 && getComputedStyle(document.querySelector('#searchMeetingsInput')).paddingLeft==='32px'; })()", "studio controls and assistant do not cover recorder");
            await Capture("01-studio");
            var originalSize = Size;
            Size = new System.Drawing.Size(840, 620);
            await Wait("innerWidth<980 && document.querySelector('.studio-grid').getBoundingClientRect().right<=innerWidth", "compact studio width");
            await Eval("document.querySelector('#startRecBtn').scrollIntoView({block:'nearest'});true");
            await Wait("(() => { const b=document.querySelector('#startRecBtn').getBoundingClientRect();return b.left>=0 && b.right<=innerWidth && b.bottom<=innerHeight; })()", "compact recorder reachable");
            await Capture("14-compact-studio");
            Size = originalSize;
            await Wait("innerWidth>=980", "restored studio width");
            await Eval("document.querySelector('#navSettingsBtn').click();document.querySelector('[data-stab=stt]').click();document.querySelector('#localWhisperSection').scrollIntoView({block:'nearest'});true");
            await Wait("!document.querySelector('#stabStt').classList.contains('hidden') && !document.querySelector('#localWhisperSection').classList.contains('hidden')", "Whisper settings");
            await Capture("02-whisper");
            await Eval("document.querySelector('#navStudioBtn').click();document.querySelector('#pasteTextBtn').click();document.querySelector('#pasteTitleInput').value='Họp công trường – dữ liệu kiểm thử';document.querySelector('#pasteTranscriptInput').value='[00:01] Minh: Cần kiểm tra bản vẽ trước ngày 30/12.\\n[00:10] Minh: Chưa thống nhất phương án A.\\n[00:20] Lan: Tôi sẽ gửi bản vẽ ngày mai.';document.querySelector('#confirmPasteOfflineBtn').click();true");
            await Wait("document.querySelector('#summaryRendered')?.innerText.includes('Chưa chỉ định') && document.querySelector('#summaryRendered')?.innerText.includes('PHAN VŨ')", "create text and offline minutes");
            await Wait("!document.querySelector('#quickConfigDetails').open && document.querySelector('#processingPlanInfo').textContent.includes('Dùng lời thoại hiện có') && !document.querySelector('#processingPlanInfo').textContent.includes('Chưa có model Whisper')", "compact settings and text-only route");
            await Eval("document.querySelector('#quickConfigDetails summary').click();true");
            await Wait("document.querySelector('#quickConfigDetails').open && document.querySelector('#quickTemplateSelect').getBoundingClientRect().width>100", "processing details accessible");
            await Capture("03-provider");
            await Eval("document.querySelector('#quickConfigDetails summary').click();true");
            await Wait("!document.querySelector('#quickConfigDetails').open && document.querySelector('#tabSummary').getBoundingClientRect().height>=240", "summary gets reading space");
            await Wait("(() => {const title=document.querySelector('#meetingTitleInput'), header=document.querySelector('.meeting-header');return innerWidth>1280 || title.getBoundingClientRect().width>=header.getBoundingClientRect().width*.9;})()", "meeting title full-width without squeezing");
            await Wait("getComputedStyle(document.querySelector('.meeting-item-meta .status-tag')).whiteSpace==='nowrap'", "sidebar status single line");
            await Capture("05-summary");
            await Eval("document.querySelector('[data-tab=transcript]').click();true");
            await Wait("document.querySelectorAll('.segment-row').length===3", "transcript segments");
            await Eval("document.querySelector('.segment-review-controls button').click();true");
            await Wait("document.querySelector('#speakerModal').open", "speaker dialog");
            await Capture("07-speaker-dialog");
            await Eval("document.querySelector('#speakerNameInput').value='Anh Minh';document.querySelector('#speakerForm').requestSubmit();true");
            await Wait("document.querySelector('.segment-review-controls .muted')?.textContent.includes('Anh Minh')", "speaker edit");
            await Eval("document.querySelector('#meetingNotesEditor').value='Ghi chú đang soạn, chưa lưu';document.querySelector('.segment-review-controls button:nth-of-type(2)').click();true");
            await Wait("document.querySelector('.segment-review-controls button:nth-of-type(2)')?.textContent==='Bỏ đánh dấu'", "review flag");
            await Wait("!document.querySelector('#summaryReviewBadge').classList.contains('hidden') && document.querySelector('#transcriptStats').getBoundingClientRect().width>20", "review badge and transcript count");
            await Wait("document.querySelector('.meeting-item.active .status-tag').textContent==='Cần cập nhật' && document.querySelector('#meetingNotesEditor').value==='Ghi chú đang soạn, chưa lưu'", "history warning and unsaved notes preserved");
            await Eval("document.querySelector('#meetingNotesEditor').value='';true");
            await Capture("04-transcript");
            await Eval("document.querySelector('[data-tab=summary]').click();document.querySelector('#exportMenuBtn').click();true");
            await Wait("!document.querySelector('#exportMenu').classList.contains('hidden')", "export menu");
            await Capture("06-export");
            await Eval("""
                (async()=>{try{
                    const token=sessionStorage.getItem('meetingai.session');
                    const opts={headers:{'X-MeetingAI-Session':token}};
                    const data=await fetch('/api/bootstrap',opts).then(r=>r.json());
                    const m=data.meetings.find(x=>x.title==='Họp công trường – dữ liệu kiểm thử');
                    const bytes=new Uint8Array(await fetch('/api/meetings/'+m.id+'/export?format=docx',opts).then(r=>r.arrayBuffer()));
                    window.__ciVerified=m.segments[0].speaker==='Anh Minh' && m.segments[0].needsReview && m.summaryNeedsReview && bytes.length>500 && bytes[0]===80 && bytes[1]===75;
                }catch{window.__ciVerified=false;}})();true
                """);
            await Wait("window.__ciVerified===true", "real API and DOCX package");
            await Eval("document.querySelector('#themeToggleBtn').click();true");
            await Wait("document.documentElement.dataset.theme==='light'", "light theme");
            await Capture("08-light-theme");
            // Exercise the production REST pipeline in the real desktop host, with
            // the actual self-contained worker executable and a synthetic WAV.
            var fixture = Environment.GetEnvironmentVariable("MEETINGAI_TEST_SPEECH_WAV")!;
            var model = Environment.GetEnvironmentVariable("MEETINGAI_TEST_WHISPER_MODEL")!;
            var corrupt = Path.Combine(Path.GetTempPath(), "meetingai-ci-invalid-model.bin");
            await File.WriteAllBytesAsync(corrupt, new byte[] { 1, 2, 3, 4 });
            using var client = new HttpClient { BaseAddress = new Uri((await Eval("location.origin")).GetString()!) };
            client.DefaultRequestHeaders.Add("X-MeetingAI-Session", (await Eval("sessionStorage.getItem('meetingai.session')")).GetString()!);
            var settings = System.Text.Json.Nodes.JsonNode.Parse(await client.GetStringAsync("/api/settings"))!;
            async Task SetModel(string path)
            {
                settings["localWhisperModelPath"] = path;
                settings["sttLanguage"] = "en";
                using var response = await client.PostAsync("/api/settings", new System.Net.Http.StringContent(settings.ToJsonString(), System.Text.Encoding.UTF8, "application/json"));
                response.EnsureSuccessStatusCode();
            }
            using var input = new ByteArrayContent(await File.ReadAllBytesAsync(fixture));
            input.Headers.Add("X-File-Name", "ci-worker-audio.wav");
            using var imported = await client.PostAsync("/api/meetings/import-upload", input);
            imported.EnsureSuccessStatusCode();
            using var record = JsonDocument.Parse(await imported.Content.ReadAsStringAsync());
            string meetingId = record.RootElement.GetProperty("meeting").GetProperty("id").GetString()!;
            string audioPath = record.RootElement.GetProperty("meeting").GetProperty("audioFilePath").GetString()!;
            byte[] originalAudio = await File.ReadAllBytesAsync(audioPath);
            async Task<JsonElement> Analyze()
            {
                using var response = await client.PostAsync($"/api/meetings/{meetingId}/pipeline",
                    new System.Net.Http.StringContent("""{"provider":"OfflineBuiltIn","sttProvider":"LocalWhisper","sttLanguage":"en"}""", System.Text.Encoding.UTF8, "application/json"));
                response.EnsureSuccessStatusCode();
                using var job = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                string id = job.RootElement.GetProperty("job").GetProperty("jobId").GetString()!;
                for (int i = 0; i < 180; i++)
                {
                    await Task.Delay(500);
                    using var result = JsonDocument.Parse(await client.GetStringAsync($"/api/jobs/{id}"));
                    var value = result.RootElement.GetProperty("job");
                    if (value.GetProperty("state").GetString() != "running") return value.Clone();
                }
                throw new InvalidOperationException("Worker analysis timed out");
            }
            await SetModel(corrupt);
            var failed = await Analyze();
            if (failed.GetProperty("state").GetString() != "failed" || !failed.GetProperty("message").GetString()!.Contains("Whisper dừng bất thường"))
                throw new InvalidOperationException("Invalid native model was not isolated: " + failed.ToString());
            await Task.Delay(750); // let the failed job release its meeting lock
            byte[] afterFailureAudio = await File.ReadAllBytesAsync(audioPath);
            if (!originalAudio.SequenceEqual(afterFailureAudio)) throw new InvalidOperationException("Recording changed after worker error.");
            await SetModel(model);
            var completed = await Analyze();
            if (completed.GetProperty("state").GetString() != "completed")
                throw new InvalidOperationException("Worker retry failed: " + completed.ToString());
            using var finalMeeting = JsonDocument.Parse(await client.GetStringAsync($"/api/meetings/{meetingId}"));
            byte[] afterRetryAudio = await File.ReadAllBytesAsync(audioPath);
            if (!finalMeeting.RootElement.GetProperty("fullTranscript").GetString()!.Contains("project", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(finalMeeting.RootElement.GetProperty("summaryMarkdown").GetString()) ||
                !originalAudio.SequenceEqual(afterRetryAudio))
                throw new InvalidOperationException("Worker retry transcript/summary/audio mismatch");
            if ((await Eval("document.body!=null")).ValueKind != JsonValueKind.True)
                throw new InvalidOperationException("UI no longer responsive after worker failure/retry.");
            File.Delete(corrupt);
            // Actual caption worker on a bounded synthetic window, with the same
            // executable used by the desktop host. Never uses microphone hardware.
            var captionWav = Path.Combine(Path.GetTempPath(), "meetingai-ci-caption.wav");
            var captionNormalized = Path.Combine(Path.GetTempPath(), "meetingai-ci-caption-16.wav");
            WavUtils.ConvertWavTo16kMono(fixture, captionNormalized);
            var header = WavUtils.ReadHeader(captionNormalized)!;
            var samples = new float[10 * 16000];
            using (var fs = File.OpenRead(captionNormalized))
            using (var br = new BinaryReader(fs))
            {
                fs.Position = header.DataOffset;
                for (int i = 0; i < Math.Min(samples.Length, header.DataLength / 2); i++)
                    samples[i] = br.ReadInt16() / 32768f;
            }
            WavUtils.Write16kMonoPcmWav(captionWav, samples);
            byte[] captionOriginal = await File.ReadAllBytesAsync(captionWav);
            using (var caption = new LiveCaptionService(new WhisperProcessRunner(Environment.ProcessPath!)))
            {
                var status = new MeetingAI.Core.Interfaces.RecordingStatusSnapshot { IsRecording = true, ElapsedSeconds = 10, ActiveFilePath = captionWav };
                if (!caption.Start(model, new MeetingAI.Core.Models.AppSettings { SttLanguage = "en" }, () => status))
                    throw new InvalidOperationException("Isolated caption did not start");
                for (int i = 0; i < 120 && caption.Snapshot.State is not ("ready" or "error"); i++) await Task.Delay(250);
                if (caption.Snapshot.State != "ready" || !caption.Snapshot.Text.Contains("project", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Isolated caption recognition failed: " + caption.Snapshot.Message);
                await caption.Stop();
                if (caption.Snapshot.State != "off" || !status.IsRecording)
                    throw new InvalidOperationException("Stopping caption affected recorder");
            }
            byte[] captionAfter = await File.ReadAllBytesAsync(captionWav);
            if (!captionOriginal.SequenceEqual(captionAfter)) throw new InvalidOperationException("Caption modified audio");
            bool timedOutWorker = false;
            try
            {
                await new WhisperProcessRunner(Environment.ProcessPath!, TimeSpan.FromMilliseconds(1))
                    .RunAsync(new WhisperChunkRequest(model, captionWav, "en", null, 2, LiveCaption: true), CancellationToken.None);
            }
            catch (TimeoutException) { timedOutWorker = true; }
            if (!timedOutWorker) throw new InvalidOperationException("Native worker timeout gate was not exercised");
            var timeoutAudio = await File.ReadAllBytesAsync(captionWav);
            if (!captionOriginal.SequenceEqual(timeoutAudio)) throw new InvalidOperationException("Timed-out worker modified audio");
            await File.WriteAllTextAsync(Path.Combine(dir, "worker-timeout-smoke.txt"), "PASS: real subprocess deadline, child termination path exercised, source unchanged and host responsive.");
            File.Delete(captionWav); File.Delete(captionNormalized);
            await File.WriteAllTextAsync(Path.Combine(dir, "caption-worker-smoke.txt"), "PASS: actual isolated live caption worker, synthetic speech, stop without affecting recording, original audio unchanged.");
            await File.WriteAllTextAsync(Path.Combine(dir, "worker-smoke.txt"), "PASS: real desktop host, synthetic audio, invalid native model isolated, retry successful, transcript+summary and original audio verified; UI responsive.");
            var stopFixture = Path.Combine(Path.GetTempPath(), "meetingai-ci-stop-" + Guid.NewGuid().ToString("N") + ".wav");
            try
            {
                await Task.Run(() => MeetingAI.App.Audio.WindowsAudioRecorder.VerifyStopBarrier(stopFixture));
                await Wait("document.querySelector('#navStudioBtn')!==null", "UI responsive after stalled recorder stop");
                await File.WriteAllTextAsync(Path.Combine(dir, "recorder-stop-smoke.txt"), "PASS: actual recorder Stop timeout retained writer and session, second recording rejected, retry finalized original WAV; embedded UI responsive.");
            }
            finally { File.Delete(stopFixture); }
            await File.WriteAllTextAsync(Path.Combine(dir, "capture-status.json"), JsonSerializer.Serialize(new { status="PASS", actualWebView2=true, syntheticFixture=true, guideScreenshots=9, checks="First launch · image · next/back · skip persisted · reopen · Offline summary · speaker edit · review flag · stale summary · DOCX · theme · optional live captions · proactive assistant · STT action · disable/re-enable settings · voluntary source check · compact desktop studio · 840x620 window · collapsible processing settings · text-only route · stale badge and reading space · long meeting title width · status badge nowrap · history stale updated immediately · pending notes preserved · isolated native worker failure and successful retry · isolated live caption worker" }));
        }
        catch (Exception ex)
        {
            AppLogger.Error("CI capture", ex);
            await File.WriteAllTextAsync(Path.Combine(dir, "capture-status.json"), JsonSerializer.Serialize(new { status="FAIL", error=ex.Message }));
            Environment.ExitCode = 1;
        }
        finally { RequestFullExit(); }
    }
}
#endif
