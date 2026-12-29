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
            await File.WriteAllTextAsync(Path.Combine(dir, "capture-status.json"), JsonSerializer.Serialize(new { status="PASS", actualWebView2=true, syntheticFixture=true, guideScreenshots=9, checks="First launch · image · next/back · skip persisted · reopen · Offline summary · speaker edit · review flag · stale summary · DOCX · theme · optional live captions · proactive assistant · STT action · disable/re-enable settings · voluntary source check · compact desktop studio · 840x620 window · collapsible processing settings · text-only route · stale badge and reading space · long meeting title width · status badge nowrap · history stale updated immediately · pending notes preserved" }));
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
