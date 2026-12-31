using System.Net;
using System.Text;
using MeetingAI.Core.Interfaces;
using MeetingAI.Core.Models;
using MeetingAI.Core.Services;
using Xunit;

namespace MeetingAI.Core.Tests;

public sealed class WavSttAndServerTests : IDisposable
{
    private readonly string _tempRoot;

    public WavSttAndServerTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "MeetingAI_Tests_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, recursive: true); } catch { }
    }

    private sealed class StubHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _fn;
        public StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> fn) => _fn = fn;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(_fn(request));
    }

    private sealed class BlockingHttpHandler : HttpMessageHandler
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("Impossible");
        }
    }

    private sealed class DelayedChatHandler : HttpMessageHandler
    {
        public int Calls;
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            Entered.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"choices":[{"message":{"content":"Late answer"}}]}""") };
        }
    }

    [Theory]
    [InlineData("clear", 409)]
    [InlineData("edit", 409)]
    [InlineData("delete", 404)]
    public async Task LateChatResponse_CannotRestoreClearedHistoryOrAnswerChangedMeeting(string change, int expectedStatus)
    {
        var store = new SettingsStore(_tempRoot);
        store.Update(s => s.GetProviderConfig(LlmProviderType.OpenAI).ApiKey = "sk-test");
        var repo = new MeetingRepository(_tempRoot);
        var m = repo.Save(new MeetingRecord { FullTranscript = "Original text", ChatHistory = new() { new() { Content = "Old chat" } } });
        using var recorder = new DummyRecorder();
        using var handler = new DelayedChatHandler();
        using var http = new HttpClient(handler);
        using var server = new LocalWebApiServer(store, repo, recorder, new LlmService(http), new SttService(), new LocalWhisperManager(_tempRoot), _ => null);
        server.Start();
        using var client = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        client.DefaultRequestHeaders.Add("X-MeetingAI-Session", new Uri(server.LaunchUrl).Fragment.Split('=')[1]);
        var url = $"/api/meetings/{m.Id}";
        var pending = client.PostAsync(url + "/chat", new StringContent("""{"question":"Test","provider":"OpenAI"}""", Encoding.UTF8, "application/json"));
        await handler.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            if (change == "clear") (await client.DeleteAsync(url + "/chat")).EnsureSuccessStatusCode();
            else if (change == "edit") (await client.PutAsync(url, new StringContent("""{"fullTranscript":"New text"}""", Encoding.UTF8, "application/json"))).EnsureSuccessStatusCode();
            else (await client.DeleteAsync(url)).EnsureSuccessStatusCode();
        }
        finally { handler.Release.TrySetResult(); }
        using var result = await pending.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal((HttpStatusCode)expectedStatus, result.StatusCode);
        var actual = repo.GetById(m.Id);
        if (change == "delete") Assert.Null(actual);
        else if (change == "clear") Assert.Empty(actual!.ChatHistory);
        else { Assert.Equal("New text", actual!.FullTranscript); Assert.Single(actual.ChatHistory); }
    }

    [Fact]
    public async Task AiJobs_QueueAcrossMeetingsAndCancelWaitingJobWithoutProviderCall()
    {
        var store = new SettingsStore(_tempRoot);
        store.Update(s => s.GetProviderConfig(LlmProviderType.OpenAI).ApiKey = "synthetic-test");
        var repo = new MeetingRepository(_tempRoot);
        var a = repo.Save(new MeetingRecord { FullTranscript = "Meeting A" });
        var b = repo.Save(new MeetingRecord { FullTranscript = "Meeting B", SummaryMarkdown = "Old B", Status = MeetingStatus.Completed });
        using var recorder = new DummyRecorder();
        using var handler = new DelayedChatHandler();
        using var http = new HttpClient(handler);
        using var server = new LocalWebApiServer(store, repo, recorder, new LlmService(http), new SttService(), new LocalWhisperManager(_tempRoot), _ => null);
        server.Start();
        using var client = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        client.DefaultRequestHeaders.Add("X-MeetingAI-Session", new Uri(server.LaunchUrl).Fragment.Split('=')[1]);
        async Task<string> Start(string meetingId)
        {
            using var r = await client.PostAsync($"/api/meetings/{meetingId}/summarize", new StringContent("""{"provider":"OpenAI"}""", Encoding.UTF8, "application/json"));
            r.EnsureSuccessStatusCode();
            using var json = System.Text.Json.JsonDocument.Parse(await r.Content.ReadAsStringAsync());
            return json.RootElement.GetProperty("job").GetProperty("jobId").GetString()!;
        }
        async Task<string> WaitJob(string id)
        {
            for (int i = 0; i < 100; i++)
            {
                using var json = System.Text.Json.JsonDocument.Parse(await client.GetStringAsync($"/api/jobs/{id}"));
                var state = json.RootElement.GetProperty("job").GetProperty("state").GetString()!;
                if (state != "running") return state;
                await Task.Delay(40);
            }
            throw new TimeoutException("Job did not finish");
        }
        var jobA = await Start(a.Id);
        await handler.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            var jobB = await Start(b.Id);
            await Task.Delay(150);
            Assert.Equal(1, Volatile.Read(ref handler.Calls));
            (await client.PostAsync($"/api/jobs/{jobB}/cancel", null)).EnsureSuccessStatusCode();
            Assert.Equal("cancelled", await WaitJob(jobB));
            Assert.Equal("Old B", repo.GetById(b.Id)!.SummaryMarkdown);
            Assert.Equal(1, Volatile.Read(ref handler.Calls));
        }
        finally { handler.Release.TrySetResult(); }
        Assert.Equal("completed", await WaitJob(jobA));
        Assert.Equal(1, Volatile.Read(ref handler.Calls));
    }

    [Fact]
    public void QuietSpeechGain_BoostsTemporaryInputWithoutChangingOriginalOrTiming()
    {
        var source = Path.Combine(_tempRoot, "quiet.wav");
        var target = Path.Combine(_tempRoot, "boost.wav");
        // Short speech-like pulses separated by near-silence, representative
        // amplitude only. No user recording is used in public CI.
        var samples = Enumerable.Range(0, 16000 * 3).Select(i =>
            i % 16000 < 2000 ? 0.075f * MathF.Sin(i * .13f) : 0f).ToArray();
        WavUtils.Write16kMonoPcmWav(source, samples);
        byte[] original = File.ReadAllBytes(source);
        var output = WavUtils.PrepareQuietSpeechChunk(source, target, out var quality);
        Assert.Equal(target, output);
        Assert.InRange(quality.Gain, 1.05, 8);
        var boosted = WavUtils.MeasureSpeechGain(target);
        Assert.True(boosted.Rms > quality.Rms * 1.04);
        Assert.InRange(boosted.Peak, 0.01, 0.71);
        Assert.Equal(WavUtils.GetDurationSeconds(source), WavUtils.GetDurationSeconds(target));
        Assert.Equal(original, File.ReadAllBytes(source));

        var silence = Path.Combine(_tempRoot, "silence.wav");
        WavUtils.Write16kMonoPcmWav(silence, new float[16000]);
        Assert.Equal(silence, WavUtils.PrepareQuietSpeechChunk(silence, Path.Combine(_tempRoot, "never.wav"), out var silent));
        Assert.Equal(1d, silent.Gain);
        using var cts = new CancellationTokenSource(); cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => WavUtils.PrepareQuietSpeechChunk(source, Path.Combine(_tempRoot, "cancel.wav"), out _, cts.Token));
        Assert.Equal(original, File.ReadAllBytes(source));
        Assert.False(File.Exists(Path.Combine(_tempRoot, "cancel.wav")));
    }

    [Fact]
    public void InterruptedAiStatus_RecoversWithoutDeletingAudioTranscriptOrCheckpoint()
    {
        var repo = new MeetingRepository(_tempRoot);
        var source = repo.CreateRecordingFilePath();
        WavUtils.Write16kMonoPcmWav(source, new float[16000]);
        var rec = repo.Save(new MeetingRecord { AudioFilePath = source, Status = MeetingStatus.Transcribing, FullTranscript = "Prior transcript", SummaryMarkdown = "Prior minutes" });
        var checkpoint = repo.GetSpeechCheckpointPath(rec.Id);
        File.WriteAllText(checkpoint, "checkpoint");
        var other = repo.Save(new MeetingRecord { Status = MeetingStatus.Completed, SummaryMarkdown = "Finished" });
        Assert.Equal(1, repo.RecoverInterruptedAiJobs());
        var restored = repo.GetById(rec.Id)!;
        Assert.Equal(MeetingStatus.Transcribed, restored.Status);
        Assert.Equal("Prior transcript", restored.FullTranscript);
        Assert.Equal("Prior minutes", restored.SummaryMarkdown);
        Assert.True(restored.SummaryNeedsReview);
        Assert.Contains("gián đoạn", restored.LastError);
        Assert.Equal("checkpoint", File.ReadAllText(checkpoint));
        Assert.True(File.Exists(source));
        Assert.Equal(MeetingStatus.Completed, repo.GetById(other.Id)!.Status);
        Assert.Equal(0, repo.RecoverInterruptedAiJobs());
    }

    [Fact]
    public async Task NativeDispatcher_NoHttpPort_RoutesAndPreservesRecording()
    {
        var store=new SettingsStore(_tempRoot,true);
        var repo=new MeetingRepository(_tempRoot,true);
        using var recorder=new DummyRecorder{SimulateCapture=true};
        using var native=new LocalWebApiServer(store,repo,recorder,new LlmService(),new SttService(),new LocalWhisperManager(_tempRoot),_=>null,inProcessOnly:true);
        Assert.Equal(0,native.Port);
        Assert.Throws<InvalidOperationException>(()=>native.Start());
        await native.InvokeNativeAsync("POST","/api/recorder/start",new{isAudioCheck=true,mode="Both"});
        var stopped=await native.InvokeNativeAsync("POST","/api/recorder/stop");
        Assert.True(stopped.GetProperty("ok").GetBoolean());
        var record=Assert.Single(repo.ListAll());Assert.True(File.Exists(record.AudioFilePath));
        var text=await native.InvokeNativeAsync("POST","/api/meetings/create-text",new{title="Test",transcript="We agreed to finish on Friday."});
        var id=text.GetProperty("meeting").GetProperty("id").GetString();
        await native.InvokeNativeAsync("PUT",$"/api/meetings/{id}",new{notes="Local"});
        Assert.Equal("Local",repo.GetById(id!)!.Notes);
        await Assert.ThrowsAsync<ArgumentException>(()=>native.InvokeNativeAsync("GET",$"/api/meetings/{record.Id}/audio"));
        using var web=new LocalWebApiServer(store,repo,recorder,new LlmService(),new SttService(),new LocalWhisperManager(_tempRoot),_=>null);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>web.InvokeNativeAsync("GET","/api/settings"));
    }

    [Fact]
    public async Task NativeDrainCancelsAllJobsAndPreservesOldSummary()
    {
        var store=new SettingsStore(_tempRoot,true);
        store.Update(s=>s.GetProviderConfig(LlmProviderType.OpenAI).ApiKey="synthetic-test");
        var repo=new MeetingRepository(_tempRoot,true);
        var a=repo.Save(new MeetingRecord{FullTranscript="Meeting A",SummaryMarkdown="Old A",Status=MeetingStatus.Completed});
        var b=repo.Save(new MeetingRecord{FullTranscript="Meeting B",SummaryMarkdown="Old B",Status=MeetingStatus.Completed});
        using var recorder=new DummyRecorder();
        using var handler=new BlockingHttpHandler();
        using var http=new HttpClient(handler);
        using var native=new LocalWebApiServer(store,repo,recorder,new LlmService(http),new SttService(),new LocalWhisperManager(_tempRoot),_=>null,inProcessOnly:true);
        async Task<string> Start(string id)
        {
            var r=await native.InvokeNativeAsync("POST",$"/api/meetings/{id}/summarize",new{provider="OpenAI"});
            return r.GetProperty("job").GetProperty("jobId").GetString()!;
        }
        var ja=await Start(a.Id);
        await handler.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var jb=await Start(b.Id);
        Assert.True(native.HasNativeJobs);
        var lean=native.GetNativeJobStatus(ja)!;
        Assert.Equal("running",lean.State);
        lean.State="fake";
        Assert.Equal("running",native.GetNativeJobStatus(ja)!.State);
        Assert.True(await native.DrainNativeJobsAsync(TimeSpan.FromSeconds(10)));
        Assert.False(native.HasNativeJobs);
        Assert.Equal("cancelled",native.GetNativeJobStatus(ja)!.State);
        Assert.Equal("cancelled",native.GetNativeJobStatus(jb)!.State);
        Assert.Equal("Old A",repo.GetById(a.Id)!.SummaryMarkdown);
        Assert.Equal("Old B",repo.GetById(b.Id)!.SummaryMarkdown);
        Assert.Equal(MeetingStatus.Completed,repo.GetById(a.Id)!.Status);
        Assert.Equal(MeetingStatus.Completed,repo.GetById(b.Id)!.Status);
    }

    [Fact]
    public void NativeHistoryProjectionMatchesSearchAndOrderWithoutRetainingTranscript()
    {
        var repo=new MeetingRepository(_tempRoot,true);
        var now=DateTimeOffset.Now;
        var a=repo.Save(new MeetingRecord{Title="Họp A",FullTranscript=new string('x',80000)+" thiết bị",CreatedAt=now.AddMinutes(-2),Status=MeetingStatus.Transcribed});
        var b=repo.Save(new MeetingRecord{Title="Họp B",SummaryMarkdown="thiết bị",CreatedAt=now.AddMinutes(-1),Status=MeetingStatus.Completed,SummaryNeedsReview=true});
        var c=repo.Save(new MeetingRecord{Title="Khác",Notes="ghi chú",CreatedAt=now,Status=MeetingStatus.Recorded});
        Assert.Equal(new[]{c.Id,b.Id,a.Id},repo.ListHistory().Select(x=>x.Id));
        Assert.Equal(repo.ListAll("THIẾT BỊ").Select(x=>x.Id),repo.ListHistory("THIẾT BỊ").Select(x=>x.Id));
        Assert.Equal("Cần kiểm tra",repo.ListHistory().Single(x=>x.Id==b.Id).StatusLabel);
        Assert.Null(typeof(MeetingHistoryEntry).GetProperty("FullTranscript"));
        Assert.Equal(a.FullTranscript,repo.GetById(a.Id)!.FullTranscript);
        using var ct=new CancellationTokenSource();ct.Cancel();
        Assert.Throws<OperationCanceledException>(()=>repo.ListHistory(null,ct.Token));
    }

    [Fact]
    public void PortableProfile_RelocatesOwnedRecordingsAndLocalModel()
    {
        var old=Path.Combine(_tempRoot,"before");var next=Path.Combine(_tempRoot,"after");
        var repo=new MeetingRepository(old,true);var store=new SettingsStore(old,true);
        var model=Path.Combine(old,"models","test.bin");Directory.CreateDirectory(Path.GetDirectoryName(model)!);File.WriteAllText(model,"synthetic");
        store.Update(s=>s.LocalWhisperModelPath=model);
        var wav=repo.CreateRecordingFilePath();WavUtils.Write16kMonoPcmWav(wav,Enumerable.Repeat(.1f,32000).ToArray());
        var m=repo.Save(new MeetingRecord{AudioFilePath=wav});
        var pending=repo.CreateRecordingFilePath();WavUtils.Write16kMonoPcmWav(pending,Enumerable.Repeat(.1f,32000).ToArray());
        repo.BeginPendingRecording(new MeetingRecord{AudioFilePath=pending});
        Directory.Move(old,next);
        var moved=new MeetingRepository(next,true);var settings=new SettingsStore(next,true);
        Assert.Equal(Path.Combine(next,"recordings",Path.GetFileName(wav)),moved.GetById(m.Id)!.AudioFilePath);
        Assert.Equal(Path.Combine(next,"models","test.bin"),settings.GetSnapshot().LocalWhisperModelPath);
        Assert.Equal(1,moved.RecoverPendingRecordings());
        Assert.Equal(2,moved.ListAll().Count);
    }

    private sealed class DummyRecorder : IAudioRecorder
    {
        public bool IsRecording { get; private set; }
        public bool IsPaused => false;
        public bool SimulateCapture { get; set; }
        public double? DurationOverride { get; set; }
        public string? ConvertedFixture { get; set; }
        public int ConversionCount { get; private set; }
        public string? LastOutputDevice { get; private set; }
        public string? LastMicDevice { get; private set; }
        private string? _activePath;
        private RecordingMode _mode;
        public float LastSysGain { get; private set; }
        public float LastMicGain { get; private set; }
        public IReadOnlyList<AudioDeviceInfo> GetOutputDevices() => new List<AudioDeviceInfo> { new() { Id = "out1", Name = "Speakers", IsDefault = true, IsLoopback = true } };
        public IReadOnlyList<AudioDeviceInfo> GetInputDevices() => new List<AudioDeviceInfo> { new() { Id = "in1", Name = "Mic", IsDefault = true } };
        public string DetectActiveMeetingApp() => "Microsoft Teams";
        public void StartRecording(string outputWavPath, RecordingMode mode, string? outputDeviceId, string? micDeviceId, float systemGain, float micGain)
        {
            LastOutputDevice=outputDeviceId; LastMicDevice=micDeviceId;
            if (!SimulateCapture) return;
            _activePath=outputWavPath; _mode=mode;
            WavUtils.Write16kMonoPcmWav(outputWavPath,Enumerable.Repeat(0.1f,32000).ToArray());
            IsRecording=true;
        }
        public void UpdateGains(float systemGain, float micGain) { LastSysGain = systemGain; LastMicGain = micGain; }
        public void PauseRecording() { }
        public void ResumeRecording() { }
        public RecordingStatusSnapshot StopRecording()
        {
            var snapshot=GetStatus();IsRecording=false;snapshot.IsRecording=false;return snapshot;
        }
        public RecordingStatusSnapshot GetStatus() => new() { DetectedMeetingApp = "Microsoft Teams", IsRecording=IsRecording, ActiveFilePath=_activePath, Mode=_mode,
            ElapsedSeconds=IsRecording?2:0, SystemSourceActive=SimulateCapture?true:null, MicSourceActive=SimulateCapture?true:null,
            SystemDeviceName=SimulateCapture?"Synthetic speaker":null, MicDeviceName=SimulateCapture?"Synthetic mic":null };
        public double GetAudioDurationSeconds(string filePath) => DurationOverride ?? WavUtils.GetDurationSeconds(filePath);
        public bool TryConvertToWhisperWav(string inputPath, string outputWavPath, out string? error, CancellationToken ct = default) { ct.ThrowIfCancellationRequested(); error = null; ConversionCount++; if(ConvertedFixture==null)return false; File.Copy(ConvertedFixture,outputWavPath,true); return true; }
        public void Dispose() { }
    }

    [Fact]
    public async Task AudioCheck_ExplicitDefaultClearsStaleEndpointAndSavesLabeledTestWithoutCaption()
    {
        var store=new SettingsStore(_tempRoot);
        store.Update(s=>{s.SelectedOutputDeviceId="old-speaker";s.SelectedMicDeviceId="old-mic";});
        var repo=new MeetingRepository(_tempRoot);
        using var recorder=new DummyRecorder {SimulateCapture=true};
        using var server=new LocalWebApiServer(store,repo,recorder,new LlmService(),new SttService(),new LocalWhisperManager(_tempRoot),_=>null);
        server.Start();
        using var client=new HttpClient {BaseAddress=new Uri(server.BaseUrl)};
        client.DefaultRequestHeaders.Add("X-MeetingAI-Session",new Uri(server.LaunchUrl).Fragment.Split('=')[1]);
        using var start=await client.PostAsync("/api/recorder/start",new StringContent(
            """{"isAudioCheck":true,"liveCaptionEnabled":true,"mode":"Both","outputDeviceId":"","micDeviceId":""}""",Encoding.UTF8,"application/json"));
        start.EnsureSuccessStatusCode();
        Assert.Null(recorder.LastOutputDevice);
        Assert.Null(recorder.LastMicDevice);
        Assert.Null(store.GetSnapshot().SelectedOutputDeviceId);
        using var status=System.Text.Json.JsonDocument.Parse(await client.GetStringAsync("/api/recorder/status"));
        Assert.True(status.RootElement.GetProperty("isAudioCheck").GetBoolean());
        Assert.True(status.RootElement.GetProperty("systemSourceActive").GetBoolean());
        Assert.Equal("Synthetic mic",status.RootElement.GetProperty("micDeviceName").GetString());
        Assert.Equal("off",status.RootElement.GetProperty("liveCaption").GetProperty("state").GetString());
        (await client.PostAsync("/api/recorder/stop",null)).EnsureSuccessStatusCode();
        var record=Assert.Single(repo.ListAll());
        Assert.True(record.IsAudioCheck);
        Assert.StartsWith("Kiểm tra âm thanh",record.Title);
        Assert.Contains("Bản ghi kiểm tra",record.Notes);
        Assert.True(File.Exists(record.AudioFilePath));
        Assert.Empty(record.FullTranscript);
    }

    [Fact]
    public async Task RecorderSaveFailure_OffersRetryAndPreventsNewSession()
    {
        var store = new SettingsStore(_tempRoot);
        var repo = new MeetingRepository(_tempRoot);
        using var recorder = new DummyRecorder { SimulateCapture = true };
        using var server = new LocalWebApiServer(store, repo, recorder, new LlmService(), new SttService(), new LocalWhisperManager(_tempRoot), _ => null);
        server.Start();
        using var client = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        client.DefaultRequestHeaders.Add("X-MeetingAI-Session", new Uri(server.LaunchUrl).Fragment.Split('=')[1]);
        using (var start = await client.PostAsync("/api/recorder/start", new StringContent("""{"mode":"Both"}""", Encoding.UTF8, "application/json"))) start.EnsureSuccessStatusCode();
        var path = recorder.GetStatus().ActiveFilePath!;
        var bytes = File.ReadAllBytes(path);
        var meetings = Path.Combine(_tempRoot, "meetings");
        var held = meetings + "-held";
        Directory.Move(meetings, held);
        try
        {
            // A file where the destination directory should be reliably blocks
            // persistence even if the repository creates a missing directory.
            File.WriteAllText(meetings, "synthetic storage failure");
            using var failed = await client.PostAsync("/api/recorder/stop", null);
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            using var status = System.Text.Json.JsonDocument.Parse(await client.GetStringAsync("/api/recorder/status"));
            Assert.False(status.RootElement.GetProperty("isRecording").GetBoolean());
            Assert.True(status.RootElement.GetProperty("hasPendingSave").GetBoolean());
            Assert.True(status.RootElement.GetProperty("hasRecordingFault").GetBoolean());
            Assert.True(File.Exists(path + ".pending.json"));
            using var second = await client.PostAsync("/api/recorder/start", new StringContent("""{"mode":"Both"}""", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        }
        finally { File.Delete(meetings); Directory.Move(held, meetings); }
        using (var retry = await client.PostAsync("/api/recorder/stop", null)) retry.EnsureSuccessStatusCode();
        var saved = Assert.Single(repo.ListAll());
        Assert.Equal(path, saved.AudioFilePath);
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.False(File.Exists(path + ".pending.json"));
    }

    [Fact]
    public void WavUtils_WritesReadsAndSplitsLongWavAccurately()
    {
        var wavPath = Path.Combine(_tempRoot, "sample_10s.wav");
        var samples = new float[16000 * 10];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = MathF.Sin(2f * MathF.PI * 440f * i / 16000f) * 0.3f;

        WavUtils.Write16kMonoPcmWav(wavPath, samples);
        var header = WavUtils.ReadHeader(wavPath);
        Assert.NotNull(header);
        Assert.Equal(16000, header!.SampleRate);
        Assert.Equal(1, header.Channels);
        Assert.Equal(16, header.BitsPerSample);
        Assert.InRange(header.DurationSeconds, 9.95, 10.05);

        var chunkDir = Path.Combine(_tempRoot, "chunks");
        var chunks = WavUtils.SplitWavIntoChunks(wavPath, chunkDir, maxChunkBytes: 100_000);
        Assert.True(chunks.Count >= 3);
        Assert.Equal(0, chunks[0].StartOffsetSeconds);
        Assert.True(chunks[1].StartOffsetSeconds > 2.5);
        Assert.InRange(chunks.Sum(c => c.DurationSeconds), 9.95, 10.05);
    }

    [Fact]
    public void AssistantPreferences_DefaultsAndPersistWithoutChangingProvider()
    {
        var store = new SettingsStore(_tempRoot);
        var initial = store.GetSnapshot();
        Assert.True(initial.AssistantEnabled);
        Assert.True(initial.AssistantAlertsEnabled);
        Assert.False(initial.AssistantVoiceEnabled);
        store.Update(s => { s.ActiveLlmProvider = LlmProviderType.Gemini; s.AssistantEnabled = false; s.AssistantAlertsEnabled = false; });
        var reopened = new SettingsStore(_tempRoot).GetSnapshot();
        Assert.False(reopened.AssistantEnabled);
        Assert.False(reopened.AssistantAlertsEnabled);
        Assert.False(reopened.AssistantVoiceEnabled);
        Assert.Equal(LlmProviderType.Gemini, reopened.ActiveLlmProvider);
    }

    [Fact]
    public void LiveCaptionWindow_BoundedLatestSamplesAndSilence()
    {
        var wav = Path.Combine(_tempRoot, "caption-source.wav");
        WavUtils.Write16kMonoPcmWav(wav, new float[40 * 16000]);
        var latest = LiveCaptionService.ReadWindow(wav, 0, 40);
        Assert.NotNull(latest);
        Assert.Equal(30 * 16000L, latest!.StartSample);
        Assert.Equal(40 * 16000L, latest.EndSample);
        Assert.Equal(320000, latest.Pcm.Length);
        Assert.False(LiveCaptionService.HasSignal(latest.Pcm));
        Assert.Null(LiveCaptionService.ReadWindow(wav, latest.EndSample, 40));
        Assert.Null(LiveCaptionService.ReadWindow(wav, 0, 9));
        Assert.Null(LiveCaptionService.ReadWindow(wav, 0, double.NaN));
        Assert.Null(LiveCaptionService.ReadWindow(wav, 0, 40, 20));
        latest.Pcm[1] = 0x10;
        Assert.False(LiveCaptionService.HasSignal(latest.Pcm)); // one click is not speech
        for (int i = 0; i < 4000; i++)
        {
            short sample = (short)(600 * Math.Sin(i * 0.14));
            latest.Pcm[2 * i] = (byte)sample;
            latest.Pcm[2 * i + 1] = (byte)(sample >> 8);
        }
        Assert.True(LiveCaptionService.HasSignal(latest.Pcm));
    }

    [Fact]
    public void LiveCaption_QuietSignalAndSuspectTextRemainPreviewOnly()
    {
        byte[] quiet = new byte[320000];
        for (int i = 0; i < 10000; i++)
        {
            short v = (short)(700 * Math.Sin(i * 0.13));
            quiet[2 * i] = (byte)v;
            quiet[2 * i + 1] = (byte)(v >> 8);
        }
        byte[] original = (byte[])quiet.Clone();
        Assert.True(LiveCaptionService.HasSignal(quiet));
        var boosted = LiveCaptionService.PrepareCaptionPcm(quiet);
        Assert.NotSame(quiet, boosted);
        Assert.Equal(original, quiet);
        Assert.Equal(quiet.Length, boosted.Length);
        Assert.False(quiet.SequenceEqual(boosted));
    }

    [Theory]
    [InlineData("Hãy subscribe cho kênh Ghiền Mì Gõ Để không bỏ lỡ những video hấp dẫn", 0.95f, 0.1f)]
    [InlineData("Hãy subscribe cho kênh La La School Để không bỏ lỡ những video hấp dẫn.", 0.95f, 0.1f)]
    [InlineData("Ngày 12 tháng 12", 0.2f, 0.1f)]
    [InlineData("Kiểm tra tiến độ", 0.5f, 0.8f)]
    public void LiveCaption_SuspectSegmentsAreMarked(string text, float probability, float noSpeech)
    {
        Assert.Equal("[Đoạn phụ đề chưa chắc chắn]", LiveCaptionService.ReviewCaptionSegment(text, probability, noSpeech));
    }

    [Fact]
    public void LiveCaption_NormalSpeechAndBlankAudio()
    {
        Assert.Equal("Ngày 12 tháng 12", LiveCaptionService.ReviewCaptionSegment("Ngày 12 tháng 12", .92f, .05f));
        Assert.Equal("Please subscribe to the internal channel", LiveCaptionService.ReviewCaptionSegment("Please subscribe to the internal channel", .91f, .03f));
        Assert.Equal("", LiveCaptionService.ReviewCaptionSegment("[BLANK_AUDIO]", .99f, 0));
        var dc = new byte[320000];
        for (int i = 0; i < dc.Length; i += 2) dc[i+1] = 2;
        Assert.False(LiveCaptionService.HasSignal(dc));
        Assert.Same(dc, LiveCaptionService.PrepareCaptionPcm(dc));
    }

    [Fact]
    public async Task LiveCaptionMissingModelLeavesRecordingStatusUnchanged()
    {
        using var service = new LiveCaptionService();
        var status = new RecordingStatusSnapshot { IsRecording = true, ElapsedSeconds = 10 };
        Assert.True(service.Start(Path.Combine(_tempRoot, "missing.bin"), new AppSettings(), () => status));
        for (int i = 0; i < 100 && service.Snapshot.State != "error"; i++)
            await Task.Delay(20);
        Assert.Equal("error", service.Snapshot.State);
        Assert.True(status.IsRecording);
        await service.Stop();
        Assert.Equal("off", service.Snapshot.State);
    }

    [OfflineModelFact]
    public async Task OfflinePipelineRealModel_LiveCaptionProducesTemporaryTextWithoutChangingRecording()
    {
        var model = Environment.GetEnvironmentVariable("MEETINGAI_TEST_WHISPER_MODEL")!;
        var input = Environment.GetEnvironmentVariable("MEETINGAI_TEST_SPEECH_WAV")!;
        var normalized = Path.Combine(_tempRoot, "caption-normalized.wav");
        WavUtils.ConvertWavTo16kMono(input, normalized);
        var h = WavUtils.ReadHeader(normalized)!;
        var samples = new float[10 * 16000];
        using (var fs = File.OpenRead(normalized))
        using (var br = new BinaryReader(fs))
        {
            fs.Position = h.DataOffset;
            for (int i = 0; i < Math.Min(samples.Length, h.DataLength / 2); i++)
                samples[i] = br.ReadInt16() / 32768f;
        }
        var wav = Path.Combine(_tempRoot, "active-caption.wav");
        WavUtils.Write16kMonoPcmWav(wav, samples);
        var original = File.ReadAllBytes(wav);
        var status = new RecordingStatusSnapshot { IsRecording = true, ElapsedSeconds = 10, ActiveFilePath = wav };
        using var caption = new LiveCaptionService();
        Assert.True(caption.Start(model, new AppSettings { SttLanguage = "en" }, () => status));
        for (int i = 0; i < 1200 && caption.Snapshot.State is not ("ready" or "error"); i++) await Task.Delay(50);
        Assert.Equal("ready", caption.Snapshot.State);
        Assert.Contains("project", caption.Snapshot.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(original, File.ReadAllBytes(wav));
        // Advance the synthetic recorder by 10 seconds of silence. The old caption
        // must disappear rather than being repeated as if it were current speech.
        var next = new float[20 * 16000];
        samples.CopyTo(next, 0);
        WavUtils.Write16kMonoPcmWav(wav, next);
        byte[] extendedOriginal = File.ReadAllBytes(wav);
        status.ElapsedSeconds = 20;
        for (int i = 0; i < 150 && caption.Snapshot.State != "waiting"; i++) await Task.Delay(50);
        Assert.Equal("waiting", caption.Snapshot.State);
        Assert.Equal("", caption.Snapshot.Text);
        await caption.Stop();
        Assert.Equal("off", caption.Snapshot.State);
        Assert.True(status.IsRecording);
        Assert.Equal(extendedOriginal, File.ReadAllBytes(wav));
    }

    [Fact]
    public void InterruptedNativeRecording_RecoversFlushedSamplesExactlyOnce()
    {
        var repo = new MeetingRepository(_tempRoot);
        var record = new MeetingRecord { Title = "Họp công trường", AudioFilePath = repo.CreateRecordingFilePath() };
        repo.BeginPendingRecording(record);
        WavUtils.Write16kMonoPcmWav(record.AudioFilePath!, new float[16000]);
        // Simulate a crash after another second reached disk but before the WAV header flush.
        using (var stream = new FileStream(record.AudioFilePath!, FileMode.Append))
            stream.Write(Enumerable.Repeat((byte)0x23, 32000).ToArray());
        var before = File.ReadAllBytes(record.AudioFilePath!);
        Assert.InRange(WavUtils.GetDurationSeconds(record.AudioFilePath!), .99, 1.01);
        Assert.False(SttService.CanUseNativePcmDirectly(record.AudioFilePath!));
        var restarted = new MeetingRepository(_tempRoot);
        Assert.Equal(1, restarted.RecoverPendingRecordings());
        var saved = restarted.GetById(record.Id)!;
        Assert.Equal(record.Title, saved.Title);
        Assert.Equal(2, saved.DurationSeconds, 3);
        Assert.Contains("khôi phục", saved.Notes);
        Assert.Equal(before.Skip(44), File.ReadAllBytes(record.AudioFilePath!).Skip(44));
        Assert.True(SttService.CanUseNativePcmDirectly(record.AudioFilePath!));
        Assert.False(File.Exists(record.AudioFilePath + ".pending.json"));
        // Crash after saving meeting but before marker cleanup, should not duplicate.
        restarted.BeginPendingRecording(record);
        Assert.Equal(0, restarted.RecoverPendingRecordings());
        Assert.Single(restarted.ListAll());
        Assert.False(File.Exists(record.AudioFilePath + ".pending.json"));
    }

    [Fact]
    public void InterruptedNativeRecording_DoesNotModifyUnmarkedOrInvalidFiles()
    {
        var repo = new MeetingRepository(_tempRoot);
        var unmarked = repo.CreateRecordingFilePath();
        WavUtils.Write16kMonoPcmWav(unmarked, new float[16000]);
        var original = File.ReadAllBytes(unmarked);
        var bad = new MeetingRecord { AudioFilePath = repo.CreateRecordingFilePath() };
        repo.BeginPendingRecording(bad);
        File.WriteAllText(bad.AudioFilePath!, "invalid recording");
        Assert.Equal(0, repo.RecoverPendingRecordings());
        Assert.Equal(original, File.ReadAllBytes(unmarked));
        Assert.Equal("invalid recording", File.ReadAllText(bad.AudioFilePath!));
        Assert.True(File.Exists(bad.AudioFilePath + ".pending.json"));
        Assert.Empty(repo.ListAll());
    }

    [Fact]
    public void FourHourNativeWav_SplitsInto48ExactFiveMinuteChunks()
    {
        var wav = Path.Combine(_tempRoot, "four-hours.wav");
        WavUtils.Write16kMonoPcmWav(wav, new float[16000]);
        // Sparse synthetic fixture; force actual 460.8 MB chunk reading/writing.
        const int dataSize = 4 * 60 * 60 * 32000;
        using (var fs = new FileStream(wav, FileMode.Open, FileAccess.ReadWrite))
        using (var bw = new BinaryWriter(fs))
        {
            fs.SetLength(44L + dataSize);
            fs.Position = 4;
            bw.Write((uint)(36 + dataSize));
            fs.Position = 40;
            bw.Write((uint)dataSize);
        }
        Assert.True(SttService.CanUseNativePcmDirectly(wav));
        var chunks = WavUtils.SplitWavIntoChunks(wav, Path.Combine(_tempRoot, "four-hours"), 9600044);
        Assert.Equal(48, chunks.Count);
        Assert.Equal(14400, chunks.Sum(c => c.DurationSeconds), 3);
        for (int i = 0; i < 48; i++)
        {
            Assert.Equal(i * 300, chunks[i].StartOffsetSeconds, 3);
            Assert.Equal(300, WavUtils.GetDurationSeconds(chunks[i].FilePath), 3);
        }
        Assert.Equal(dataSize + 44L, new FileInfo(wav).Length);
    }

    private string CreateSparseNativeWav(string name,int seconds)
    {
        var wav=Path.Combine(_tempRoot,name);
        WavUtils.Write16kMonoPcmWav(wav,new float[16000]);
        int bytes=checked(seconds*32000);
        using(var fs=new FileStream(wav,FileMode.Open,FileAccess.ReadWrite))
        using(var bw=new BinaryWriter(fs))
        {
            fs.SetLength(44L+bytes);fs.Position=4;bw.Write((uint)(36+bytes));fs.Position=40;bw.Write((uint)bytes);
            fs.Position=44L+120*32000L;bw.Write((short)12345);
        }
        return wav;
    }

    [Fact]
    public void LongWhisperPlan_MaterializesOnlySelectedChunk_ExactBoundaryAndSourceHash()
    {
        var wav=CreateSparseNativeWav("37m21.wav",2241);
        var original=System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(wav));
        var dir=Path.Combine(_tempRoot,"lazy");
        var chunks=WavUtils.PlanWhisperChunks(wav,dir,120);
        Assert.Equal(19,chunks.Count);Assert.Equal(2241,chunks.Sum(x=>x.DurationSeconds),3);
        Assert.False(Directory.Exists(dir));
        for(int i=0;i<chunks.Count;i++)Assert.Equal(i*120,chunks[i].StartOffsetSeconds,3);
        WavUtils.MaterializeWhisperChunk(wav,chunks[1]);
        Assert.Single(Directory.GetFiles(dir));Assert.True(SttService.CanUseNativePcmDirectly(chunks[1].FilePath));
        using(var stream=File.OpenRead(chunks[1].FilePath)){var h=WavUtils.ReadHeader(stream)!;stream.Position=h.DataOffset;using var read=new BinaryReader(stream);Assert.Equal((short)12345,read.ReadInt16());}
        File.Delete(chunks[1].FilePath);
        WavUtils.MaterializeWhisperChunk(wav,chunks[^1]);Assert.Equal(81,WavUtils.GetDurationSeconds(chunks[^1].FilePath),3);
        using var cts=new CancellationTokenSource();cts.Cancel();
        Assert.Throws<OperationCanceledException>(()=>WavUtils.MaterializeWhisperChunk(wav,chunks[0],cts.Token));
        Assert.False(File.Exists(chunks[0].FilePath));
        Assert.Equal(original,System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(wav)));
    }

    [Fact]
    public async Task LongWhisperAutoSplit_ResumesTwoMinuteCheckpointAndLegacyFiveMinuteCheckpoint()
    {
        var wav=CreateSparseNativeWav("16m1.wav",961);
        var model=Path.Combine(_tempRoot,"synthetic.bin");File.WriteAllBytes(model,new byte[]{1,2,3});
        var settings=new AppSettings{ActiveSttProvider=SttProviderType.LocalWhisper,LocalWhisperModelPath=model,SttLanguage="en"};
        var baseKey=await SpeechCheckpoint.GetFingerprintAsync(wav,model,"en",settings.SttInitialPrompt,CancellationToken.None);
        var key=SpeechCheckpoint.ForChunkDuration(baseKey,120);Assert.NotEqual(baseKey,key);
        var path=Path.Combine(_tempRoot,"progress.json");
        var first=new ScriptedWhisperRunner{FailOn=2};
        await Assert.ThrowsAsync<InvalidOperationException>(()=>new SttService(localRunner:first).TranscribeAsync(wav,settings,checkpointPath:path));
        Assert.Equal(1,SpeechCheckpoint.Load(path,key,9).CompletedChunks);
        var retry=new ScriptedWhisperRunner();
        var result=await new SttService(localRunner:retry).TranscribeAsync(wav,settings,checkpointPath:path);
        Assert.Equal(8,retry.Calls);Assert.Equal(9,result.Segments.Count);Assert.Contains(result.Segments,x=>x.StartSeconds==120);
        Assert.Equal(9,SpeechCheckpoint.Load(path,key,9).CompletedChunks);
        new SpeechCheckpoint{Fingerprint=baseKey,ChunkCount=4,CompletedChunks=1,Segments=new(){new TranscriptSegment{StartSeconds=0,EndSeconds=0.5,Text="Legacy progress"}}}.Save(path);
        var legacy=new ScriptedWhisperRunner();
        var legacyResult=await new SttService(localRunner:legacy).TranscribeAsync(wav,settings,checkpointPath:path);
        Assert.Equal(3,legacy.Calls);Assert.Contains(legacyResult.Segments,x=>x.Text=="Legacy progress");Assert.Contains(legacyResult.Segments,x=>x.StartSeconds==300);
        Assert.Equal(4,SpeechCheckpoint.Load(path,baseKey,4).CompletedChunks);
    }

    [Fact]
    public void WavUtils_CancelledPreprocessingPreservesExistingOutputAndRejectsUnsupportedAudio()
    {
        var input = Path.Combine(_tempRoot, "original.wav");
        var output = Path.Combine(_tempRoot, "existing.wav");
        WavUtils.Write16kMonoPcmWav(input, new float[16000]);
        var original = File.ReadAllBytes(input);
        File.WriteAllText(output, "existing");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => WavUtils.ConvertWavTo16kMono(input, output, cancellation.Token));
        Assert.Equal("existing", File.ReadAllText(output));
        Assert.Equal(original, File.ReadAllBytes(input));
        Assert.Throws<OperationCanceledException>(() => WavUtils.SplitWavIntoChunks(input, Path.Combine(_tempRoot, "chunks"), 1000, cancellation.Token));
        Assert.False(Directory.Exists(Path.Combine(_tempRoot, "chunks")));
        Assert.Empty(Directory.GetFiles(_tempRoot, "*.part"));
        var invalid = Path.Combine(_tempRoot, "invalid.wav");
        File.WriteAllText(invalid, "not wave");
        Assert.Throws<InvalidDataException>(() => WavUtils.SplitWavIntoChunks(invalid, Path.Combine(_tempRoot, "chunks"), 1000));
        Assert.Throws<InvalidDataException>(() => WavUtils.ConvertWavTo16kMono(invalid, output));
        Assert.Equal("existing", File.ReadAllText(output));
        Assert.Throws<InvalidOperationException>(() => WavUtils.ConvertWavTo16kMono(input, input));
    }

    [Fact]
    public void WavUtils_StreamingResample48kStereoTo16kMono_PreservesExactDuration()
    {
        var srcPath = Path.Combine(_tempRoot, "stereo_48k.wav");
        var dstPath = Path.Combine(_tempRoot, "mono_16k.wav");

        // Write a 3-second 48kHz Stereo 16-bit WAV file
        const int sr = 48000;
        const int seconds = 3;
        const int frames = sr * seconds;
        const int dataBytes = frames * 2 * 2;
        using (var fs = File.Create(srcPath))
        using (var bw = new BinaryWriter(fs, Encoding.ASCII))
        {
            bw.Write(Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(36 + dataBytes);
            bw.Write(Encoding.ASCII.GetBytes("WAVE"));
            bw.Write(Encoding.ASCII.GetBytes("fmt "));
            bw.Write(16);
            bw.Write((short)1); // PCM
            bw.Write((short)2); // Stereo
            bw.Write(sr);
            bw.Write(sr * 4);
            bw.Write((short)4);
            bw.Write((short)16);
            bw.Write(Encoding.ASCII.GetBytes("data"));
            bw.Write(dataBytes);
            for (int i = 0; i < frames; i++)
            {
                short v = (short)(Math.Sin(2 * Math.PI * 440 * i / sr) * 12000);
                bw.Write(v);
                bw.Write(v);
            }
        }

        WavUtils.ConvertWavTo16kMono(srcPath, dstPath);

        var outHeader = WavUtils.ReadHeader(dstPath);
        Assert.NotNull(outHeader);
        Assert.Equal(16000, outHeader!.SampleRate);
        Assert.Equal(1, outHeader.Channels);
        Assert.Equal(16, outHeader.BitsPerSample);
        Assert.InRange(outHeader.DurationSeconds, 2.95, 3.05);
    }

    [Fact]
    public async Task SttService_OpenAiAndGeminiAudio_ReturnNonOverlappingSegments()
    {
        var wavPath = Path.Combine(_tempRoot, "meeting.wav");
        WavUtils.Write16kMonoPcmWav(wavPath, new float[16000 * 4]);

        var openAiHandler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""
                {
                  "text": "Xin chào mọi người. Bắt đầu họp nhé.",
                  "segments": [
                    { "start": 0.0, "end": 1.2, "text": "Xin chào mọi người." },
                    { "start": 1.2, "end": 2.0, "text": "Bắt đầu họp nhé." }
                  ]
                }
                """, Encoding.UTF8, "application/json")
        });

        var settings = new AppSettings { ActiveSttProvider = SttProviderType.OpenAIWhisper, SttModel = "gemini-2.5-flash", SttLanguage = "vi" };
        settings.GetProviderConfig(LlmProviderType.OpenAI).ApiKey = "sk-test";

        var stt = new SttService(new HttpClient(openAiHandler));
        var res = await stt.TranscribeAsync(wavPath, settings);
        Assert.Equal(2, res.Segments.Count);
        Assert.Contains("whisper-1", res.EngineDescription); // Auto-sanitized incompatible model name!

        var geminiHandler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""
                {
                  "candidates": [{
                    "content": {
                      "parts": [{
                        "text": "[00:00] Người nói 1: Chào team.\n[00:02] Người nói 2: Mình bắt đầu review sprint nhé."
                      }]
                    }
                  }]
                }
                """, Encoding.UTF8, "application/json")
        });

        settings.ActiveSttProvider = SttProviderType.GeminiAudio;
        settings.GetProviderConfig(LlmProviderType.Gemini).ApiKey = "AIza-test";
        var geminiStt = new SttService(new HttpClient(geminiHandler));
        var gRes = await geminiStt.TranscribeAsync(wavPath, settings);
        Assert.Equal(2, gRes.Segments.Count);
        Assert.Equal(2, gRes.Segments[0].EndSeconds); // Non-overlapping!
        Assert.Equal(2, gRes.Segments[1].StartSeconds);
    }

    [Fact]
    public void ExportService_GeneratesAllFormatsCleanly()
    {
        var rec = new MeetingRecord
        {
            Title = "Họp Sprint 12",
            DetectedApp = "Microsoft Teams",
            DurationSeconds = 125,
            SummaryProviderUsed = "Google Gemini",
            SummaryModelUsed = "gemini-2.5-flash",
            SummaryMarkdown = "## Tổng quan\n- Đã chốt tiến độ.\n\n| Việc | Người làm |\n|---|---|\n| Deploy | Minh |",
            FullTranscript = "[00:00] Bắt đầu cuộc họp.",
            Notes = "Nhớ gửi slide cho khách hàng.",
            Segments = new List<TranscriptSegment>
            {
                new() { StartSeconds = 0, EndSeconds = 4.5, Text = "Bắt đầu cuộc họp." }
            }
        };

        var md = ExportService.Export(rec, "md");
        Assert.Contains("# Họp Sprint 12", md.Content);
        Assert.Contains("Nhớ gửi slide", md.Content);
        Assert.Equal(".md", md.Extension);

        var doc = ExportService.Export(rec, "doc");
        Assert.Contains("<table>", doc.Content);
        Assert.Contains("Nhớ gửi slide", doc.Content);
        Assert.Equal(".doc", doc.Extension);

        var txt = ExportService.Export(rec, "txt");
        Assert.Contains("Nhớ gửi slide", txt.Content);
        Assert.Equal(".txt", txt.Extension);

        var srt = ExportService.Export(rec, "srt");
        Assert.Contains("00:00:00,000 --> 00:00:04,500", srt.Content);
        Assert.Equal(".srt", srt.Extension);
    }

    [Fact]
    public async Task SegmentReviewApi_PreservesTimestampsAndRejectsStaleEdits()
    {
        var store = new SettingsStore(_tempRoot);
        var repo = new MeetingRepository(_tempRoot);
        using var recorder = new DummyRecorder();
        var m = repo.Save(new MeetingRecord { SummaryMarkdown = "Biên bản cũ", Segments = new() {
            new() { StartSeconds = 1.75, EndSeconds = 3.125, Text = "Kiểm tra", Speaker = "Người nói 1", SpeakerInferred = true },
            new() { StartSeconds = 3.5, EndSeconds = 5.2, Text = "Số liệu", Speaker = "Người nói 1", SpeakerInferred = true }
        }});
        using var server = new LocalWebApiServer(store, repo, recorder, new LlmService(), new SttService(), new LocalWhisperManager(_tempRoot), _ => null);
        server.Start();
        using var client = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        client.DefaultRequestHeaders.Add("X-MeetingAI-Session", new Uri(server.LaunchUrl).Fragment.Split('=')[1]);
        var json = System.Text.Json.JsonSerializer.Serialize(new { index = 0, expectedUpdatedAt = m.UpdatedAt, speaker = "Minh", applySameSpeaker = true, needsReview = true });
        var url = $"/api/meetings/{m.Id}/segment-review";
        (await client.PostAsync(url, new StringContent(json, Encoding.UTF8, "application/json"))).EnsureSuccessStatusCode();
        var updated = repo.GetById(m.Id)!;
        Assert.All(updated.Segments, seg => Assert.Equal("Minh", seg.Speaker));
        Assert.All(updated.Segments, seg => Assert.False(seg.SpeakerInferred));
        Assert.Equal(1.75, updated.Segments[0].StartSeconds);
        Assert.Equal(3.125, updated.Segments[0].EndSeconds);
        Assert.True(updated.Segments[0].NeedsReview);
        Assert.False(updated.Segments[1].NeedsReview);
        Assert.True(updated.SummaryNeedsReview);
        Assert.Equal("Biên bản cũ", updated.SummaryMarkdown);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync(url, new StringContent(json, Encoding.UTF8, "application/json"))).StatusCode);
    }

    [Fact]
    public void MixedTranscript_PreservesWrappedAndLeadingTextAndReviewMarkers()
    {
        const string input = "Lời mở đầu chưa có mốc\n[00:10] Minh: Kiểm tra 12 tấm\nTrước thứ Sáu\n[00:20] [Cần xác minh] [Nhãn giọng dự kiến] Người nói 1: Số liệu";
        var seg = SttService.ParseEditedTranscriptToSegments(input, 30);
        Assert.Equal(2, seg.Count);
        Assert.Contains("Lời mở đầu chưa có mốc", seg[0].Text);
        Assert.Contains("Kiểm tra 12 tấm", seg[0].Text);
        Assert.Contains("Trước thứ Sáu", seg[0].Text);
        Assert.True(seg[0].NeedsReview);
        Assert.True(seg[1].NeedsReview);
        Assert.True(seg[1].SpeakerInferred);
        Assert.Equal("Người nói 1", seg[1].Speaker);
        Assert.Equal("Số liệu", seg[1].Text);
        var formatted = SttService.FormatSegmentsToTranscript(seg, Array.Empty<string>());
        Assert.Contains("Trước thứ Sáu", formatted);
        Assert.Contains("Lời mở đầu chưa có mốc", formatted);
        Assert.Contains("Trước thứ Sáu", ExportService.ToSrt(new MeetingRecord { Segments = seg }));
        var roundTrip = SttService.ParseEditedTranscriptToSegments(formatted, 30);
        Assert.Equal(2, roundTrip.Count);
        Assert.Equal(seg[1].Text, roundTrip[1].Text);
        Assert.True(roundTrip[1].SpeakerInferred);
    }

    [Fact]
    public async Task MeetingEdit_RejectsStaleDraftAndKeepsReviewOnUnchangedOrUnconfirmedSave()
    {
        var store = new SettingsStore(_tempRoot);
        var repo = new MeetingRepository(_tempRoot);
        using var recorder = new DummyRecorder();
        var m = repo.Save(new MeetingRecord
        {
            FullTranscript = "[00:10] Số liệu cũ", SummaryMarkdown = "Biên bản cũ",
            Segments = new() { new() { StartSeconds = 10.25, EndSeconds = 13.5, Text = "Số liệu cũ", NeedsReview = true } }
        });
        using var server = new LocalWebApiServer(store, repo, recorder, new LlmService(), new SttService(), new LocalWhisperManager(_tempRoot), _ => null);
        server.Start();
        using var client = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        client.DefaultRequestHeaders.Add("X-MeetingAI-Session", new Uri(server.LaunchUrl).Fragment.Split('=')[1]);
        var url = $"/api/meetings/{m.Id}";
        Task<HttpResponseMessage> Put(object value) => client.PutAsync(url, new StringContent(System.Text.Json.JsonSerializer.Serialize(value), Encoding.UTF8, "application/json"));
        (await Put(new { fullTranscript = m.FullTranscript, expectedFullTranscript = m.FullTranscript })).EnsureSuccessStatusCode();
        Assert.Equal(10.25, repo.GetById(m.Id)!.Segments[0].StartSeconds);
        Assert.True(repo.GetById(m.Id)!.Segments[0].NeedsReview);
        (await Put(new { fullTranscript = "[00:10] Số liệu mới", expectedFullTranscript = m.FullTranscript })).EnsureSuccessStatusCode();
        Assert.True(repo.GetById(m.Id)!.SummaryNeedsReview);
        Assert.Equal(HttpStatusCode.Conflict, (await Put(new { summaryMarkdown = "Ghi đè cũ", expectedFullTranscript = m.FullTranscript })).StatusCode);
        Assert.Equal("Biên bản cũ", repo.GetById(m.Id)!.SummaryMarkdown);
        (await Put(new { summaryMarkdown = "Biên bản cũ" })).EnsureSuccessStatusCode();
        Assert.True(repo.GetById(m.Id)!.SummaryNeedsReview);
        (await Put(new { summaryMarkdown = "Bản sửa chưa xác nhận" })).EnsureSuccessStatusCode();
        Assert.True(repo.GetById(m.Id)!.SummaryNeedsReview);
        var draft = repo.GetById(m.Id)!;
        Assert.Contains("biên bản cần cập nhật", ExportService.ToMarkdown(draft));
        Assert.Contains("biên bản cần cập nhật", ExportService.ToPlainText(draft));
        (await Put(new { summaryMarkdown = "Bản đã đối chiếu", expectedFullTranscript = draft.FullTranscript, expectedSummaryMarkdown = draft.SummaryMarkdown, confirmSummaryReview = true })).EnsureSuccessStatusCode();
        Assert.False(repo.GetById(m.Id)!.SummaryNeedsReview);
    }

    private sealed class FixedAudioDialog : IDesktopDialogService
    {
        public string? Picked { get; set; }
        public string? PickAudioFile() => Picked;
        public string? PickWhisperModelFile() => null;
        public string? PickSaveFile(string suggestedFileName, string filter) => null;
        public void OpenFolderInExplorer(string folderPath) { }
    }

    [Fact]
    public async Task NativeImport_RejectsEmptyAndInvalidAudioBeforeLeavingCopy_ValidAudioPreservesOriginal()
    {
        var store = new SettingsStore(_tempRoot);
        var repo = new MeetingRepository(_tempRoot);
        using var recorder = new DummyRecorder();
        var dialogs = new FixedAudioDialog();
        using var server = new LocalWebApiServer(store, repo, recorder, new LlmService(), new SttService(),
            new LocalWhisperManager(_tempRoot), _ => null, dialogs);
        server.Start();
        using var client = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        client.DefaultRequestHeaders.Add("X-MeetingAI-Session", new Uri(server.LaunchUrl).Fragment.Split('=')[1]);
        foreach (var name in new[] { "invalid.wav", "empty.wav", "malware.exe" })
        {
            var p = Path.Combine(_tempRoot, name);
            File.WriteAllText(p, name.StartsWith("empty") ? "" : "malformed");
            dialogs.Picked = p;
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/dialogs/pick-audio", null)).StatusCode);
            Assert.Empty(repo.ListAll());
            Assert.Empty(Directory.GetFiles(repo.RecordingsDirectory));
            Assert.True(File.Exists(p));
        }
        var valid = Path.Combine(_tempRoot, "valid.wav");
        WavUtils.Write16kMonoPcmWav(valid, new float[16000]);
        dialogs.Picked = valid;
        (await client.PostAsync("/api/dialogs/pick-audio", null)).EnsureSuccessStatusCode();
        var meeting = Assert.Single(repo.ListAll());
        Assert.Equal(1, meeting.DurationSeconds, 2);
        Assert.NotEqual(valid, meeting.AudioFilePath);
        Assert.Equal(File.ReadAllBytes(valid), File.ReadAllBytes(meeting.AudioFilePath!));
    }

    [Fact]
    public async Task JobCancellationAndNetworkTimeoutAreDistinctAndPreserveOldTranscript()
    {
        var store = new SettingsStore(_tempRoot);
        store.Update(s => s.GetProviderConfig(LlmProviderType.OpenAI).ApiKey = "synthetic-test");
        var repo = new MeetingRepository(_tempRoot);
        var audio = Path.Combine(_tempRoot, "speech.wav");
        WavUtils.Write16kMonoPcmWav(audio, new float[16000]);
        var meeting = repo.Save(new MeetingRecord { AudioFilePath = audio, DurationSeconds = 1,
            Status = MeetingStatus.Completed, FullTranscript = "Bản cũ", SummaryMarkdown = "Biên bản cũ" });
        using var recorder = new DummyRecorder();
        using var blocking = new BlockingHttpHandler();
        using var http = new HttpClient(blocking);
        async Task<string> Start(HttpClient client)
        {
            using var response = await client.PostAsync($"/api/meetings/{meeting.Id}/transcribe", new StringContent(
                """{"provider":"OpenAI","sttProvider":"OpenAIWhisper"}""", Encoding.UTF8, "application/json"));
            response.EnsureSuccessStatusCode();
            using var json = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return json.RootElement.GetProperty("job").GetProperty("jobId").GetString()!;
        }
        async Task<string> Result(HttpClient client, string id)
        {
            for (int i = 0; i < 100; i++)
            {
                using var json = System.Text.Json.JsonDocument.Parse(await client.GetStringAsync($"/api/jobs/{id}"));
                var state = json.RootElement.GetProperty("job").GetProperty("state").GetString()!;
                if (state != "running") return state;
                await Task.Delay(40);
            }
            throw new TimeoutException("Job did not finish");
        }
        using (var server = new LocalWebApiServer(store, repo, recorder, new LlmService(http), new SttService(http), new LocalWhisperManager(_tempRoot), _ => null))
        {
            server.Start();
            using var client = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
            client.DefaultRequestHeaders.Add("X-MeetingAI-Session", new Uri(server.LaunchUrl).Fragment.Split('=')[1]);
            var id = await Start(client);
            await blocking.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            (await client.PostAsync($"/api/jobs/{id}/cancel", null)).EnsureSuccessStatusCode();
            Assert.Equal("cancelled", await Result(client, id));
            Assert.Equal(MeetingStatus.Completed, repo.GetById(meeting.Id)!.Status);
            Assert.Equal("Bản cũ", repo.GetById(meeting.Id)!.FullTranscript);
            Assert.Equal("Biên bản cũ", repo.GetById(meeting.Id)!.SummaryMarkdown);
        }
        using var timeout = new HttpClient(new StubHttpHandler(_ => throw new TaskCanceledException("Synthetic provider timeout")));
        using (var server = new LocalWebApiServer(store, repo, recorder, new LlmService(timeout), new SttService(timeout), new LocalWhisperManager(_tempRoot), _ => null))
        {
            server.Start();
            using var client = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
            client.DefaultRequestHeaders.Add("X-MeetingAI-Session", new Uri(server.LaunchUrl).Fragment.Split('=')[1]);
            var id = await Start(client);
            Assert.Equal("failed", await Result(client, id));
            Assert.Equal(MeetingStatus.Error, repo.GetById(meeting.Id)!.Status);
            Assert.Equal("Bản cũ", repo.GetById(meeting.Id)!.FullTranscript);
        }
    }

    [Fact]
    public async Task QuickGuide_CompletionPersistsAndCannotBeResetByStaleSettings()
    {
        var store = new SettingsStore(_tempRoot);
        var stale = store.GetSnapshot();
        Assert.False(stale.QuickGuideCompleted);
        var repo = new MeetingRepository(_tempRoot);
        using var recorder = new DummyRecorder();
        using var server = new LocalWebApiServer(store, repo, recorder, new LlmService(), new SttService(),
            new LocalWhisperManager(_tempRoot), _ => null);
        server.Start();
        using var anonymous = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync("/api/settings/quick-guide-complete", null)).StatusCode);
        using var client = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        client.DefaultRequestHeaders.Add("X-MeetingAI-Session", new Uri(server.LaunchUrl).Fragment.Split('=')[1]);
        (await client.PostAsync("/api/settings/quick-guide-complete", null)).EnsureSuccessStatusCode();
        Assert.True(store.GetSnapshot().QuickGuideCompleted);
        Assert.True(new SettingsStore(_tempRoot).GetSnapshot().QuickGuideCompleted);
        stale.Theme = "light";
        store.Save(stale);
        Assert.True(new SettingsStore(_tempRoot).GetSnapshot().QuickGuideCompleted);
        Assert.Equal("light", store.GetSnapshot().Theme);
        (await client.PostAsync("/api/settings/quick-guide-complete", null)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task LocalWebApiServer_SecurityLiveGainsUploadGuardAndAtomicUpdatesWorkEndToEnd()
    {
        var store = new SettingsStore(_tempRoot);
        var repo = new MeetingRepository(_tempRoot);
        using var recorder = new DummyRecorder();
        var llm = new LlmService();
        var stt = new SttService();
        var whisper = new LocalWhisperManager(_tempRoot);

        using var server = new LocalWebApiServer(
            store, repo, recorder, llm, stt, whisper,
            path => path == "index.html" ? (Encoding.UTF8.GetBytes("<h1>MeetingAI</h1>"), "text/html") : null);
        server.Start();

        using var client = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        client.DefaultRequestHeaders.Add("X-MeetingAI-Session", new Uri(server.LaunchUrl).Fragment.Split('=')[1]);

        // Anonymous localhost requests must never expose stored settings or start recording.
        using var anonymous = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync("/api/recorder/start", new StringContent("{}"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync("/api/session", null)).StatusCode);
        // Session cookie is restricted to media/export GET, not settings or mutations.
        var session = await client.PostAsync("/api/session", null);
        session.EnsureSuccessStatusCode();
        Assert.Contains(session.Headers.GetValues("Set-Cookie"), v => v.Contains("HttpOnly") && v.Contains("SameSite=Strict"));
        var media = repo.Save(new MeetingRecord { Title = "Media test" });
        using var mediaOnly = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        mediaOnly.DefaultRequestHeaders.Add("Cookie", session.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);
        Assert.Equal(HttpStatusCode.OK, (await mediaOnly.GetAsync($"/api/meetings/{media.Id}/export?format=txt")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await mediaOnly.GetAsync("/api/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await mediaOnly.DeleteAsync($"/api/meetings/{media.Id}")).StatusCode);
        using var unrelatedLoopback = new HttpRequestMessage(HttpMethod.Get, "/api/settings");
        unrelatedLoopback.Headers.Add("Sec-Fetch-Site", "same-site");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(unrelatedLoopback)).StatusCode);
        // 1. CSRF / Cross-Origin protection check
        using var evilReq = new HttpRequestMessage(HttpMethod.Get, "/api/settings");
        evilReq.Headers.Add("Origin", "https://evil-site.example");
        var evilResp = await client.SendAsync(evilReq);
        Assert.Equal(HttpStatusCode.Forbidden, evilResp.StatusCode);

        // 2. Upload extension allowlist check (.exe rejected with HTTP 400)
        using var badUpload = new HttpRequestMessage(HttpMethod.Post, "/api/meetings/import-upload")
        {
            Content = new ByteArrayContent(new byte[] { 1, 2, 3, 4 })
        };
        badUpload.Headers.Add("X-File-Name", "malware.exe");
        var badUploadResp = await client.SendAsync(badUpload);
        Assert.Equal(HttpStatusCode.BadRequest, badUploadResp.StatusCode);

        var beforeUpload = Directory.GetFiles(repo.RecordingsDirectory).Length;
        using var emptyUpload = new HttpRequestMessage(HttpMethod.Post, "/api/meetings/import-upload")
        { Content = new ByteArrayContent(Array.Empty<byte>()) };
        emptyUpload.Headers.Add("X-File-Name", "empty.wav");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(emptyUpload)).StatusCode);
        Assert.Equal(beforeUpload, Directory.GetFiles(repo.RecordingsDirectory).Length);
        // Malformed nonempty WAV also needs cleanup before reporting HTTP 400.
        using var malformed = new HttpRequestMessage(HttpMethod.Post, "/api/meetings/import-upload") { Content = new ByteArrayContent(new byte[]{1,2,3,4}) };
        malformed.Headers.Add("X-File-Name", "broken.wav");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(malformed)).StatusCode);
        Assert.Equal(beforeUpload, Directory.GetFiles(repo.RecordingsDirectory).Length);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/settings", new StringContent("{broken", Encoding.UTF8, "application/json"))).StatusCode);
        // 3. Live gain updates
        var gainResp = await client.PostAsync("/api/recorder/gains",
            new StringContent("""{"systemGain":1.4,"micGain":0.8}""", Encoding.UTF8, "application/json"));
        gainResp.EnsureSuccessStatusCode();
        Assert.Equal(1.4f, recorder.LastSysGain, 2);
        Assert.Equal(0.8f, recorder.LastMicGain, 2);

        // 4. Create meeting + edit transcript -> verifies segments stay synchronized!
        var createResp = await client.PostAsync("/api/meetings/create-text",
            new StringContent("""{"title":"Họp Test API","transcript":"[00:00] Xin chào\n[00:10] Nội dung cũ"}""", Encoding.UTF8, "application/json"));
        createResp.EnsureSuccessStatusCode();
        var createdBody = await createResp.Content.ReadAsStringAsync();
        Assert.Contains("Họp Test API", createdBody);

        var meetings = repo.ListAll();
        var id = meetings[0].Id;
        Assert.Equal(2, meetings[0].Segments.Count);

        var editResp = await client.PutAsync($"/api/meetings/{id}",
            new StringContent("""{"fullTranscript":"[00:00] Xin chào\n[00:15] Nội dung đã sửa mới","notes":"Ghi chú test"}""", Encoding.UTF8, "application/json"));
        editResp.EnsureSuccessStatusCode();

        // 5. Atomic Update preserves user's Notes while updating Summary separately
        repo.Update(id, m =>
        {
            m.SummaryMarkdown = "## Tóm tắt AI";
            m.ChatHistory.Add(new MeetingChatMessage { Role = "user", Content = "Hỏi thử" });
        });
        var updated = repo.GetById(id)!;
        Assert.Equal("Ghi chú test", updated.Notes);
        Assert.Equal("## Tóm tắt AI", updated.SummaryMarkdown);
        Assert.Single(updated.ChatHistory);
        Assert.Equal(2, updated.Segments.Count);
        Assert.Equal(15, updated.Segments[1].StartSeconds);
        Assert.Equal("Nội dung đã sửa mới", updated.Segments[1].Text);

        // 6. Active job check & Clear Chat History endpoint
        var activeJobJson = await client.GetStringAsync($"/api/meetings/{id}/active-job");
        Assert.Contains("\"active\":false", activeJobJson);

        var clearChatResp = await client.DeleteAsync($"/api/meetings/{id}/chat");
        clearChatResp.EnsureSuccessStatusCode();
        Assert.Empty(repo.GetById(id)!.ChatHistory);

        // 7. 0-byte audio file must return 204 instead of crashing Math.Clamp(0,0,-1)
        var emptyWav = Path.Combine(repo.RecordingsDirectory, "empty.wav");
        File.WriteAllBytes(emptyWav, Array.Empty<byte>());
        var emptyMeeting = repo.Save(new MeetingRecord { Title = "Empty Audio", AudioFilePath = emptyWav });
        var emptyAudioResp = await client.GetAsync($"/api/meetings/{emptyMeeting.Id}/audio");
        Assert.Equal(HttpStatusCode.NoContent, emptyAudioResp.StatusCode);

        // 8. Out-of-bounds Range header must return 416
        var validWav = Path.Combine(repo.RecordingsDirectory, "valid.wav");
        WavUtils.Write16kMonoPcmWav(validWav, new float[1600]);
        var validMeeting = repo.Save(new MeetingRecord { Title = "Valid Audio", AudioFilePath = validWav });
        using var badRangeReq = new HttpRequestMessage(HttpMethod.Get, $"/api/meetings/{validMeeting.Id}/audio");
        badRangeReq.Headers.Add("Range", "bytes=9999999-");
        var badRangeResp = await client.SendAsync(badRangeReq);
        Assert.Equal(HttpStatusCode.RequestedRangeNotSatisfiable, badRangeResp.StatusCode);
    }

    [Fact]
    public void WavUtils_IsLikelySilentWav_DistinguishesSilentFromAudible()
    {
        var silentPath = Path.Combine(_tempRoot, "silent.wav");
        var loudPath = Path.Combine(_tempRoot, "loud.wav");

        WavUtils.Write16kMonoPcmWav(silentPath, new float[16000]);
        var tone = Enumerable.Range(0, 16000).Select(i => MathF.Sin(2f * MathF.PI * 440f * i / 16000f) * 0.25f).ToArray();
        WavUtils.Write16kMonoPcmWav(loudPath, tone);

        Assert.True(WavUtils.IsLikelySilentWav(silentPath));
        Assert.False(WavUtils.IsLikelySilentWav(loudPath));
    }

    [Fact]
    public void ExportService_RendersOrderedListBlockquoteAndHr_AndWhisperManagerDeletesModel()
    {
        var rec = new MeetingRecord
        {
            Title = "Markdown Rich Test",
            SummaryMarkdown = "1. Bước một\n2. Bước hai\n\n> Ghi chú quan trọng\n\n---"
        };
        var html = ExportService.Export(rec, "doc").Content;
        Assert.Contains("<ol>", html);
        Assert.Contains("<blockquote>Ghi chú quan trọng</blockquote>", html);
        Assert.Contains("<hr/>", html);

        var mgr = new LocalWhisperManager(_tempRoot);
        var fakeModel = Path.Combine(mgr.ModelsDirectory, "ggml-tiny.bin");
        File.WriteAllBytes(fakeModel, new byte[2 * 1024 * 1024]); // >1MB so catalog marks downloaded
        Assert.True(mgr.GetCatalog().First(m => m.Id == "tiny").IsDownloaded);
        Assert.True(mgr.DeleteModel("tiny"));
        Assert.False(File.Exists(fakeModel));
    }

    [Fact]
    public async Task LocalWebApiServer_DefaultSettingsSummarizeAndChatOfflineWithoutApiKey()
    {
        var store = new SettingsStore(_tempRoot);
        var repo = new MeetingRepository(_tempRoot);
        using var recorder = new DummyRecorder();
        var llm = new LlmService();
        var stt = new SttService();
        var whisper = new LocalWhisperManager(_tempRoot);

        // Fresh default settings must default to OfflineBuiltIn (no API key needed)
        Assert.Equal(LlmProviderType.OfflineBuiltIn, store.GetSnapshot().ActiveLlmProvider);

        using var server = new LocalWebApiServer(
            store, repo, recorder, llm, stt, whisper,
            _ => null);
        server.Start();

        using var client = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        client.DefaultRequestHeaders.Add("X-MeetingAI-Session", new Uri(server.LaunchUrl).Fragment.Split('=')[1]);

        // Bootstrap exposes isLocal metadata
        var bootstrapJson = await client.GetStringAsync("/api/bootstrap");
        Assert.Contains("\"isLocal\":true", bootstrapJson);
        Assert.Contains("OfflineBuiltIn", bootstrapJson);

        // Create a text meeting
        var createResp = await client.PostAsync("/api/meetings/create-text",
            new StringContent("""{"title":"Họp Nhanh Không API","transcript":"[00:00] Anh Nam: Hôm nay chốt kế hoạch marketing tháng 6.\n[00:25] Chị Hoa: Em sẽ phụ trách gửi proposal trước thứ 5.\n[00:50] Anh Nam: Lưu ý rủi ro ngân sách quảng cáo có thể tăng 15%."}""", Encoding.UTF8, "application/json"));
        createResp.EnsureSuccessStatusCode();
        var meetingId = repo.ListAll()[0].Id;

        // Summarize with default provider (no API key configured anywhere!)
        var sumResp = await client.PostAsync($"/api/meetings/{meetingId}/summarize",
            new StringContent("""{"templateId":"standard"}""", Encoding.UTF8, "application/json"));
        sumResp.EnsureSuccessStatusCode();

        // Poll until summary is persisted
        MeetingRecord? done = null;
        for (int i = 0; i < 40; i++)
        {
            await Task.Delay(100);
            var rec = repo.GetById(meetingId);
            if (!string.IsNullOrWhiteSpace(rec?.SummaryMarkdown))
            {
                done = rec;
                break;
            }
        }
        Assert.NotNull(done);
        Assert.Contains("Action Items", done!.SummaryMarkdown);
        Assert.Contains("Nội bộ Offline", done.SummaryProviderUsed);

        // Chat offline about the meeting
        var chatResp = await client.PostAsync($"/api/meetings/{meetingId}/chat",
            new StringContent("""{"question":"Ai phụ trách gửi proposal?"}""", Encoding.UTF8, "application/json"));
        chatResp.EnsureSuccessStatusCode();
        var chatBody = await chatResp.Content.ReadAsStringAsync();
        Assert.Contains("Chị Hoa", chatBody);
    }

    [Fact]
    public async Task SttService_GeminiAudio_SkipsThoughtPartsAndReportsSafetyBlockCleanly()
    {
        var wavPath = Path.Combine(_tempRoot, "gemini_thought.wav");
        WavUtils.Write16kMonoPcmWav(wavPath, new float[16000]);

        var thoughtHandler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""
                {
                  "candidates": [{
                    "content": {
                      "parts": [
                        { "thought": true, "text": "Internal reasoning that must never leak" },
                        { "text": "[00:00] Xin chào cả nhóm." }
                      ]
                    }
                  }]
                }
                """, Encoding.UTF8, "application/json")
        });

        var settings = new AppSettings { ActiveSttProvider = SttProviderType.GeminiAudio, SttLanguage = "vi" };
        settings.GetProviderConfig(LlmProviderType.Gemini).ApiKey = "AIza-test";
        var stt = new SttService(new HttpClient(thoughtHandler));
        var res = await stt.TranscribeAsync(wavPath, settings);
        Assert.DoesNotContain("Internal reasoning", res.FullText);
        Assert.Contains("Xin chào cả nhóm.", res.FullText);

        var blockedHandler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""
                { "candidates": [{ "finishReason": "SAFETY" }] }
                """, Encoding.UTF8, "application/json")
        });
        var blockedStt = new SttService(new HttpClient(blockedHandler));
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => blockedStt.TranscribeAsync(wavPath, settings));
        Assert.Contains("SAFETY", ex.Message);
    }

    private sealed class OfflineModelFactAttribute : FactAttribute
    {
        public OfflineModelFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEETINGAI_TEST_WHISPER_MODEL")) ||
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEETINGAI_TEST_SPEECH_WAV")))
                Skip = "Real model + synthetic speech fixture are prepared by the dedicated CI step.";
        }
    }

    private sealed class ScriptedWhisperRunner : IWhisperChunkRunner
    {
        public int Calls { get; private set; }
        public int FailOn { get; init; }
        public Task<List<WhisperChunkSegment>> RunAsync(WhisperChunkRequest request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Assert.True(SttService.CanUseNativePcmDirectly(request.AudioPath));
            if (++Calls == FailOn) throw new InvalidOperationException("Synthetic worker exit");
            return Task.FromResult(new List<WhisperChunkSegment> { new(0, 0.5, "Verified test words", "en") });
        }
    }

    [Fact]
    public async Task IsolatedWhisperWorkerFailure_PreservesCheckpointAndResumes()
    {
        var wav = Path.Combine(_tempRoot, "original.wav");
        WavUtils.Write16kMonoPcmWav(wav, new float[301 * 16000]);
        var before = System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(wav));
        var model = Path.Combine(_tempRoot, "synthetic-model.bin");
        File.WriteAllBytes(model, new byte[] { 1, 2, 3 });
        var settings = new AppSettings { ActiveSttProvider = SttProviderType.LocalWhisper, LocalWhisperModelPath = model, SttLanguage = "en" };
        string progressPath = Path.Combine(_tempRoot, "progress.json");
        var faulting = new ScriptedWhisperRunner { FailOn = 2 };
        var sut = new SttService(localRunner: faulting);
        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.TranscribeAsync(wav, settings, checkpointPath: progressPath));
        string fingerprint = await SpeechCheckpoint.GetFingerprintAsync(wav, model, "en", settings.SttInitialPrompt, CancellationToken.None);
        var partial = SpeechCheckpoint.Load(progressPath, fingerprint, 2);
        Assert.Equal(1, partial.CompletedChunks);
        Assert.Single(partial.Segments);
        var retry = new ScriptedWhisperRunner();
        var result = await new SttService(localRunner: retry).TranscribeAsync(wav, settings, checkpointPath: progressPath);
        Assert.Equal(1, retry.Calls);
        Assert.Equal(2, result.Segments.Count);
        Assert.Contains(result.Segments, seg => seg.StartSeconds == 300);
        Assert.Equal(2, SpeechCheckpoint.Load(progressPath, fingerprint, 2).CompletedChunks);
        Assert.Equal(before, System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(wav)));
    }

    [Fact]
    public void ConstantPcmInterval_FlagsSilenceButNotVeryQuietFluctuatingSpeech()
    {
        var path = Path.Combine(_tempRoot, "signal.wav");
        var samples = new float[16000 * 4];
        for (int i = 0; i < 16000; i++) samples[i] = (float)(0.0002 * Math.Sin(i * 0.05));
        WavUtils.Write16kMonoPcmWav(path, samples);
        var original = File.ReadAllBytes(path);
        Assert.False(WavUtils.HasConstantPcmInterval(path, 0, 0.9));
        Assert.False(WavUtils.HasConstantPcmInterval(path, 1, 1.2)); // timing padding
        Assert.True(WavUtils.HasConstantPcmInterval(path, 2, 3));
        Assert.False(WavUtils.HasConstantPcmInterval(path, double.NaN, 3));
        Assert.Equal(original, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task SilentWhisperOutput_IsRetainedForReviewEvenWhenModelIsConfident()
    {
        var wav = Path.Combine(_tempRoot, "silence.wav");
        WavUtils.Write16kMonoPcmWav(wav, new float[16000]);
        var model = Path.Combine(_tempRoot, "synthetic-model.bin");
        File.WriteAllBytes(model, new byte[] { 1, 2, 3 });
        var settings = new AppSettings { ActiveSttProvider = SttProviderType.LocalWhisper, LocalWhisperModelPath = model, SttLanguage = "en" };
        var result = await new SttService(localRunner: new ScriptedWhisperRunner()).TranscribeAsync(wav, settings);
        var segment = Assert.Single(result.Segments);
        Assert.True(segment.NeedsReview);
        Assert.Contains("Verified test words", result.FullText);
        var meeting = new MeetingRecord { FullTranscript = result.FullText, Segments = result.Segments };
        Assert.True(string.IsNullOrWhiteSpace(MeetingEvidence.UsableTranscript(meeting)));
    }

    [Fact]
    public async Task GeminiAudio_PreservesWrappedReviewAndRejectsTruncatedTranscript()
    {
        var wav = Path.Combine(_tempRoot, "gemini.wav");
        WavUtils.Write16kMonoPcmWav(wav, new float[16000 * 4]);
        var settings = new AppSettings { ActiveSttProvider = SttProviderType.GeminiAudio, SttLanguage = "vi" };
        settings.GetProviderConfig(LlmProviderType.Gemini).ApiKey = "AIza-test";
        var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""
                {"candidates":[{"finishReason":"STOP","content":{"parts":[{"text":"[00:00] Nội dung một.\nKhông rõ dòng tiếp.\n[00:03] Nội dung hai."}]}}]}
                """, Encoding.UTF8, "application/json")
        });
        var result = await new SttService(new HttpClient(handler)).TranscribeAsync(wav, settings);
        Assert.Equal(2, result.Segments.Count);
        Assert.True(result.Segments[0].NeedsReview);
        Assert.False(result.Segments[1].NeedsReview);
        Assert.Contains("Không rõ dòng tiếp.", result.FullText);
        var truncated = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""
                {"candidates":[{"finishReason":"MAX_TOKENS","content":{"parts":[{"text":"[00:00] Bản ghi chưa đầy đủ."}]}}]}
                """, Encoding.UTF8, "application/json")
        });
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new SttService(new HttpClient(truncated)).TranscribeAsync(wav, settings));
        Assert.Contains("MAX_TOKENS", ex.Message);
    }

    [Fact]
    public async Task AllReviewSegments_BlockSummaryThroughApiAndPreservePreviousDraft()
    {
        var store = new SettingsStore(_tempRoot);
        store.Update(s => { s.ActiveLlmProvider = LlmProviderType.OfflineBuiltIn; });
        var repo = new MeetingRepository(_tempRoot);
        var meeting = repo.Save(new MeetingRecord {
            Title = "Review pending", FullTranscript = "[00:00] [Cần xác minh] Unknown quantity",
            Segments = new() { new() { StartSeconds = 0, EndSeconds = 2, Text = "Unknown quantity", NeedsReview = true } },
            SummaryMarkdown = "Previous draft", SummaryNeedsReview = true
        });
        using var recorder = new DummyRecorder();
        using var server = new LocalWebApiServer(store, repo, recorder, new LlmService(), new SttService(), new LocalWhisperManager(_tempRoot), _ => null);
        server.Start();
        using var client = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        client.DefaultRequestHeaders.Add("X-MeetingAI-Session", new Uri(server.LaunchUrl).Fragment.Split('=')[1]);
        using var request = await client.PostAsync($"/api/meetings/{meeting.Id}/summarize", new StringContent("""{"provider":"OfflineBuiltIn"}""", Encoding.UTF8, "application/json"));
        request.EnsureSuccessStatusCode();
        using var response = System.Text.Json.JsonDocument.Parse(await request.Content.ReadAsStringAsync());
        string id = response.RootElement.GetProperty("job").GetProperty("jobId").GetString()!;
        string state = "";
        for (int i = 0; i < 100; i++)
        {
            await Task.Delay(50);
            using var result = System.Text.Json.JsonDocument.Parse(await client.GetStringAsync($"/api/jobs/{id}"));
            state = result.RootElement.GetProperty("job").GetProperty("state").GetString()!;
            if (state != "running") break;
        }
        Assert.Equal("failed", state);
        var done = repo.GetById(meeting.Id)!;
        Assert.Equal("Previous draft", done.SummaryMarkdown);
        Assert.True(done.SummaryNeedsReview);
        Assert.Contains("Unknown quantity", done.FullTranscript);
    }

    private sealed class TemporaryHistoryLossRunner(Action beforeReturn) : IWhisperChunkRunner
    {
        public int Calls { get; private set; }
        public Task<List<WhisperChunkSegment>> RunAsync(WhisperChunkRequest request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Calls++;
            beforeReturn();
            return Task.FromResult(new List<WhisperChunkSegment> { new(0, 0.5, "Test transcript", "en") });
        }
    }

    [Fact]
    public async Task TranscriptCommitFailure_KeepsCheckpointAndAllowsRetry()
    {
        var wav = Path.Combine(_tempRoot, "original.wav");
        WavUtils.Write16kMonoPcmWav(wav, Enumerable.Range(0, 16000).Select(i => (float)(0.02 * Math.Sin(i * 0.03))).ToArray());
        byte[] original = File.ReadAllBytes(wav);
        var model = Path.Combine(_tempRoot, "fake.bin");
        File.WriteAllBytes(model, new byte[] { 1, 2, 3 });
        var store = new SettingsStore(_tempRoot);
        store.Update(s => { s.ActiveSttProvider = SttProviderType.LocalWhisper; s.LocalWhisperModelPath = model; s.SttLanguage = "en"; });
        var repo = new MeetingRepository(_tempRoot);
        var meeting = repo.Save(new MeetingRecord { AudioFilePath = wav, FullTranscript = "Previous transcript", SummaryMarkdown = "Previous draft" });
        var checkpoint = repo.GetSpeechCheckpointPath(meeting.Id);
        var history = checkpoint[..^".speech-progress".Length];
        var held = history + ".held";
        var runner = new TemporaryHistoryLossRunner(() => File.Move(history, held));
        using var recorder = new DummyRecorder();
        using var server = new LocalWebApiServer(store, repo, recorder, new LlmService(), new SttService(localRunner: runner), new LocalWhisperManager(_tempRoot), _ => null);
        server.Start();
        using var client = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        client.DefaultRequestHeaders.Add("X-MeetingAI-Session", new Uri(server.LaunchUrl).Fragment.Split('=')[1]);
        async Task<string> Run()
        {
            using var req = await client.PostAsync($"/api/meetings/{meeting.Id}/transcribe", new StringContent("""{"sttProvider":"LocalWhisper"}""", Encoding.UTF8, "application/json"));
            req.EnsureSuccessStatusCode();
            using var body = System.Text.Json.JsonDocument.Parse(await req.Content.ReadAsStringAsync());
            string id = body.RootElement.GetProperty("job").GetProperty("jobId").GetString()!;
            for (int i = 0; i < 100; i++)
            {
                await Task.Delay(50);
                using var progress = System.Text.Json.JsonDocument.Parse(await client.GetStringAsync($"/api/jobs/{id}"));
                var state = progress.RootElement.GetProperty("job").GetProperty("state").GetString()!;
                if (state != "running") return state;
            }
            return "timeout";
        }
        try
        {
            Assert.Equal("failed", await Run());
            Assert.True(File.Exists(checkpoint));
            Assert.True(File.Exists(held));
        }
        finally { if (File.Exists(held)) File.Move(held, history); }
        Assert.Equal("Previous transcript", repo.GetById(meeting.Id)!.FullTranscript);
        Assert.Equal("completed", await Run());
        Assert.Equal(1, runner.Calls); // reuse committed recognition checkpoint
        var saved = repo.GetById(meeting.Id)!;
        Assert.Contains("Test transcript", saved.FullTranscript);
        Assert.Equal("Previous draft", saved.SummaryMarkdown);
        Assert.True(saved.SummaryNeedsReview);
        Assert.Equal(original, File.ReadAllBytes(wav));
    }

    private sealed class PipelineRetryHandler(bool cancelFirst) : HttpMessageHandler
    {
        public int Calls;
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            var call=Interlocked.Increment(ref Calls);
            Assert.Contains(":generateContent",request.RequestUri!.AbsolutePath);
            var json=await request.Content!.ReadAsStringAsync(ct);
            Assert.DoesNotContain("inlineData",json);
            Assert.DoesNotContain("fileData",json);
            if(call==1)
            {
                Entered.TrySetResult();
                if(cancelFirst) await Task.Delay(Timeout.Infinite,ct);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content=new StringContent("""{"candidates":[{"finishReason":"MAX_TOKENS","content":{"parts":[{"text":"Incomplete"}]}}]}""") };
            }
            Assert.Contains("EDITED_EVIDENCE",json);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content=new StringContent("""{"candidates":[{"finishReason":"STOP","content":{"parts":[{"text":"Verified retry minutes"}]}}]}""") };
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PipelineSummaryRetry_PreservesCommittedEditedTranscript_NoRepeatedStt(bool cancelFirst)
    {
        var store=new SettingsStore(_tempRoot,true);
        var repo=new MeetingRepository(_tempRoot,true);
        var wav=repo.CreateRecordingFilePath("retry-fixture");
        WavUtils.Write16kMonoPcmWav(wav,Enumerable.Range(0,48000).Select(i=>(float)(.04*Math.Sin(i*.03))).ToArray());
        byte[] original=File.ReadAllBytes(wav);
        var model=Path.Combine(_tempRoot,"fixture.bin");File.WriteAllBytes(model,new byte[]{1,2,3});
        store.Update(s=>{s.LocalWhisperModelPath=model;s.ActiveSttProvider=SttProviderType.LocalWhisper;s.SttLanguage="en";
            s.GetProviderConfig(LlmProviderType.Gemini).ApiKey="fixture";});
        var m=repo.Save(new MeetingRecord{AudioFilePath=wav,DurationSeconds=3,SummaryMarkdown="Old draft"});
        var runner=new TemporaryHistoryLossRunner(()=>{});
        using var handler=new PipelineRetryHandler(cancelFirst);
        using var http=new HttpClient(handler);
        using var recorder=new DummyRecorder();
        using var native=new LocalWebApiServer(store,repo,recorder,new LlmService(http),new SttService(localRunner:runner),new LocalWhisperManager(_tempRoot),_=>null,inProcessOnly:true);
        string path=$"/api/meetings/{m.Id}";
        async Task<string> Start(string action,string sttProvider)
        {
            var reply=await native.InvokeNativeAsync("POST",path+"/"+action,new{provider="Gemini",model="gemini-2.5-flash",sttProvider});
            return reply.GetProperty("job").GetProperty("jobId").GetString()!;
        }
        async Task<JobStatus> Wait(string id)
        {
            for(int i=0;i<250;i++){var j=native.GetNativeJobStatus(id)!;if(j.State!="running"&&!native.HasNativeJobs)return j;await Task.Delay(25);}
            throw new TimeoutException("Pipeline fixture did not finish");
        }
        string first=await Start("pipeline","LocalWhisper");
        await handler.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        if(cancelFirst) await native.InvokeNativeAsync("POST",$"/api/jobs/{first}/cancel");
        Assert.Equal(cancelFirst?"cancelled":"failed",(await Wait(first)).State);
        var saved=repo.GetById(m.Id)!;
        Assert.True(saved.CanResumePipelineSummary());Assert.Contains("Test transcript",saved.FullTranscript);Assert.Equal("Old draft",saved.SummaryMarkdown);
        Assert.Equal(1,runner.Calls);Assert.Equal(1,handler.Calls);
        // Durable recovery survives application restart; review/edits are not lost on retry.
        repo.Update(m.Id,x=>x.Status=MeetingStatus.Summarizing);
        Assert.Equal(1,repo.RecoverInterruptedAiJobs());
        Assert.True(new MeetingRepository(_tempRoot,true).GetById(m.Id)!.CanResumePipelineSummary());
        await native.InvokeNativeAsync("PUT",path,new{fullTranscript="EDITED_EVIDENCE corrected words",expectedFullTranscript=saved.FullTranscript});
        // Explicitly changing STT selection cannot trigger a hidden second audio send during summary resume.
        var retry=await Wait(await Start("pipeline","OpenAIWhisper"));
        Assert.Equal("summarize",retry.Type);Assert.Equal("completed",retry.State);
        var done=repo.GetById(m.Id)!;Assert.False(done.PipelineSummaryPending);
        Assert.Equal("EDITED_EVIDENCE corrected words",done.FullTranscript);Assert.Contains("Verified retry minutes",done.SummaryMarkdown);
        Assert.Equal(1,runner.Calls);Assert.Equal(2,handler.Calls);Assert.Equal(original,File.ReadAllBytes(wav));
        var fresh=await Wait(await Start("transcribe","LocalWhisper"));
        Assert.Equal("transcribe",fresh.Type);Assert.Equal("completed",fresh.State);
        Assert.Equal(2,runner.Calls);Assert.Equal(2,handler.Calls);Assert.False(repo.GetById(m.Id)!.PipelineSummaryPending);
    }

    private sealed class ReviewWhisperRunner : IWhisperChunkRunner
    {
        public Task<List<WhisperChunkSegment>> RunAsync(WhisperChunkRequest request, CancellationToken ct)
            => Task.FromResult(new List<WhisperChunkSegment> {
                new(0, 1, "Minh will send the project report Friday.", "en"),
                new(1, 2, "UNVERIFIED_9999 approved all quantities.", "en", NeedsReview: true)
            });
    }

    [Fact]
    public async Task FlaggedSpeech_IsRetainedButNotPromotedToSummaryOrQuestionAnswer()
    {
        string wav = Path.Combine(_tempRoot, "review.wav"), model = Path.Combine(_tempRoot, "fake.bin");
        var reviewSamples = new float[48000];
        for (int i = 0; i < 16000; i++) reviewSamples[i] = (float)(0.02 * Math.Sin(i * 0.03));
        WavUtils.Write16kMonoPcmWav(wav, reviewSamples);
        File.WriteAllBytes(model, new byte[] { 1, 2, 3 });
        var store = new SettingsStore(_tempRoot);
        store.Update(s => { s.ActiveSttProvider = SttProviderType.LocalWhisper; s.ActiveLlmProvider = LlmProviderType.OfflineBuiltIn; s.LocalWhisperModelPath = model; s.SttLanguage = "en"; });
        var repo = new MeetingRepository(_tempRoot);
        var meeting = repo.Save(new MeetingRecord { Title = "Synthetic review", AudioFilePath = wav, DurationSeconds = 3 });
        using var recorder = new DummyRecorder();
        using var server = new LocalWebApiServer(store, repo, recorder, new LlmService(), new SttService(localRunner: new ReviewWhisperRunner()), new LocalWhisperManager(_tempRoot), _ => null);
        server.Start();
        using var client = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        client.DefaultRequestHeaders.Add("X-MeetingAI-Session", new Uri(server.LaunchUrl).Fragment.Split('=')[1]);
        using var request = await client.PostAsync($"/api/meetings/{meeting.Id}/pipeline", new StringContent("""{"provider":"OfflineBuiltIn"}""", Encoding.UTF8, "application/json"));
        request.EnsureSuccessStatusCode();
        using var response = System.Text.Json.JsonDocument.Parse(await request.Content.ReadAsStringAsync());
        string id = response.RootElement.GetProperty("job").GetProperty("jobId").GetString()!;
        string state = "";
        for (int i = 0; i < 100; i++)
        {
            await Task.Delay(50);
            using var result = System.Text.Json.JsonDocument.Parse(await client.GetStringAsync($"/api/jobs/{id}"));
            state = result.RootElement.GetProperty("job").GetProperty("state").GetString()!;
            if (state != "running") break;
        }
        Assert.Equal("completed", state);
        var done = repo.GetById(meeting.Id)!;
        Assert.Contains("UNVERIFIED_9999", done.FullTranscript);
        Assert.True(done.Segments[1].NeedsReview);
        Assert.DoesNotContain("UNVERIFIED_9999", done.SummaryMarkdown);
        Assert.Contains("Biên bản tạm", done.SummaryMarkdown);
        Assert.True(done.SummaryNeedsReview);
        Assert.DoesNotContain("approved all quantities", LocalExtractiveSummarizer.AnswerQuestionOffline(done, "What quantities approved?"));
        done.Segments[1].NeedsReview = false;
        Assert.Contains("UNVERIFIED_9999", MeetingEvidence.UsableTranscript(done));
        foreach (var segment in done.Segments) segment.NeedsReview = true;
        Assert.True(string.IsNullOrWhiteSpace(MeetingEvidence.UsableTranscript(done)));
    }

    [OfflineModelFact]
    public async Task OfflinePipelineRealModel_TranscribesAndSummarizesWithoutHttp()
    {
        var model = Environment.GetEnvironmentVariable("MEETINGAI_TEST_WHISPER_MODEL");
        var audio = Environment.GetEnvironmentVariable("MEETINGAI_TEST_SPEECH_WAV");
        Assert.True(File.Exists(model), "Verified real Whisper model required");
        Assert.True(File.Exists(audio), "Synthetic speech fixture required");
        var store = new SettingsStore(_tempRoot);
        store.Update(s =>
        {
            s.ActiveLlmProvider = LlmProviderType.OfflineBuiltIn;
            s.ActiveSttProvider = SttProviderType.OpenAIWhisper; // Old saved cloud choice must not leak audio.
            s.LocalWhisperModelPath = model!;
            s.SttLanguage = "auto";
            s.SummaryLanguage = "en";
            s.SttInitialPrompt = string.Empty;
        });
        var calls = 0;
        using var fakeHttp = new HttpClient(new StubHttpHandler(_ => { Interlocked.Increment(ref calls); throw new InvalidOperationException("External requests forbidden"); }));
        var repo = new MeetingRepository(_tempRoot);
        var record = repo.Save(new MeetingRecord { Title = "Synthetic meeting", AudioFilePath = audio!, DurationSeconds = WavUtils.GetDurationSeconds(audio!) });
        using var recorder = new DummyRecorder();
        using var server = new LocalWebApiServer(store, repo, recorder, new LlmService(fakeHttp), new SttService(fakeHttp), new LocalWhisperManager(_tempRoot), _ => null);
        server.Start();
        using var client = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        client.DefaultRequestHeaders.Add("X-MeetingAI-Session", new Uri(server.LaunchUrl).Fragment.Split('=')[1]);
        using var request = await client.PostAsync($"/api/meetings/{record.Id}/summarize", new StringContent("""{"provider":"OfflineBuiltIn"}""", Encoding.UTF8, "application/json"));
        request.EnsureSuccessStatusCode();
        using var response = System.Text.Json.JsonDocument.Parse(await request.Content.ReadAsStringAsync());
        var jobId = response.RootElement.GetProperty("job").GetProperty("jobId").GetString();
        Assert.Equal("pipeline", response.RootElement.GetProperty("job").GetProperty("type").GetString());
        string state = "", error = "";
        for (int i = 0; i < 300; i++)
        {
            await Task.Delay(1000);
            using var result = System.Text.Json.JsonDocument.Parse(await client.GetStringAsync($"/api/jobs/{jobId}"));
            var job = result.RootElement.GetProperty("job");
            state = job.GetProperty("state").GetString() ?? "";
            if (state != "running") { error = job.TryGetProperty("error", out var e) ? e.ToString() : ""; break; }
        }
        Assert.True(state == "completed", state + ": " + error);
        var done = repo.GetById(record.Id)!;
        Assert.Contains("Whisper Offline", done.SttEngineUsed);
        Assert.Contains("en", done.TranscriptLanguage, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(done.FullTranscript));
        Assert.Contains("project", done.FullTranscript, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(done.SummaryMarkdown));
        Assert.NotEmpty(done.Segments);
        Assert.Equal(0, calls);
    }

    [OfflineModelFact]
    public async Task OfflinePipelineRealModel_LongFileCancelsAfterFirstChunkThenResumesWithoutHttp()
    {
        var model = Environment.GetEnvironmentVariable("MEETINGAI_TEST_WHISPER_MODEL")!;
        var audio = Environment.GetEnvironmentVariable("MEETINGAI_TEST_SPEECH_WAV")!;
        var normalized = Path.Combine(_tempRoot, "speech16.wav");
        WavUtils.ConvertWavTo16kMono(audio, normalized);
        var header = WavUtils.ReadHeader(normalized)!;
        int count = checked((int)(header.DataLength / 2));
        int boundary = 16000 * 300; // exact production chunk boundary
        var samples = new float[boundary + count + 16000];
        using (var input = File.OpenRead(normalized))
        {
            input.Position = header.DataOffset;
            using var reader = new BinaryReader(input);
            for (int i = 0; i < count; i++)
            {
                float sample = reader.ReadInt16() / 32768f;
                samples[i] = sample;
                samples[boundary + i] = sample;
            }
        }
        var longAudio = Path.Combine(_tempRoot, "speech-long.wav");
        WavUtils.Write16kMonoPcmWav(longAudio, samples);
        var settings = new AppSettings { ActiveSttProvider = SttProviderType.LocalWhisper, LocalWhisperModelPath = model, SttLanguage = "en" };
        var checkpointPath = Path.Combine(_tempRoot, "speech-progress.json");
        int calls = 0;
        using var handler = new HttpClient(new StubHttpHandler(_ => { Interlocked.Increment(ref calls); throw new InvalidOperationException("External request forbidden"); }));
        var service = new SttService(handler);
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.TranscribeAsync(longAudio, settings, onProgress: s => { if (s.Contains("bắt đầu phần 2/2")) cancel.Cancel(); }, ct: cancel.Token, checkpointPath: checkpointPath));
        var fingerprint = await SpeechCheckpoint.GetFingerprintAsync(longAudio, model, settings.SttLanguage, settings.SttInitialPrompt, CancellationToken.None);
        var saved = SpeechCheckpoint.Load(checkpointPath, fingerprint, 2);
        Assert.Equal(1, saved.CompletedChunks);
        Assert.NotEmpty(saved.Segments);
        Assert.Contains(saved.Segments, s => s.Text.Contains("project", StringComparison.OrdinalIgnoreCase));
        var progress = new List<string>();
        var result = await service.TranscribeAsync(longAudio, settings, onProgress: progress.Add, checkpointPath: checkpointPath);
        Assert.Contains(progress, x => x.Contains("Tiếp tục từ phần 2/2"));
        Assert.DoesNotContain(progress, x => x.Contains("bắt đầu phần 1/2"));
        Assert.Contains(result.Segments, s => s.StartSeconds < 300 && s.Text.Contains("project", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Segments, s => s.StartSeconds >= 300 && s.Text.Contains("project", StringComparison.OrdinalIgnoreCase));
        Assert.All(result.Segments, s => Assert.InRange(s.EndSeconds, s.StartSeconds, WavUtils.GetDurationSeconds(longAudio) + 1));
        Assert.Equal(2, SpeechCheckpoint.Load(checkpointPath, fingerprint, 2).CompletedChunks);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task DirectGeminiNative_ExplicitConsentOneAudioCallPreservesTranscriptAndCheckpoint()
    {
        var store=new SettingsStore(_tempRoot,true);var repo=new MeetingRepository(_tempRoot,true);
        store.Update(s=>{s.ActiveSttProvider=SttProviderType.LocalWhisper;s.GetProviderConfig(LlmProviderType.Gemini).ApiKey="gemini-fixture";});
        var wav=repo.CreateRecordingFilePath("direct");WavUtils.Write16kMonoPcmWav(wav,new float[16000]);
        var record=repo.Save(new MeetingRecord{AudioFilePath=wav,DurationSeconds=1,FullTranscript="Original transcript",SummaryMarkdown="Old minutes",SttEngineUsed="Whisper fixture"});
        var checkpoint=repo.GetSpeechCheckpointPath(record.Id);File.WriteAllText(checkpoint,"original checkpoint");
        int calls=0;bool failure=false;
        using var http=new HttpClient(new StubHttpHandler(req=>{
            calls++;Assert.Equal("generativelanguage.googleapis.com",req.RequestUri!.Host);
            Assert.Equal("gemini-fixture",req.Headers.GetValues("x-goog-api-key").Single());
            Assert.Contains(":generateContent",req.RequestUri.AbsolutePath);
            var payload=req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            Assert.Contains("inlineData",payload);Assert.DoesNotContain("Original transcript",payload);
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(failure?
                """{"candidates":[{"finishReason":"MAX_TOKENS","content":{"parts":[{"text":"partial result"}]}}]}""":
                """{"candidates":[{"finishReason":"STOP","content":{"parts":[{"thought":true,"text":"hidden"},{"text":"Direct meeting minutes"}]}}]}""")};
        }));
        using var recorder=new DummyRecorder();
        using var native=new LocalWebApiServer(store,repo,recorder,new LlmService(http),new SttService(http),new LocalWhisperManager(_tempRoot),_=>null,inProcessOnly:true);
        var path=$"/api/meetings/{record.Id}/gemini-direct";
        await Assert.ThrowsAsync<InvalidOperationException>(()=>native.InvokeNativeAsync("POST",path,new{provider="Gemini",model="gemini-2.5-flash"}));
        Assert.Equal(0,calls);
        async Task<JobStatus> Run()
        {
            var result=await native.InvokeNativeAsync("POST",path,new{provider="Gemini",model="gemini-2.5-flash",audioConsent=true});
            var id=result.GetProperty("job").GetProperty("jobId").GetString()!;
            for(int i=0;i<200;i++)
            {
                var job=native.GetNativeJobStatus(id)!;if(job.State!="running")return job;
                await Task.Delay(25);
            }
            throw new TimeoutException();
        }
        var done=await Run();Assert.Equal("completed",done.State);Assert.Equal(1,calls);
        var updated=repo.GetById(record.Id)!;
        Assert.Equal("Original transcript",updated.FullTranscript);Assert.Equal("Whisper fixture",updated.SttEngineUsed);
        Assert.Equal("original checkpoint",File.ReadAllText(checkpoint));Assert.True(updated.SummaryNeedsReview);
        Assert.Contains("Direct meeting minutes",updated.SummaryMarkdown);Assert.DoesNotContain("hidden",updated.SummaryMarkdown);
        Assert.Equal("Google Gemini Audio trực tiếp",updated.SummaryProviderUsed);
        failure=true;var bad=await Run();Assert.Equal("failed",bad.State);Assert.Equal(2,calls);
        Assert.Equal(updated.SummaryMarkdown,repo.GetById(record.Id)!.SummaryMarkdown);
        Assert.Equal("Original transcript",repo.GetById(record.Id)!.FullTranscript);
    }

    [Fact]
    public async Task DirectGeminiLarge_StreamsOriginal37Minutes_FileUriOneGenerationAndCleanup()
    {
        var wav=CreateSparseNativeWav("direct37m21.wav",2241);
        var before=System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(wav));
        var cfg=new AppSettings().GetProviderConfig(LlmProviderType.Gemini);cfg.ApiKey="fixture";
        cfg.SelectedModel="gemini-2.5-flash";
        var calls=new List<string>();
        using var http=new HttpClient(new StubHttpHandler(req=>{
            Assert.Equal("generativelanguage.googleapis.com",req.RequestUri!.Host);var path=req.RequestUri.AbsolutePath;
            if(path=="/upload/v1beta/files"&&string.IsNullOrEmpty(req.RequestUri.Query))
            {
                calls.Add("start");Assert.Equal("fixture",req.Headers.GetValues("x-goog-api-key").Single());
                Assert.Equal(new FileInfo(wav).Length.ToString(),req.Headers.GetValues("X-Goog-Upload-Header-Content-Length").Single());
                var r=new HttpResponseMessage(HttpStatusCode.OK);r.Headers.Add("X-Goog-Upload-URL","https://generativelanguage.googleapis.com/upload/v1beta/files?upload_id=fixture");return r;
            }
            if(path=="/upload/v1beta/files" || req.RequestUri.Query.Contains("upload_id"))
            {
                calls.Add("upload");Assert.False(req.Headers.Contains("x-goog-api-key"));
                Assert.IsType<StreamContent>(req.Content);using var stream=req.Content!.ReadAsStreamAsync().GetAwaiter().GetResult();
                Assert.Equal(before,System.Security.Cryptography.SHA256.HashData(stream));
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("""{"file":{"name":"files/fixture","uri":"https://generativelanguage.googleapis.com/v1beta/files/fixture","state":"ACTIVE"}}""")};
            }
            if(req.Method==HttpMethod.Delete)
            {
                calls.Add("delete");Assert.Equal("/v1beta/files/fixture",path);return new HttpResponseMessage(HttpStatusCode.OK);
            }
            calls.Add("generate");var payload=req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            Assert.Contains("fileData",payload);Assert.DoesNotContain("inlineData",payload);
            using var parsed=System.Text.Json.JsonDocument.Parse(payload);
            var prompt=parsed.RootElement.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString()!;
            Assert.Contains("BIÊN BẢN CHI TIẾT",prompt);Assert.Contains("Sơ đồ minh họa",prompt);Assert.Contains("```meeting-flow",prompt);
            Assert.Contains("không tạo mốc giả",prompt);Assert.Contains("ước tính",prompt);

            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("""{"candidates":[{"finishReason":"STOP","content":{"parts":[{"text":"37m minutes"}]}}]}""")};
        }));
        var progress=new List<string>();
        Assert.Equal("37m minutes",await new GeminiDirectAudioService(http).SummarizeAsync(wav,2241,cfg,"standard",null,"vi",progress.Add));
        Assert.Contains(progress,x=>x.Contains("0%")&&x.Contains("đọc cho HTTP"));
        Assert.Contains(progress,x=>x.Contains("100%")&&x.Contains("đọc cho HTTP"));
        Assert.Equal(new[]{"start","upload","generate","delete"},calls.ToArray());
        Assert.Equal(before,System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(wav)));
    }

    [Fact]
    public async Task DirectGeminiRejectsNonGoogleUploadAndCustomBaseWithoutSendingAudio()
    {
        var wav=CreateSparseNativeWav("unsafeupload.wav",400);var cfg=new AppSettings().GetProviderConfig(LlmProviderType.Gemini);cfg.ApiKey="fixture";cfg.SelectedModel="gemini-2.5-flash";
        int calls=0;
        using var http=new HttpClient(new StubHttpHandler(req=>{
            calls++;var response=new HttpResponseMessage(HttpStatusCode.OK);
            response.Headers.Add("X-Goog-Upload-URL","https://example.invalid/upload/v1beta/files");return response;
        }));
        var svc=new GeminiDirectAudioService(http);
        cfg.BaseUrl="https://example.invalid/v1beta";
        await Assert.ThrowsAsync<InvalidOperationException>(()=>svc.SummarizeAsync(wav,400,cfg,"standard",null,"vi"));Assert.Equal(0,calls);
        cfg.BaseUrl=ProviderConfig.GetDefaultBaseUrl(LlmProviderType.Gemini);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>svc.SummarizeAsync(wav,400,cfg,"standard",null,"vi"));Assert.Equal(1,calls);
    }

    [Fact]
    public async Task DirectGeminiMalformedOversizedQuota_NoAutomaticRetryOrSecretEcho()
    {
        var wav=Path.Combine(_tempRoot,"short-direct.wav");WavUtils.Write16kMonoPcmWav(wav,new float[16000]);
        var cfg=new AppSettings().GetProviderConfig(LlmProviderType.Gemini);cfg.ApiKey="fixture-secret";cfg.SelectedModel="gemini-2.5-flash";
        int calls=0,caseNo=0;
        using var http=new HttpClient(new StubHttpHandler(req=>{
            calls++;
            return caseNo switch
            {
                0=>new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("not json fixture-secret")},
                1=>new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(new byte[8*1024*1024+1])},
                _=>new HttpResponseMessage(HttpStatusCode.TooManyRequests){Content=new StringContent("fixture-secret")}
            };
        }));
        var svc=new GeminiDirectAudioService(http);
        foreach(var (i,expected) in new[]{(0,"JSON không hợp lệ"),(1,"8 MiB"),(2,"HTTP 429")})
        {
            caseNo=i;
            var ex=await Assert.ThrowsAsync<InvalidOperationException>(()=>svc.SummarizeAsync(wav,1,cfg,"standard",null,"vi"));
            Assert.Contains(expected,ex.Message);Assert.DoesNotContain("fixture-secret",ex.Message);
            Assert.Equal(i+1,calls);
        }
    }

    [Fact]
    public void AudioCheckMonitor_PausesWithoutFinishingAndSeparatesSourceEvidence()
    {
        var m=new AudioCheckMonitor();
        var s=new MeetingAI.Core.Interfaces.RecordingStatusSnapshot{IsRecording=true,IsAudioCheck=true,Mode=RecordingMode.Both,ActiveFilePath="fixture",SystemSourceActive=true,MicSourceActive=true,ElapsedSeconds=5,SystemLevel=.1f,MicLevel=.4f};
        var first=m.Observe(s);Assert.Equal("system",first.Phase);Assert.Contains("Đã thấy tín hiệu",first.SystemStatus);Assert.DoesNotContain("Đã thấy tín hiệu",first.MicStatus);
        s.ElapsedSeconds=12;s.SystemLevel=0;s.MicLevel=.1f;var second=m.Observe(s);Assert.Equal("mic",second.Phase);Assert.Contains("Đã thấy tín hiệu",second.MicStatus);
        s.IsPaused=true;s.ElapsedSeconds=22;Assert.False(m.Observe(s).Complete);
        s.IsPaused=false;Assert.True(m.Observe(s).Complete);
        s.ActiveFilePath="new";s.Mode=RecordingMode.MicOnly;s.ElapsedSeconds=3;s.MicLevel=0;var next=m.Observe(s);Assert.Equal("Không chọn",next.SystemStatus);Assert.DoesNotContain("Đã thấy tín hiệu",next.MicStatus);
        s.HasRecordingFault=true;s.ElapsedSeconds=12;Assert.False(m.Observe(s).Complete);
    }

    [Fact]
    public void AssistantMonitor_DoesNotTreatBriefSilenceAsFailure_TracksBothSourcesAndPause()
    {
        var monitor=new AssistantSignalMonitor();
        var sample=new MeetingAI.Core.Interfaces.RecordingStatusSnapshot{IsRecording=true,Mode=RecordingMode.Both,SystemSourceActive=true,MicSourceActive=true};
        Assert.Null(monitor.Observe(sample));
        sample.ElapsedSeconds=19;Assert.Null(monitor.Observe(sample));
        sample.ElapsedSeconds=21;Assert.Contains("Có thể",monitor.Observe(sample));
        sample.MicLevel=.2f;sample.ElapsedSeconds=22;Assert.Null(monitor.Observe(sample));
        sample.ElapsedSeconds=23;Assert.Null(monitor.Observe(sample));
        sample.ElapsedSeconds=24;Assert.Null(monitor.Observe(sample));
        sample.ElapsedSeconds=68;Assert.Contains("loa chưa có",monitor.Observe(sample));
        sample.IsPaused=true;Assert.Null(monitor.Observe(sample));
        sample.IsPaused=false;sample.ElapsedSeconds=90;Assert.Null(monitor.Observe(sample));
        sample.HasRecordingFault=true;Assert.Contains("Dừng & Lưu",monitor.Observe(sample));
    }

    [Fact]
    public void RecognitionEta_UsesOnlyMeasuredNewWorkAndHandlesUnknown()
    {
        Assert.Contains("đang đo tốc độ",RecognitionEta.Describe(2241,0,3,1));
        Assert.Contains("còn khoảng 36 phút",RecognitionEta.Describe(2241,0,120,120));
        Assert.Contains("còn khoảng 10 phút",RecognitionEta.Describe(1200,480,600,120));
        Assert.Contains("100%",RecognitionEta.Describe(1200,480,1200,5));
        Assert.Equal("",RecognitionEta.Describe(0,0,0,0));
        Assert.Equal("",RecognitionEta.Describe(100,50,25,10));
    }

    [Fact]
    public async Task DirectGemini404_UsesSelectedApiVersionAndRetainsAudio()
    {
        var wav=Path.Combine(_tempRoot,"direct-404.wav");WavUtils.Write16kMonoPcmWav(wav,new float[16000]);
        var before=System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(wav));
        var cfg=new AppSettings().GetProviderConfig(LlmProviderType.Gemini);cfg.ApiKey="fixture-secret";
        cfg.SelectedModel="models/gemini-4-neon";cfg.BaseUrl="https://generativelanguage.googleapis.com/v1";
        int calls=0;
        using var http=new HttpClient(new StubHttpHandler(req=>{
            calls++;Assert.Equal("/v1/models/gemini-4-neon:generateContent",req.RequestUri!.AbsolutePath);
            return new HttpResponseMessage(HttpStatusCode.NotFound){Content=new StringContent("fixture-secret")};
        }));
        var ex=await Assert.ThrowsAsync<InvalidOperationException>(()=>new GeminiDirectAudioService(http).SummarizeAsync(wav,1,cfg,"standard",null,"vi"));
        Assert.Contains("HTTP 404",ex.Message);Assert.Contains("Tải danh sách model",ex.Message);
        Assert.DoesNotContain("fixture-secret",ex.Message);Assert.Equal(1,calls);
        Assert.Equal(before,System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(wav)));
    }

    [Fact]
    public async Task DirectGeminiCancelAfterUpload_DeletesOnlyOwnedRemoteUsingIndependentToken()
    {
        var wav=CreateSparseNativeWav("cancel-direct.wav",400);
        var cfg=new AppSettings().GetProviderConfig(LlmProviderType.Gemini);cfg.ApiKey="fixture";cfg.SelectedModel="gemini-2.5-flash";
        using var cancel=new CancellationTokenSource();var calls=new List<string>();
        using var http=new HttpClient(new StubHttpHandler(req=>{
            var path=req.RequestUri!.AbsolutePath;
            if(req.Method==HttpMethod.Delete){calls.Add("delete");Assert.Equal("/v1beta/files/owned-fixture",path);return new HttpResponseMessage(HttpStatusCode.OK);}
            if(path=="/upload/v1beta/files"&&string.IsNullOrEmpty(req.RequestUri.Query))
            {
                calls.Add("start");var response=new HttpResponseMessage(HttpStatusCode.OK);
                response.Headers.Add("X-Goog-Upload-URL","https://generativelanguage.googleapis.com/upload/v1beta/files?upload_id=fixture");return response;
            }
            if(path=="/upload/v1beta/files")
            {
                calls.Add("upload");return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("""{"file":{"name":"files/owned-fixture","uri":"https://generativelanguage.googleapis.com/v1beta/files/owned-fixture","state":"ACTIVE"}}""")};
            }
            calls.Add("generate");cancel.Cancel();throw new OperationCanceledException(cancel.Token);
        }));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>new GeminiDirectAudioService(http).SummarizeAsync(wav,400,cfg,"standard",null,"vi",ct:cancel.Token));
        Assert.Equal(new[]{"start","upload","generate","delete"},calls.ToArray());
        Assert.True(File.Exists(wav));
    }

    [Theory]
    [InlineData(SttProviderType.OpenAIWhisper)]
    [InlineData(SttProviderType.GeminiAudio)]
    public async Task CloudSttLongAudio_ResumesWithoutResendingCompletedPartsAndInvalidatesChangedSettings(SttProviderType provider)
    {
        var wav=CreateSparseNativeWav("cloud-long.wav",600);
        var original=System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(wav));
        var path=Path.Combine(_tempRoot,"cloud-progress.json");
        var settings=new AppSettings{ActiveSttProvider=provider,SttLanguage="vi",SttModel=provider==SttProviderType.GeminiAudio?"gemini-2.5-flash":"whisper-1"};
        settings.GetProviderConfig(LlmProviderType.OpenAI).ApiKey="fixture-secret";
        settings.GetProviderConfig(LlmProviderType.Gemini).ApiKey="fixture-secret";
        int calls=0;bool fail=true;
        using var http=new HttpClient(new StubHttpHandler(_=>{
            calls++;
            if(fail && calls==2)return new HttpResponseMessage(HttpStatusCode.BadRequest){Content=new StringContent("failure")};
            var response=provider==SttProviderType.GeminiAudio
                ? """{"candidates":[{"finishReason":"STOP","content":{"parts":[{"text":"[00:00] Nội dung"}]}}]}"""
                : """{"segments":[{"start":0,"end":1,"text":"Nội dung"}]}""";
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(response)};
        }));
        var stt=new SttService(http);
        await Assert.ThrowsAsync<HttpRequestException>(()=>stt.TranscribeAsync(wav,settings,checkpointPath:path));
        var saved=System.Text.Json.JsonSerializer.Deserialize<SpeechCheckpoint>(File.ReadAllText(path))!;
        Assert.Equal(1,saved.CompletedChunks);Assert.Equal(5,saved.ChunkCount);Assert.Single(saved.Segments);
        Assert.DoesNotContain("fixture-secret",File.ReadAllText(path));
        fail=false;
        var result=await stt.TranscribeAsync(wav,settings,checkpointPath:path);
        Assert.Equal(6,calls);
        Assert.Equal(new double[]{0,120,240,360,480},result.Segments.Select(x=>x.StartSeconds).ToArray());
        var replay=await stt.TranscribeAsync(wav,settings,checkpointPath:path);
        Assert.Equal(6,calls);Assert.Equal(result.FullText,replay.FullText);
        settings.SttLanguage="en";
        await stt.TranscribeAsync(wav,settings,checkpointPath:path);
        Assert.Equal(11,calls);
        Assert.Equal(original,System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(wav)));
    }

    [Theory]
    [InlineData(SttProviderType.OpenAIWhisper)]
    [InlineData(SttProviderType.GeminiAudio)]
    public async Task CloudSttCompressedLong_UsesDurationNotBytesAndResumesExactChunks(SttProviderType provider)
    {
        // Fake compressed container and mocked Windows conversion; no real audio leaves device.
        var mp3=Path.Combine(_tempRoot,"tiny-long.mp3");File.WriteAllBytes(mp3,new byte[2048]);
        var pcm=CreateSparseNativeWav("decoded-long.wav",601);
        var original=System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(mp3));
        using var converter=new DummyRecorder{DurationOverride=601,ConvertedFixture=pcm};
        var settings=new AppSettings{ActiveSttProvider=provider,SttLanguage="vi",SttModel=provider==SttProviderType.GeminiAudio?"gemini-2.5-flash":"whisper-1"};
        settings.GetProviderConfig(LlmProviderType.OpenAI).ApiKey="fixture";settings.GetProviderConfig(LlmProviderType.Gemini).ApiKey="fixture";
        int calls=0;bool fail=true;
        using var http=new HttpClient(new StubHttpHandler(req=>{
            calls++;
            if(fail&&calls==2)return new HttpResponseMessage(HttpStatusCode.TooManyRequests){Content=new StringContent("secret-echo")};
            if(provider==SttProviderType.GeminiAudio)
            {
                var payload=req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();Assert.Contains("audio/wav",payload);
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("""{"candidates":[{"finishReason":"STOP","content":{"parts":[{"text":"[00:00] Nội dung"}]}}]}""")};
            }
            Assert.Contains("audio/wav",req.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("""{"segments":[{"start":0,"end":1,"text":"Nội dung"}]}""")};
        }));
        var checkpoint=Path.Combine(_tempRoot,"duration-cloud.json");var svc=new SttService(http);
        var ex=await Assert.ThrowsAsync<HttpRequestException>(()=>svc.TranscribeAsync(mp3,settings,converter,checkpointPath:checkpoint));
        Assert.Contains("429",ex.Message);Assert.DoesNotContain("secret-echo",ex.Message);Assert.Equal(2,calls);
        var saved=System.Text.Json.JsonSerializer.Deserialize<SpeechCheckpoint>(File.ReadAllText(checkpoint))!;
        Assert.Equal(1,saved.CompletedChunks);Assert.Equal(6,saved.ChunkCount);
        fail=false;var result=await svc.TranscribeAsync(mp3,settings,converter,checkpointPath:checkpoint);
        Assert.Equal(7,calls);Assert.Equal(2,converter.ConversionCount);
        Assert.Equal(new double[]{0,120,240,360,480,600},result.Segments.Select(x=>x.StartSeconds).ToArray());
        Assert.All(result.Segments,x=>Assert.InRange(x.EndSeconds,x.StartSeconds,601));
        Assert.Equal(original,System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(mp3)));
    }

    [Fact]
    public async Task CloudSttShortCompressedTextOnlyUsesKnownDuration_DoesNotConvert()
    {
        var mp3=Path.Combine(_tempRoot,"tiny-short.mp3");File.WriteAllBytes(mp3,new byte[1024]);
        using var converter=new DummyRecorder{DurationOverride=42};
        var settings=new AppSettings{ActiveSttProvider=SttProviderType.OpenAIWhisper,SttModel="whisper-1",SttLanguage="vi"};
        settings.GetProviderConfig(LlmProviderType.OpenAI).ApiKey="fixture";
        using var http=new HttpClient(new StubHttpHandler(req=>{
            Assert.Contains("audio/mpeg",req.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("""{"text":"Lời thoại không có mốc chi tiết"}""")};
        }));
        var result=await new SttService(http).TranscribeAsync(mp3,settings,converter);
        Assert.Equal(0,converter.ConversionCount);var seg=Assert.Single(result.Segments);
        Assert.Equal(0,seg.StartSeconds);Assert.Equal(42,seg.EndSeconds);
    }

    [Fact]
    public async Task CloudStt_UnknownNetworkOrQuotaNeverAutoResent_SecretAndOversizedBodiesSuppressed()
    {
        var wav=Path.Combine(_tempRoot,"guard-cloud.wav");WavUtils.Write16kMonoPcmWav(wav,new float[16000]);
        var settings=new AppSettings{ActiveSttProvider=SttProviderType.OpenAIWhisper,SttModel="whisper-1"};
        settings.GetProviderConfig(LlmProviderType.OpenAI).ApiKey="fixture-secret";
        int calls=0,scenario=0;
        using var http=new HttpClient(new StubHttpHandler(req=>{
            calls++;
            return scenario switch
            {
                0=>throw new HttpRequestException("fixture-secret"),
                1=>new HttpResponseMessage(HttpStatusCode.TooManyRequests){Content=new StringContent("fixture-secret")},
                2=>new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("fixture-secret")},
                _=>new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(new byte[8*1024*1024+1])}
            };
        }));
        var svc=new SttService(http);
        foreach(var i in new[]{0,1,2,3})
        {
            scenario=i;
            Exception ex=i<2
                ? await Assert.ThrowsAsync<HttpRequestException>(()=>svc.TranscribeAsync(wav,settings))
                : await Assert.ThrowsAsync<InvalidDataException>(()=>svc.TranscribeAsync(wav,settings));
            Assert.DoesNotContain("fixture-secret",ex.Message);Assert.Equal(i+1,calls);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DirectGeminiInterruptedUploadOrFailedDelete_ReportsUnconfirmedCleanup(bool unknownUpload)
    {
        var wav=CreateSparseNativeWav("cleanup-warning.wav",400);
        var cfg=new AppSettings().GetProviderConfig(LlmProviderType.Gemini);cfg.ApiKey="fixture";cfg.SelectedModel="gemini-2.5-flash";
        using var cancel=new CancellationTokenSource();int deletes=0;string? warning=null;
        using var http=new HttpClient(new StubHttpHandler(req=>{
            var path=req.RequestUri!.AbsolutePath;
            if(req.Method==HttpMethod.Delete){deletes++;return new HttpResponseMessage(HttpStatusCode.Forbidden);}
            if(path=="/upload/v1beta/files"&&string.IsNullOrEmpty(req.RequestUri.Query))
            {
                var response=new HttpResponseMessage(HttpStatusCode.OK);
                response.Headers.Add("X-Goog-Upload-URL","https://generativelanguage.googleapis.com/upload/v1beta/files?upload_id=fixture");return response;
            }
            if(path=="/upload/v1beta/files"&&!unknownUpload)
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("""{"file":{"name":"files/owned-fixture","uri":"https://generativelanguage.googleapis.com/v1beta/files/owned-fixture","state":"ACTIVE"}}""")};
            cancel.Cancel();throw new OperationCanceledException(cancel.Token);
        }));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>new GeminiDirectAudioService(http).SummarizeAsync(wav,400,cfg,"standard",null,"vi",ct:cancel.Token,cleanupWarning:x=>warning=x));
        Assert.NotNull(warning);Assert.Contains("Chưa xác nhận xóa file tạm",warning);
        Assert.Equal(unknownUpload?0:1,deletes);
        Assert.True(File.Exists(wav));
    }

    [Fact]
    public async Task NativeSummaryReview_UnchangedRequiresExactSnapshotsCannotApproveStaleOrChangedTranscript()
    {
        var store=new SettingsStore(_tempRoot,true);var repo=new MeetingRepository(_tempRoot,true);using var recorder=new DummyRecorder();
        var m=repo.Save(new MeetingRecord{FullTranscript="Transcript",SummaryMarkdown="Draft from audio",SummaryNeedsReview=true,SummaryProviderUsed="Google Gemini Audio trực tiếp"});
        using var native=new LocalWebApiServer(store,repo,recorder,new LlmService(),new SttService(),new LocalWhisperManager(_tempRoot),_=>null,inProcessOnly:true);
        var path=$"/api/meetings/{m.Id}";
        await native.InvokeNativeAsync("PUT",path,new{summaryMarkdown=m.SummaryMarkdown,confirmSummaryReview=true});
        Assert.True(repo.GetById(m.Id)!.SummaryNeedsReview);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>native.InvokeNativeAsync("PUT",path,new{summaryMarkdown=m.SummaryMarkdown,expectedSummaryMarkdown="old draft",expectedFullTranscript=m.FullTranscript,confirmSummaryReview=true}));
        await native.InvokeNativeAsync("PUT",path,new{fullTranscript="Changed",summaryMarkdown=m.SummaryMarkdown,expectedSummaryMarkdown=m.SummaryMarkdown,expectedFullTranscript=m.FullTranscript,confirmSummaryReview=true});
        Assert.True(repo.GetById(m.Id)!.SummaryNeedsReview);
        await native.InvokeNativeAsync("PUT",path,new{summaryMarkdown=m.SummaryMarkdown,expectedSummaryMarkdown=m.SummaryMarkdown,expectedFullTranscript="Changed",confirmSummaryReview=true});
        Assert.False(repo.GetById(m.Id)!.SummaryNeedsReview);
        Assert.Equal(m.SummaryMarkdown,repo.GetById(m.Id)!.SummaryMarkdown);
        await native.InvokeNativeAsync("PUT",path,new{summaryMarkdown="Unreviewed edit",expectedSummaryMarkdown=m.SummaryMarkdown,expectedFullTranscript="Changed",confirmSummaryReview=false});
        Assert.True(repo.GetById(m.Id)!.SummaryNeedsReview);
    }

    [Fact]
    public async Task Round7_GeminiPipelineUsesOnlyGeminiDespiteOldOpenAiSetting()
    {
        Assert.Equal(SttProviderType.LocalWhisper, LocalWebApiServer.ResolveSpeechProvider(LlmProviderType.OfflineBuiltIn, SttProviderType.OpenAIWhisper));
        Assert.Equal(SttProviderType.GeminiAudio, LocalWebApiServer.ResolveSpeechProvider(LlmProviderType.Gemini, SttProviderType.OpenAIWhisper));
        Assert.Equal(SttProviderType.GroqWhisper, LocalWebApiServer.ResolveSpeechProvider(LlmProviderType.Groq, SttProviderType.OpenAIWhisper));
        Assert.Equal(SttProviderType.OpenAIWhisper, LocalWebApiServer.ResolveSpeechProvider(LlmProviderType.OpenAI, SttProviderType.GeminiAudio));
        Assert.Equal(SttProviderType.LocalWhisper, LocalWebApiServer.ResolveSpeechProvider(LlmProviderType.Claude, SttProviderType.LocalWhisper));
        var store = new SettingsStore(_tempRoot);
        store.Update(s =>
        {
            s.ActiveSttProvider = SttProviderType.OpenAIWhisper;
            s.GetProviderConfig(LlmProviderType.OpenAI).ApiKey = "old-key-fixture";
            s.GetProviderConfig(LlmProviderType.Gemini).ApiKey = "gemini-key-fixture";
        });
        var wavPath = Path.Combine(_tempRoot, "synthetic-gemini.wav");
        WavUtils.Write16kMonoPcmWav(wavPath, new float[16000]);
        var calls = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var http = new HttpClient(new StubHttpHandler(req =>
        {
            Assert.Equal("generativelanguage.googleapis.com", req.RequestUri!.Host);
            Assert.Equal("gemini-key-fixture", req.Headers.GetValues("x-goog-api-key").Single());
            Assert.Null(req.Headers.Authorization);
            var payload = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            bool audio = payload.Contains("inlineData");
            calls.Enqueue(audio ? "audio" : "summary");
            var text = audio ? "[00:00] Speaker 1: We agreed to finish the project." : "The team agreed to finish the project.";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(new { candidates = new[] { new { content = new { parts = new[] { new { text } } } } } }), Encoding.UTF8, "application/json")
            };
        }));
        using var recorder = new DummyRecorder();
        var repo = new MeetingRepository(_tempRoot);
        var record = repo.Save(new MeetingRecord { Title = "Fixture", AudioFilePath = wavPath, DurationSeconds = 1 });
        using var server = new LocalWebApiServer(store, repo, recorder, new LlmService(http), new SttService(http), new LocalWhisperManager(_tempRoot), _ => null);
        server.Start();
        using var client = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        client.DefaultRequestHeaders.Add("X-MeetingAI-Session", new Uri(server.LaunchUrl).Fragment.Split('=')[1]);
        var start = await client.PostAsync($"/api/meetings/{record.Id}/pipeline", new StringContent("""{"provider":"Gemini","model":"gemini-2.5-flash"}""", Encoding.UTF8, "application/json"));
        start.EnsureSuccessStatusCode();
        using var initial = System.Text.Json.JsonDocument.Parse(await start.Content.ReadAsStringAsync());
        var jobId = initial.RootElement.GetProperty("job").GetProperty("jobId").GetString();
        string state = "", error = "";
        for (int i = 0; i < 100; i++)
        {
            await Task.Delay(100);
            using var result = System.Text.Json.JsonDocument.Parse(await client.GetStringAsync($"/api/jobs/{jobId}"));
            var job = result.RootElement.GetProperty("job");
            state = job.GetProperty("state").GetString() ?? "";
            if (state != "running") { error = job.TryGetProperty("error", out var e) ? e.ToString() : ""; break; }
        }
        Assert.True(state == "completed", state + ": " + error);
        Assert.Equal(new[] { "audio", "summary" }, calls.ToArray());
        var done = repo.GetById(record.Id)!;
        Assert.Contains("project", done.FullTranscript, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("project", done.SummaryMarkdown, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Gemini", done.SttEngineUsed);
        Assert.Equal("Người nói 1", Assert.Single(done.Segments).Speaker);
        Assert.True(Assert.Single(done.Segments).SpeakerInferred);

        var mixed = repo.Save(new MeetingRecord { Title = "Mixed fixture", AudioFilePath = wavPath, DurationSeconds = 1 });
        var mixedStart = await client.PostAsync($"/api/meetings/{mixed.Id}/pipeline",
            new StringContent("""{"provider":"OfflineBuiltIn","sttProvider":"GeminiAudio"}""", Encoding.UTF8, "application/json"));
        mixedStart.EnsureSuccessStatusCode();
        using var mixedInitial = System.Text.Json.JsonDocument.Parse(await mixedStart.Content.ReadAsStringAsync());
        var mixedJobId = mixedInitial.RootElement.GetProperty("job").GetProperty("jobId").GetString();
        state = ""; error = "";
        for (int i = 0; i < 100; i++)
        {
            await Task.Delay(100);
            using var result = System.Text.Json.JsonDocument.Parse(await client.GetStringAsync($"/api/jobs/{mixedJobId}"));
            var job = result.RootElement.GetProperty("job");
            state = job.GetProperty("state").GetString() ?? "";
            if (state != "running") { error = job.TryGetProperty("error", out var e) ? e.ToString() : ""; break; }
        }
        Assert.True(state == "completed", state + ": " + error);
        Assert.Equal(new[] { "audio", "summary", "audio" }, calls.ToArray());
        Assert.False(string.IsNullOrWhiteSpace(repo.GetById(mixed.Id)!.SummaryMarkdown));
    }

    [Fact]
    public async Task Round8_OfficialModelIntegrityRejectsCorruptionAndDefaultLanguageAuto()
    {
        var store = new SettingsStore(_tempRoot);
        Assert.Equal("auto", store.GetSnapshot().SttLanguage);
        var corrupt = Path.Combine(_tempRoot, "ggml-tiny.bin");
        File.WriteAllBytes(corrupt, new byte[1024]);
        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => LocalWhisperManager.VerifyOfficialModelAsync(corrupt));
        Assert.Contains("SHA-256", ex.Message);
    }

    [Fact]
    public async Task Round6_OfflineMissingModelAnd401NeverExposeKeyOrSendUnexpectedHttp()
    {
        var store = new SettingsStore(_tempRoot);
        Assert.Equal(SttProviderType.LocalWhisper, store.GetSnapshot().ActiveSttProvider);
        var wavPath = Path.Combine(_tempRoot, "fixture.wav");
        WavUtils.Write16kMonoPcmWav(wavPath, new float[16000]);
        var calls = 0;
        using var http = new HttpClient(new StubHttpHandler(_ => {
            Interlocked.Increment(ref calls);
            return new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("invalid-key-secret-fixture") };
        }));
        var settings = store.GetSnapshot();
        var stt = new SttService(http);
        var missing = await Assert.ThrowsAsync<InvalidOperationException>(() => stt.TranscribeAsync(wavPath, settings));
        Assert.Contains("Whisper Offline", missing.Message);
        Assert.Equal(0, calls);
        settings.ActiveSttProvider = SttProviderType.OpenAIWhisper;
        settings.GetProviderConfig(LlmProviderType.OpenAI).ApiKey = "synthetic-test";
        var denied = await Assert.ThrowsAsync<HttpRequestException>(() => stt.TranscribeAsync(wavPath, settings));
        Assert.Contains("HTTP 401", denied.Message);
        Assert.Contains("API Key", denied.Message);
        Assert.DoesNotContain("invalid-key-secret-fixture", denied.Message);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void Round6_RecordingPathsAndSettingsCommitAreSafe()
    {
        var repo = new MeetingRepository(_tempRoot);
        Assert.NotEqual(repo.CreateRecordingFilePath(), repo.CreateRecordingFilePath());
        var sibling = repo.RecordingsDirectory + "-outside";
        Directory.CreateDirectory(sibling);
        var outside = Path.Combine(sibling, "keep.wav");
        File.WriteAllText(outside, "do not delete");
        var entry = repo.Save(new MeetingRecord { Title = "External fixture", AudioFilePath = outside });
        Assert.True(repo.Delete(entry.Id));
        Assert.True(File.Exists(outside));

        var settings = new SettingsStore(_tempRoot);
        settings.Update(x => x.Theme = "dark");
        Assert.Throws<InvalidOperationException>(() => settings.Update(x => { x.Theme = "light"; throw new InvalidOperationException("test"); }));
        Assert.Equal("dark", settings.GetSnapshot().Theme);
        // Failed atomic replace must preserve the last committed in-memory settings.
        Directory.CreateDirectory(Path.Combine(_tempRoot, "settings.json.tmp"));
        Assert.ThrowsAny<Exception>(() => settings.Update(x => x.Theme = "light"));
        Assert.Equal("dark", settings.GetSnapshot().Theme);
    }

    [Fact]
    public async Task Round5_AtomicSettings_NotesSearch_ItalicExport_JobsGuard_AndRfc5987Header()
    {
        var store = new SettingsStore(_tempRoot);
        store.Update(s =>
        {
            s.GetProviderConfig(LlmProviderType.OpenAI).ApiKey = "sk-keep-me";
            s.LocalWhisperModelPath = "/tmp/model.bin";
        });
        store.Update(s => s.RecordingMode = RecordingMode.MicOnly);

        var snap = store.GetSnapshot();
        Assert.Equal("sk-keep-me", snap.GetProviderConfig(LlmProviderType.OpenAI).ApiKey);
        Assert.Equal("/tmp/model.bin", snap.LocalWhisperModelPath);
        Assert.Equal(RecordingMode.MicOnly, snap.RecordingMode);

        var repo = new MeetingRepository(_tempRoot);
        var rec = repo.Save(new MeetingRecord
        {
            Title = "Họp Chiến Lược Quý 3",
            SummaryMarkdown = "## Điểm nhấn\n- *Ưu tiên cao* và **khẩn cấp**.",
            Notes = "Từ khóa bí mật: Phoenix-2026"
        });

        // Search must match personal Notes
        var found = repo.ListAll("Phoenix-2026");
        Assert.Single(found);
        Assert.Equal(rec.Id, found[0].Id);

        // Export HTML/Word must render *italic* cleanly
        var docHtml = ExportService.Export(rec, "doc").Content;
        Assert.Contains("<em>Ưu tiên cao</em>", docHtml);
        Assert.Contains("<strong>khẩn cấp</strong>", docHtml);

        using var recorder = new DummyRecorder();
        using var server = new LocalWebApiServer(store, repo, recorder, new LlmService(), new SttService(), new LocalWhisperManager(_tempRoot), _ => null);
        server.Start();
        using var client = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };
        client.DefaultRequestHeaders.Add("X-MeetingAI-Session", new Uri(server.LaunchUrl).Fragment.Split('=')[1]);

        // Empty /api/jobs/ must return 404, not 500 IndexOutOfRangeException
        var emptyJobResp = await client.GetAsync("/api/jobs/");
        Assert.Equal(HttpStatusCode.NotFound, emptyJobResp.StatusCode);

        // Export endpoint must emit RFC 5987 UTF-8 filename* for Vietnamese titles
        var exportResp = await client.GetAsync($"/api/meetings/{rec.Id}/export?format=doc");
        exportResp.EnsureSuccessStatusCode();
        var cd = exportResp.Content.Headers.ContentDisposition?.ToString() ?? string.Empty;
        Assert.Contains("filename*=UTF-8''", cd, StringComparison.OrdinalIgnoreCase);
    }
}


