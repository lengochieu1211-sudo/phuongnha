using System.Net;
using System.Text;
using MeetingAI.Core.Models;
using MeetingAI.Core.Services;
using Xunit;

namespace MeetingAI.Core.Tests;

public sealed class LlmServiceTests
{
    private sealed class MockHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _handler;
        public List<HttpRequestMessage> Requests { get; } = new();
        public List<string> RequestBodies { get; } = new();

        public MockHttpHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler)
            => _handler = handler;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            var body = request.Content != null ? await request.Content.ReadAsStringAsync(cancellationToken) : string.Empty;
            RequestBodies.Add(body);
            return await _handler(request);
        }
    }

    [Theory]
    [InlineData("standard")]
    [InlineData("phanvu")]
    [InlineData("construction")]
    public async Task DetailedGeminiTranscriptRequest_RequiresEvidenceAndGroundedDiagrams(string template)
    {
        var handler = new MockHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"candidates":[{"finishReason":"STOP","content":{"parts":[{"text":"Biên bản mẫu"}]}}]}""")
        }));
        var svc = new LlmService(new HttpClient(handler));
        var cfg = new ProviderConfig { Provider = LlmProviderType.Gemini, ApiKey = "fixture", SelectedModel = "gemini-2.5-flash" };
        Assert.Equal("Biên bản mẫu", await svc.SummarizeMeetingAsync(cfg, "Đề xuất kiểm tra mẫu rồi gửi bản vẽ.", template, null));
        using var payload = System.Text.Json.JsonDocument.Parse(Assert.Single(handler.RequestBodies));
        var prompt = payload.RootElement.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString()!;
        Assert.Contains("BIÊN BẢN CHI TIẾT", prompt);
        Assert.Contains("Sơ đồ minh họa", prompt);
        Assert.Contains("```meeting-flow",prompt);
        Assert.Contains("không tạo mốc giả", prompt);
        Assert.Contains("Không bỏ phần cuối cuộc họp", prompt);
        Assert.Contains("Chưa ghi nhận", prompt);
    }

    [Fact]
    public void SummaryDepth_QuickAndCustomStayIndependent()
    {
        Assert.DoesNotContain("CHẾ ĐỘ BIÊN BẢN CHI TIẾT", SummaryTemplates.BuildSummaryPrompt("executive", null));
        Assert.Contains("Tối đa 4", SummaryTemplates.BuildSummaryPrompt("executive", null));
        Assert.StartsWith("Only two bullets", SummaryTemplates.BuildSummaryPrompt("custom", "Only two bullets"));
        Assert.DoesNotContain("CHẾ ĐỘ BIÊN BẢN CHI TIẾT", SummaryTemplates.BuildSummaryPrompt("custom", "Only two bullets"));
        Assert.Contains("CHẾ ĐỘ BIÊN BẢN CHI TIẾT", SummaryTemplates.BuildSummaryPrompt(null, null));
    }

    [Fact]
    public void OfflineDetailed_CoversLateSegmentsWithoutInventedTimecodes()
    {
        var transcript = string.Join("\n", Enumerable.Range(1, 72).Select(i => $"Hạng mục {i} có báo cáo tiến độ và số liệu thực hiện.")) + "\nVấn đề cuối: Nghiệm thu cần xác minh độ võng.";
        var detailed = LocalExtractiveSummarizer.Summarize(transcript, "standard", "vi");
        Assert.Contains("Trích nội dung theo thứ tự", detailed);
        Assert.Contains("Nghiệm thu cần xác minh độ võng", detailed);
        Assert.DoesNotContain("[00:00]", detailed);
        var quick = LocalExtractiveSummarizer.Summarize(transcript, "executive", "vi");
        Assert.True(quick.Length < detailed.Length);
    }

    [Fact]
    public async Task GeminiProbe_UsesOnlySyntheticTextAndDoesNotRetry404()
    {
        int calls=0;var handler=new MockHttpHandler(req=>{
            calls++;Assert.Equal(HttpMethod.Post,req.Method);
            Assert.Equal("/v1beta/models/gemini-fixture:generateContent",req.RequestUri!.AbsolutePath);
            Assert.Equal("fixture-secret",req.Headers.GetValues("x-goog-api-key").Single());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound){Content=new StringContent("fixture-secret")});
        });
        var cfg=new ProviderConfig{Provider=LlmProviderType.Gemini,ApiKey="fixture-secret",SelectedModel="models/gemini-fixture"};
        var result=await new GeminiModelProbe(new HttpClient(handler)).TestAsync(cfg);
        Assert.False(result.Ok);Assert.Contains("HTTP 404",result.Message);Assert.DoesNotContain("fixture-secret",result.Message);Assert.Equal(1,calls);
        Assert.Contains("Reply with only OK.",handler.RequestBodies.Single());Assert.DoesNotContain("fixture-secret",handler.RequestBodies.Single());
        cfg.BaseUrl="https://unrelated.invalid/v1beta";result=await new GeminiModelProbe(new HttpClient(handler)).TestAsync(cfg);Assert.False(result.Ok);Assert.Equal(1,calls);
    }

    [Fact]
    public async Task GeminiProbe_ReportsActualTextButNotAudioAuthorization()
    {
        var handler=new MockHttpHandler(_=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {Content=new StringContent("""{"candidates":[{"content":{"parts":[{"text":"OK"}]}}]}""")}));
        var cfg=new ProviderConfig{Provider=LlmProviderType.Gemini,ApiKey="fixture",SelectedModel="gemini-fixture"};
        var result=await new GeminiModelProbe(new HttpClient(handler)).TestAsync(cfg);
        Assert.True(result.Ok);Assert.Contains("Chưa xác minh quyền Audio",result.Message);
    }

    [Fact]
    public void ProcessingPreflight_RequiresOnlySelectedStepsAndNeverChangesProvider()
    {
        var settings=new AppSettings{ActiveLlmProvider=LlmProviderType.OpenAI,ActiveSttProvider=SttProviderType.OpenAIWhisper};
        Assert.Null(ProcessingReadiness.Check(settings,SttProviderType.GeminiAudio,LlmProviderType.OfflineBuiltIn,false,true));
        Assert.Contains("Google Gemini Audio",ProcessingReadiness.Check(settings,SttProviderType.GeminiAudio,LlmProviderType.OfflineBuiltIn,true,true));
        settings.GetProviderConfig(LlmProviderType.Gemini).ApiKey="fixture";
        Assert.Null(ProcessingReadiness.Check(settings,SttProviderType.GeminiAudio,LlmProviderType.OfflineBuiltIn,true,true));
        Assert.Contains("OpenAI",ProcessingReadiness.Check(settings,SttProviderType.LocalWhisper,LlmProviderType.OpenAI,true,true));
        Assert.Null(ProcessingReadiness.Check(settings,SttProviderType.LocalWhisper,LlmProviderType.OpenAI,true,false));
        Assert.Equal(LlmProviderType.OpenAI,settings.ActiveLlmProvider);
        Assert.Equal(SttProviderType.OpenAIWhisper,settings.ActiveSttProvider);
        settings.CustomSttBaseUrl="file:///tmp/bad";
        Assert.Contains("Custom STT",ProcessingReadiness.Check(settings,SttProviderType.CustomOpenAIWhisper,LlmProviderType.OfflineBuiltIn,true,false));
        settings.CustomSttBaseUrl="http://localhost:1234/v1";
        Assert.Null(ProcessingReadiness.Check(settings,SttProviderType.CustomOpenAIWhisper,LlmProviderType.OfflineBuiltIn,true,false));
    }

    [Fact]
    public async Task Chat_StaleSummaryAndOldAnswersAreExcludedFromPrompt()
    {
        var handler = new MockHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"choices":[{"message":{"content":"Test"}}]}""")
        }));
        var svc = new LlmService(new HttpClient(handler));
        var m = new MeetingRecord {
            FullTranscript = "[00:01] NEW_CURRENT_12", SummaryMarkdown = "OLD_UNVERIFIED_99",
            SummaryNeedsReview = true, ChatHistory = new() { new() { Role = "assistant", Content = "OLD_ANSWER_99" } }
        };
        var cfg = new ProviderConfig { Provider = LlmProviderType.OpenAI, ApiKey = "sk-test", SelectedModel = "gpt-4o-mini" };
        await svc.ChatAboutMeetingAsync(cfg, m, "Số lượng?");
        Assert.Contains("NEW_CURRENT_12", handler.RequestBodies.Single());
        Assert.DoesNotContain("OLD_UNVERIFIED_99", handler.RequestBodies.Single());
        Assert.DoesNotContain("OLD_ANSWER_99", handler.RequestBodies.Single());
        m.SummaryNeedsReview = false;
        await svc.ChatAboutMeetingAsync(cfg, m, "Số lượng?");
        Assert.Contains("OLD_UNVERIFIED_99", handler.RequestBodies.Last());
        Assert.Contains("OLD_ANSWER_99", handler.RequestBodies.Last());
    }

    [Fact]
    public async Task LoadModels_OpenAI_FiltersNonChatModelsAndSortsPriority()
    {
        var handler = new MockHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""
                {
                  "data": [
                    { "id": "text-embedding-3-small" },
                    { "id": "whisper-1" },
                    { "id": "gpt-3.5-turbo" },
                    { "id": "gpt-4o-mini" },
                    { "id": "gpt-4.1" }
                  ]
                }
                """, Encoding.UTF8, "application/json")
        }));

        var svc = new LlmService(new HttpClient(handler));
        var models = await svc.LoadModelsAsync(new ProviderConfig
        {
            Provider = LlmProviderType.OpenAI,
            ApiKey = "sk-test-123"
        });

        Assert.Equal(3, models.Count);
        Assert.Equal("gpt-4.1", models[0].Id);
        Assert.Equal("gpt-4o-mini", models[1].Id);
        Assert.Equal("Bearer sk-test-123", handler.Requests[0].Headers.Authorization?.ToString());
    }

    [Fact]
    public async Task LoadModels_Gemini_FiltersGenerateContentAndStripsPrefix()
    {
        var handler = new MockHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""
                {
                  "models": [
                    {
                      "name": "models/embedding-001",
                      "displayName": "Embedding",
                      "supportedGenerationMethods": ["embedContent"]
                    },
                    {
                      "name": "models/gemini-2.5-flash",
                      "displayName": "Gemini 2.5 Flash",
                      "supportedGenerationMethods": ["generateContent"]
                    },
                    {
                      "name": "models/gemini-2.5-pro",
                      "displayName": "Gemini 2.5 Pro",
                      "supportedGenerationMethods": ["generateContent"]
                    }
                  ]
                }
                """, Encoding.UTF8, "application/json")
        }));

        var svc = new LlmService(new HttpClient(handler));
        var models = await svc.LoadModelsAsync(new ProviderConfig
        {
            Provider = LlmProviderType.Gemini,
            ApiKey = "AIza-test"
        });

        Assert.Equal(2, models.Count);
        Assert.Equal("gemini-2.5-pro", models[0].Id);
        Assert.Equal("gemini-2.5-flash", models[1].Id);
        Assert.True(handler.Requests[0].Headers.Contains("x-goog-api-key"));
    }

    [Fact]
    public async Task GeminiCatalog_LoadsEveryPageDeduplicatesAndDoesNotGuessFamily()
    {
        int page = 0;
        var handler = new MockHttpHandler(req =>
        {
            Assert.Equal("fixture",req.Headers.GetValues("x-goog-api-key").Single());
            Assert.Equal("/v1beta/models",req.RequestUri!.AbsolutePath);
            Assert.Contains("pageSize=100",req.RequestUri.Query);
            string body = page++ switch
            {
                0 => """{"models":[{"name":"models/gemini-3.5-flash-lite","supportedGenerationMethods":["generateContent"]},{"name":"models/embed","supportedGenerationMethods":["embedContent"]}],"nextPageToken":"a+b &/"}""",
                1 => """{"models":[],"nextPageToken":"next"}""",
                2 => """{"models":[{"name":"models/gemini-3.5-flash-lite","supportedGenerationMethods":["generateContent"]},{"name":"models/gemini-4-neon","supportedGenerationMethods":["generateContent"]},{"name":"models/new-family","supportedGenerationMethods":["generateContent"]}]}""",
                _ => throw new Exception("unexpected page")
            };
            if(page==2)Assert.Contains("pageToken=a%2Bb%20%26%2F",req.RequestUri.Query);
            if(page==3)Assert.Contains("pageToken=next",req.RequestUri.Query);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(body)});
        });
        var models=await new LlmService(new HttpClient(handler)).LoadModelsAsync(new(){Provider=LlmProviderType.Gemini,ApiKey="fixture"});
        Assert.Equal(3,page);Assert.Equal(3,models.Count);
        Assert.Contains(models,m=>m.Id=="gemini-4-neon");Assert.Contains(models,m=>m.Id=="new-family");
        Assert.DoesNotContain(models,m=>m.Id=="embed");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GeminiCatalog_FailedLaterPageDoesNotReturnPartialList(bool cycle)
    {
        int page=0;
        var handler=new MockHttpHandler(_=>Task.FromResult(page++==0||cycle
            ? new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("""{"models":[{"name":"models/gemini-test","supportedGenerationMethods":["generateContent"]}],"nextPageToken":"repeat"}""")}
            : new HttpResponseMessage(HttpStatusCode.NotFound){Content=new StringContent("fixture-secret")}));
        var error=await Record.ExceptionAsync(()=>new LlmService(new HttpClient(handler)).LoadModelsAsync(new(){Provider=LlmProviderType.Gemini,ApiKey="fixture-secret"}));
        Assert.NotNull(error);Assert.DoesNotContain("fixture-secret",error!.Message);
        Assert.Equal(2,page);
    }

    [Fact]
    public async Task GeminiConnection_DoesNotClaimSelectedMissingModelWorks()
    {
        var handler=new MockHttpHandler(_=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {Content=new StringContent("""{"models":[{"name":"models/gemini-4-neon","supportedGenerationMethods":["generateContent"]}]}""")}));
        var cfg=new ProviderConfig{Provider=LlmProviderType.Gemini,ApiKey="fixture",SelectedModel="models/gemini-old"};
        var svc=new LlmService(new HttpClient(handler));
        var result=await svc.TestConnectionAsync(cfg);
        Assert.False(result.Ok);Assert.Single(result.Models);Assert.Contains("không có",result.Message);
        Assert.Equal("models/gemini-old",cfg.SelectedModel);
        cfg.SelectedModel="models/gemini-4-neon";
        result=await svc.TestConnectionAsync(cfg);
        Assert.True(result.Ok);Assert.Contains("Chưa kiểm tra quyền",result.Message);
    }

    [Fact]
    public async Task GeminiText404_IsActionableAndDoesNotEchoProviderBody()
    {
        var handler=new MockHttpHandler(_=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound){Content=new StringContent("fixture-secret")}));
        var cfg=new ProviderConfig{Provider=LlmProviderType.Gemini,ApiKey="fixture-secret",SelectedModel="models/gemini-old"};
        var error=await Assert.ThrowsAsync<HttpRequestException>(()=>new LlmService(new HttpClient(handler)).SendChatAsync(cfg,new[]{("user","test")}));
        Assert.Contains("HTTP 404",error.Message);Assert.Contains("Tải lại danh sách",error.Message);
        Assert.DoesNotContain("fixture-secret",error.Message);Assert.Single(handler.Requests);
        Assert.Equal("/v1beta/models/gemini-old:generateContent",handler.Requests[0].RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task LoadModels_Claude_UsesAnthropicHeaders()
    {
        var handler = new MockHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""
                {
                  "data": [
                    { "id": "claude-sonnet-4-20250514", "display_name": "Claude Sonnet 4" },
                    { "id": "claude-3-5-haiku-20241022", "display_name": "Claude 3.5 Haiku" }
                  ]
                }
                """, Encoding.UTF8, "application/json")
        }));

        var svc = new LlmService(new HttpClient(handler));
        var models = await svc.LoadModelsAsync(new ProviderConfig
        {
            Provider = LlmProviderType.Claude,
            ApiKey = "sk-ant-test"
        });

        Assert.Equal(2, models.Count);
        Assert.Equal("claude-sonnet-4-20250514", models[0].Id);
        Assert.Equal("sk-ant-test", handler.Requests[0].Headers.GetValues("x-api-key").Single());
        Assert.Equal("2023-06-01", handler.Requests[0].Headers.GetValues("anthropic-version").Single());
    }

    [Fact]
    public async Task Summarize_ClaudeAndGeminiAndOpenAI_ParseResponsesCorrectly()
    {
        // Claude
        var claudeHandler = new MockHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""
                { "content": [ { "type": "text", "text": "## Tóm tắt\n- Chốt release thứ 6." } ] }
                """, Encoding.UTF8, "application/json")
        }));
        var claudeSvc = new LlmService(new HttpClient(claudeHandler));
        var claudeOut = await claudeSvc.SummarizeMeetingAsync(
            new ProviderConfig { Provider = LlmProviderType.Claude, ApiKey = "sk-ant", SelectedModel = "claude-sonnet-4-20250514" },
            "[00:01] Chúng ta sẽ release bản mới vào thứ 6.",
            "standard", null);
        Assert.Contains("Chốt release thứ 6", claudeOut);

        // Gemini
        var geminiHandler = new MockHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""
                { "candidates": [ { "content": { "parts": [ { "text": "## Tóm tắt Gemini\n- Hoàn thành API." } ] } } ] }
                """, Encoding.UTF8, "application/json")
        }));
        var geminiSvc = new LlmService(new HttpClient(geminiHandler));
        var geminiOut = await geminiSvc.SummarizeMeetingAsync(
            new ProviderConfig { Provider = LlmProviderType.Gemini, ApiKey = "AIza", SelectedModel = "gemini-2.5-flash" },
            "[00:01] API đã hoàn thành.",
            "executive", null);
        Assert.Contains("Hoàn thành API", geminiOut);

        // OpenAI
        var openAiHandler = new MockHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""
                { "choices": [ { "message": { "content": "## Tóm tắt OpenAI\n- Đã thống nhất ngân sách." } } ] }
                """, Encoding.UTF8, "application/json")
        }));
        var openAiSvc = new LlmService(new HttpClient(openAiHandler));
        var openAiOut = await openAiSvc.SummarizeMeetingAsync(
            new ProviderConfig { Provider = LlmProviderType.OpenAI, ApiKey = "sk-1", SelectedModel = "gpt-4o-mini" },
            "[00:01] Ngân sách đã chốt.",
            "standard", null);
        Assert.Contains("ngân sách", openAiOut);
    }

    [Fact]
    public async Task Summarize_LongTranscript_TriggersMapReduceAndCombinesParts()
    {
        int callCount = 0;
        var handler = new MockHttpHandler(_ =>
        {
            callCount++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($$"""
                    { "choices": [ { "message": { "content": "Kết quả lần gọi {{callCount}}" } } ] }
                    """, Encoding.UTF8, "application/json")
            });
        });

        var svc = new LlmService(new HttpClient(handler));
        // Build a >25,000 char transcript for Ollama (budget 22,000 chars -> 2 map calls + 1 reduce = 3 calls)
        var longTranscript = string.Join("\n", Enumerable.Range(1, 450).Select(i =>
            $"[{i / 60:D2}:{i % 60:D2}] Nội dung thảo luận chi tiết số {i} về kế hoạch triển khai hệ thống ERP."));

        var progressMessages = new List<string>();
        var result = await svc.SummarizeMeetingAsync(
            new ProviderConfig { Provider = LlmProviderType.Ollama, SelectedModel = "llama3.1" },
            longTranscript,
            "standard",
            null,
            onProgress: msg => progressMessages.Add(msg));

        Assert.True(callCount >= 3, $"Expected >= 3 Map-Reduce calls, got {callCount}");
        Assert.Contains("Kết quả lần gọi", result);
        Assert.Contains(progressMessages, m => m.Contains("tổng hợp"));
    }

    private static HttpResponseMessage OpenAiReply(string text, string reason = "stop") =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(
                new { choices = new[] { new { message = new { content = text }, finish_reason = reason } } }))
        };

    [Fact]
    public async Task Summarize_HierarchicalReduction_EnforcesEachRequestBudget()
    {
        int mapCount = 0, reduceCount = 0;
        MockHttpHandler? handler = null;
        handler = new MockHttpHandler(_ =>
        {
            using var json = System.Text.Json.JsonDocument.Parse(handler!.RequestBodies.Last());
            var messages = json.RootElement.GetProperty("messages").EnumerateArray().ToArray();
            int chars = messages.Sum(m => m.GetProperty("content").GetString()!.Length);
            Assert.True(chars <= 22000, $"Request had {chars} chars");
            string user = messages.Last().GetProperty("content").GetString()!;
            if (user.StartsWith("Đây là phần"))
            {
                mapCount++;
                return Task.FromResult(OpenAiReply($"[MAP_{mapCount}] " + new string('m', 14000)));
            }
            if (user.StartsWith("Rút gọn"))
            {
                reduceCount++;
                return Task.FromResult(OpenAiReply("Evidence retained " + new string('s', 2000)));
            }
            Assert.Contains("Evidence retained", user);
            return Task.FromResult(OpenAiReply("FINAL_MINUTES"));
        });
        using var http = new HttpClient(handler);
        var svc = new LlmService(http);
        string transcript = string.Join("\n", Enumerable.Range(0, 900).Select(i => $"[{i:D4}] " + new string('a', 90)));
        var result = await svc.SummarizeMeetingAsync(new ProviderConfig { Provider = LlmProviderType.Ollama },
            transcript, "standard", null);
        Assert.True(mapCount >= 4);
        Assert.True(reduceCount >= 2);
        Assert.Equal("FINAL_MINUTES", result);
    }

    [Fact]
    public async Task Summarize_ReductionNotShrinking_FailsInsteadOfLooping()
    {
        int calls = 0;
        var handler = new MockHttpHandler(_ =>
        {
            calls++;
            return Task.FromResult(OpenAiReply(new string('x', 22000)));
        });
        using var http = new HttpClient(handler);
        var svc = new LlmService(http);
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.SummarizeMeetingAsync(
            new ProviderConfig { Provider = LlmProviderType.Ollama }, new string('a', 44000), "standard", null));
        Assert.InRange(calls, 4, 20);
    }

    [Theory]
    [InlineData(LlmProviderType.OpenAI, "{\"choices\":[{\"finish_reason\":\"length\",\"message\":{\"content\":\"partial\"}}]}")]
    [InlineData(LlmProviderType.Gemini, "{\"candidates\":[{\"finishReason\":\"MAX_TOKENS\",\"content\":{\"parts\":[{\"text\":\"partial\"}]}}]}")]
    [InlineData(LlmProviderType.Claude, "{\"stop_reason\":\"max_tokens\",\"content\":[{\"type\":\"text\",\"text\":\"partial\"}]}")]
    [InlineData(LlmProviderType.Groq, "{\"choices\":[{\"finish_reason\":\"content_filter\",\"message\":{\"content\":\"partial\"}}]}")]
    public async Task Summarize_ExplicitIncompleteReason_RejectsPartialText(LlmProviderType provider, string response)
    {
        var handler = new MockHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent(response) }));
        using var http = new HttpClient(handler);
        var svc = new LlmService(http);
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.SummarizeMeetingAsync(
            new ProviderConfig { Provider = provider, ApiKey = "fixture-key" }, "Meeting transcript", "standard", null));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Chat_LongMeeting_SearchesLateRelevantTextAndBoundsTotalContext()
    {
        var handler = new MockHttpHandler(_ => Task.FromResult(OpenAiReply("found")));
        using var http = new HttpClient(handler);
        var svc = new LlmService(http);
        string filler = string.Join("\n", Enumerable.Range(0, 800).Select(i => $"[{i:D4}] " + new string('a', 90)));
        var record = new MeetingRecord
        {
            FullTranscript = filler + "\n[55:00] Mã nghiệm thu XZ-742 đã phê duyệt. LATE_MATCH_742\n" + filler,
            Notes = new string('n', 50000),
            SummaryMarkdown = new string('s', 50000),
            ChatHistory = new() { new() { Role = "assistant", Content = new string('h', 50000) } }
        };
        var result = await svc.ChatAboutMeetingAsync(new ProviderConfig { Provider = LlmProviderType.Ollama }, record, "ma nghiem thu XZ-742?");
        Assert.Equal("found", result);
        using var json = System.Text.Json.JsonDocument.Parse(handler.RequestBodies.Single());
        var messages = json.RootElement.GetProperty("messages").EnumerateArray().ToArray();
        Assert.Contains("LATE_MATCH_742", messages[0].GetProperty("content").GetString()!);
        Assert.True(messages.Sum(m => m.GetProperty("content").GetString()!.Length) <= 22000);
    }

    [Fact]
    public void SplitTranscript_PreservesEveryCharacterAndUnicodeBoundary()
    {
        const string text = "123456😀\nViệt Nam\n日本語 123456789";
        var parts = LlmService.SplitTranscriptForMapReduce(text, 7);
        Assert.Equal(text, string.Concat(parts));
        Assert.All(parts, part =>
        {
            Assert.InRange(part.Length, 1, 7);
            Assert.False(char.IsHighSurrogate(part[^1]));
            Assert.False(char.IsLowSurrogate(part[0]));
        });
    }

    [Fact]
    public async Task SendChat_RetriesTransient429AndSucceeds()
    {
        int attempts = 0;
        var handler = new MockHttpHandler(_ =>
        {
            attempts++;
            if (attempts == 1)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                {
                    Content = new StringContent("""{"error":{"message":"Rate limited"}}""", Encoding.UTF8, "application/json")
                });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"choices":[{"message":{"content":"Thành công sau retry"}}]}""", Encoding.UTF8, "application/json")
            });
        });

        var svc = new LlmService(new HttpClient(handler));
        var output = await svc.SummarizeMeetingAsync(
            new ProviderConfig { Provider = LlmProviderType.OpenAI, ApiKey = "sk-test", SelectedModel = "gpt-4o-mini" },
            "[00:01] Test retry.",
            "standard", null);

        Assert.Equal(2, attempts);
        Assert.Equal("Thành công sau retry", output);
    }

    [Fact]
    public async Task SendChat_StripsThinkTagsAndSkipsGeminiThoughtParts()
    {
        var openAiHandler = new MockHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""
                {"choices":[{"message":{"content":"<think>suy luận nội bộ</think>\n## Tóm tắt sạch\n- Chốt kế hoạch."}}]}
                """, Encoding.UTF8, "application/json")
        }));
        var openAiSvc = new LlmService(new HttpClient(openAiHandler));
        var cleaned = await openAiSvc.SummarizeMeetingAsync(
            new ProviderConfig { Provider = LlmProviderType.DeepSeek, ApiKey = "ds-1", SelectedModel = "deepseek-reasoner" },
            "[00:01] Chốt kế hoạch.", "standard", null);
        Assert.DoesNotContain("suy luận nội bộ", cleaned);
        Assert.StartsWith("## Tóm tắt sạch", cleaned);

        var geminiHandler = new MockHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""
                {
                  "candidates": [{
                    "content": {
                      "parts": [
                        { "thought": true, "text": "internal chain of thought" },
                        { "text": "## Biên bản chuẩn" }
                      ]
                    }
                  }]
                }
                """, Encoding.UTF8, "application/json")
        }));
        var geminiSvc = new LlmService(new HttpClient(geminiHandler));
        var gOut = await geminiSvc.SummarizeMeetingAsync(
            new ProviderConfig { Provider = LlmProviderType.Gemini, ApiKey = "AIza-1", SelectedModel = "gemini-2.5-pro" },
            "[00:01] Biên bản.", "standard", null);
        Assert.Equal("## Biên bản chuẩn", gOut);
    }

    [Fact]
    public async Task OfflineBuiltIn_SummarizesAndAnswersQuestionsWithZeroApiCalls()
    {
        var handler = new MockHttpHandler(_ => throw new InvalidOperationException("OfflineBuiltIn must not make HTTP calls!"));
        var svc = new LlmService(new HttpClient(handler));
        var cfg = new ProviderConfig { Provider = LlmProviderType.OfflineBuiltIn };

        var models = await svc.LoadModelsAsync(cfg);
        Assert.Single(models);
        Assert.Equal("offline-vietnamese-nlp-v1", models[0].Id);

        var (ok, msg, testedModels) = await svc.TestConnectionAsync(cfg);
        Assert.True(ok);
        Assert.Single(testedModels);
        Assert.Contains("sẵn sàng", msg, StringComparison.OrdinalIgnoreCase);

        const string sampleTranscript = """
            [00:00] Anh Minh: Chào mọi người, hôm nay team mình họp chốt tiến độ dự án ERP quý 2.
            [00:15] Chị Lan: Nhóm thiết kế đã hoàn thành giao diện chính, nhưng đang gặp vướng mắc với API đồng bộ hóa đơn bị chậm.
            [00:40] Anh Minh: Chúng ta thống nhất ưu tiên xử lý lỗi đồng bộ trước ngày 15/05 để kịp bàn giao khách hàng.
            [01:05] Anh Tuấn: Em sẽ phụ trách kiểm tra và fix bug API đồng bộ, gửi báo cáo trước thứ 6 tuần này.
            [01:30] Chị Lan: Mình sẽ chuẩn bị tài liệu hướng dẫn sử dụng và gửi cho phòng kinh doanh vào ngày mai.
            [02:00] Anh Minh: Cuối cùng, chúng ta quyết định chốt lịch phát hành bản chính thức vào thứ 2 tuần sau.
            """;

        var standard = await svc.SummarizeMeetingAsync(cfg, sampleTranscript, "standard", null, "vi");
        Assert.Contains("Tóm tắt tổng quan", standard);
        Assert.Contains("Các quyết định đã thống nhất", standard);
        Assert.Contains("Action Items", standard);
        Assert.Contains("|", standard); // Markdown table
        Assert.Contains("Anh Tuấn", standard);
        Assert.Contains("Chị Lan", standard);
        Assert.Contains("Rủi ro", standard, StringComparison.OrdinalIgnoreCase);

        var exec = await svc.SummarizeMeetingAsync(cfg, sampleTranscript, "executive", null, "vi");
        Assert.Contains("Tóm tắt nhanh cho Lãnh đạo", exec);

        var standup = await svc.SummarizeMeetingAsync(cfg, sampleTranscript, "standup", null, "en");
        Assert.Contains("Standup", standup);

        var meeting = new MeetingRecord
        {
            Title = "Họp ERP Q2",
            FullTranscript = sampleTranscript,
            SummaryMarkdown = standard
        };

        var actionAnswer = await svc.ChatAboutMeetingAsync(cfg, meeting, "Liệt kê các đầu việc và deadline?");
        Assert.Contains("Các đầu việc & thời hạn", actionAnswer);
        Assert.Contains("Anh Tuấn", actionAnswer);

        var emailAnswer = await svc.ChatAboutMeetingAsync(cfg, meeting, "Viết email follow-up gửi team");
        Assert.Contains("**Tiêu đề:**", emailAnswer);
        Assert.Contains("Họp ERP Q2", emailAnswer);

        var searchAnswer = await svc.ChatAboutMeetingAsync(cfg, meeting, "API đồng bộ bị gì?");
        Assert.Contains("[00:15]", searchAnswer);

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public void NormalizeAlternatingTurns_MergesConsecutiveSameRoleAndHandlesLeadingAssistant()
    {
        var turns = new List<(string Role, string Content)>
        {
            ("assistant", "Chào bạn"),
            ("user", "Câu hỏi 1"),
            ("user", "Câu hỏi 2"),
            ("assistant", "Trả lời 1"),
            ("assistant", "Trả lời 2"),
            ("user", "Câu hỏi 3")
        };

        var normalized = LlmService.NormalizeAlternatingTurns(turns);
        Assert.Equal(5, normalized.Count);
        Assert.Equal("user", normalized[0].Role);
        Assert.Equal("assistant", normalized[1].Role);
        Assert.Equal("user", normalized[2].Role);
        Assert.Contains("Câu hỏi 1", normalized[2].Content);
        Assert.Contains("Câu hỏi 2", normalized[2].Content);
        Assert.Equal("assistant", normalized[3].Role);
        Assert.Contains("Trả lời 1", normalized[3].Content);
        Assert.Contains("Trả lời 2", normalized[3].Content);
        Assert.Equal("user", normalized[4].Role);
    }

    [Fact]
    public void OfflineBuiltIn_FiltersNonSpeakerLabelsAndAutoDetectsEnglishWhenSameLanguage()
    {
        const string viWithLabels = """
            Lưu ý: cần kiểm tra máy chủ trước ngày 20/06.
            Bước 1: Anh Hải sẽ phụ trách sao lưu cơ sở dữ liệu vào thứ 5.
            Kết luận: thống nhất triển khai bản vá cuối tuần này.
            """;

        var viOut = LocalExtractiveSummarizer.Summarize(viWithLabels, "standard", "vi");
        Assert.DoesNotContain("Thành phần phát biểu ghi nhận:** Lưu ý", viOut);
        Assert.DoesNotContain("Thành phần phát biểu ghi nhận:** Bước 1", viOut);
        Assert.DoesNotContain("Thành phần phát biểu ghi nhận:** Kết luận", viOut);
        Assert.Contains("Anh Hải", viOut);

        const string enTranscript = """
            [00:00] Alice: Welcome everyone, today we finalized the Q3 product roadmap and agreed to ship on Friday.
            [00:25] Bob: I will prepare the release notes and deploy the backend service before Thursday afternoon.
            [00:50] Alice: Note: there is a potential delay risk with the third-party payment gateway integration.
            """;

        var enOut = LocalExtractiveSummarizer.Summarize(enTranscript, "standard", "same");
        Assert.Contains("## 1. Executive Summary", enOut);
        Assert.Contains("## 4. Action Items", enOut);
        Assert.DoesNotContain("Detected Speakers:** Note", enOut);
    }
}


