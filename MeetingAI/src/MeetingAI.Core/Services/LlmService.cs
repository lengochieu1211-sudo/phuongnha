using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MeetingAI.Core.Models;

namespace MeetingAI.Core.Services;

public sealed class LlmService
{
    private readonly HttpClient _http;
    public GeminiDirectAudioService DirectAudio { get; }

    public LlmService(HttpClient? httpClient = null)
    {
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        DirectAudio = new GeminiDirectAudioService(httpClient);
    }

    public async Task<List<ModelInfo>> LoadModelsAsync(ProviderConfig config, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (config.Provider == LlmProviderType.OfflineBuiltIn)
        {
            return new List<ModelInfo>
            {
                new()
                {
                    Id = "offline-vietnamese-nlp-v1",
                    DisplayName = "Bộ tóm tắt Nội bộ Offline v1 (Tiếng Việt + Anh · Không cần API)",
                    ContextInfo = "Chạy 100% trên máy"
                }
            };
        }

        var baseUrl = (string.IsNullOrWhiteSpace(config.BaseUrl)
            ? ProviderConfig.GetDefaultBaseUrl(config.Provider)
            : config.BaseUrl).TrimEnd('/');

        return config.Provider switch
        {
            LlmProviderType.Gemini => await LoadGeminiModelsAsync(baseUrl, config.ApiKey, ct),
            LlmProviderType.Claude => await LoadClaudeModelsAsync(baseUrl, config.ApiKey, ct),
            LlmProviderType.Ollama => await LoadOllamaModelsAsync(baseUrl, config.ApiKey, ct),
            _ => await LoadOpenAiCompatibleModelsAsync(baseUrl, config.ApiKey, config.Provider, ct)
        };
    }

    public async Task<(bool Ok, string Message, List<ModelInfo> Models)> TestConnectionAsync(ProviderConfig config, CancellationToken ct = default)
    {
        try
        {
            var models = await LoadModelsAsync(config, ct);
            if (config.Provider == LlmProviderType.OfflineBuiltIn)
            {
                return (true, "Bộ tóm tắt Nội bộ Offline đã sẵn sàng 100% — không cần API Key hay Internet!", models);
            }
            return (true, $"Kết nối thành công! Đã tải {models.Count} model từ {ProviderConfig.GetDisplayName(config.Provider)}.", models);
        }
        catch (Exception ex)
        {
            return (false, $"Kết nối thất bại: {ex.Message}", new List<ModelInfo>());
        }
    }

    public async Task<string> SummarizeMeetingAsync(
        ProviderConfig config,
        string transcript,
        string? templateId,
        string? customPrompt,
        string summaryLanguage = "vi",
        double temperature = 0.2,
        CancellationToken ct = default,
        Action<string>? onProgress = null)
    {
        if (string.IsNullOrWhiteSpace(transcript))
            throw new InvalidOperationException("Chưa có nội dung văn bản (transcript) để tóm tắt.");

        if (config.Provider == LlmProviderType.OfflineBuiltIn)
        {
            onProgress?.Invoke("Đang phân tích & tóm tắt nội bộ Offline (không cần API)...");
            return await Task.Run(() => LocalExtractiveSummarizer.Summarize(transcript, templateId, summaryLanguage), ct);
        }

        var template = SummaryTemplates.GetById(templateId);
        var systemPrompt = string.Equals(template.Id, "custom", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(customPrompt)
            ? customPrompt.Trim()
            : template.SystemPrompt;

        systemPrompt += "\nKhông tự xác định danh tính người nói, bổ sung số liệu, thời hạn hoặc người phụ trách chưa được nêu. " +
            "Nêu rõ các đoạn [Cần xác minh] hoặc [Nhãn giọng dự kiến] và giữ mốc thời gian làm bằng chứng. Phân biệt đề xuất với quyết định đã chốt.";
        var langInstruction = summaryLanguage switch
        {
            "en" => "\n\nIMPORTANT: Write the entire meeting summary in clear, professional English.",
            "same" => "\n\nQUAN TRỌNG: Viết bản tóm tắt theo cùng ngôn ngữ chính của cuộc họp.",
            _ => "\n\nQUAN TRỌNG: Viết toàn bộ bản tóm tắt bằng tiếng Việt tự nhiên, chuyên nghiệp, giữ nguyên các thuật ngữ chuyên ngành hoặc tên riêng nếu cần."
        };

        int maxSinglePassChars = GetSafeChunkCharBudget(config.Provider);
        if (transcript.Length <= maxSinglePassChars)
        {
            var messages = new List<(string Role, string Content)>
            {
                ("system", systemPrompt + langInstruction),
                ("user", $"Dưới đây là toàn bộ nội dung cuộc họp đã được chuyển đổi từ giọng nói sang văn bản:\n\n---\n{transcript}\n---\n\nHãy lập bản tóm tắt theo đúng yêu cầu.")
            };

            return await SendChatAsync(config, messages, temperature, ct);
        }

        // Map-Reduce for very long multi-hour meetings so smaller context models never fail
        var chunks = SplitTranscriptForMapReduce(transcript, maxSinglePassChars);
        var partialSummaries = new List<string>(chunks.Count);

        for (int i = 0; i < chunks.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            onProgress?.Invoke($"Cuộc họp dài — đang phân tích & tóm tắt phần {i + 1}/{chunks.Count}...");

            var mapMessages = new List<(string Role, string Content)>
            {
                ("system", "Bạn là thư ký cuộc họp AI. Hãy trích xuất đầy đủ các chủ đề thảo luận, quyết định, con số, tên người, deadline và đầu việc (Action Items) trong đoạn cuộc họp này. Không bỏ sót chi tiết quan trọng." + langInstruction),
                ("user", $"Đây là phần {i + 1}/{chunks.Count} của cuộc họp:\n\n---\n{chunks[i]}\n---")
            };
            var partial = await SendChatAsync(config, mapMessages, temperature, ct);
            partialSummaries.Add($"### Phần {i + 1}/{chunks.Count}\n{partial}");
        }

        onProgress?.Invoke($"Đang tổng hợp biên bản hoàn chỉnh từ {chunks.Count} phần...");
        var combined = string.Join("\n\n", partialSummaries);
        var reduceMessages = new List<(string Role, string Content)>
        {
            ("system", systemPrompt + langInstruction),
            ("user", $"Dưới đây là bản trích xuất chi tiết từ {chunks.Count} phần liên tiếp của cùng một cuộc họp dài. Hãy hợp nhất, loại bỏ trùng lặp và lập thành một biên bản cuộc họp hoàn chỉnh theo đúng cấu trúc yêu cầu:\n\n{combined}")
        };

        return await SendChatAsync(config, reduceMessages, temperature, ct);
    }

    public async Task<string> ChatAboutMeetingAsync(
        ProviderConfig config,
        MeetingRecord meeting,
        string userQuestion,
        double temperature = 0.3,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userQuestion))
            throw new ArgumentException("Câu hỏi không được để trống.");

        if (config.Provider == LlmProviderType.OfflineBuiltIn)
        {
            return await Task.Run(() => LocalExtractiveSummarizer.AnswerQuestionOffline(meeting, userQuestion), ct);
        }

        var contextBuilder = new StringBuilder();
        contextBuilder.AppendLine("Bạn là trợ lý AI phân tích cuộc họp. Hãy trả lời chính xác câu hỏi của người dùng dựa trên nội dung cuộc họp dưới đây. Nếu thông tin không xuất hiện trong cuộc họp, hãy nói rõ là không được đề cập.");
        contextBuilder.AppendLine($"Tiêu đề cuộc họp: {meeting.Title}");
        contextBuilder.AppendLine($"Thời gian: {meeting.CreatedAt:dd/MM/yyyy HH:mm}");
        bool hasUnverified = MeetingEvidence.ReviewCount(meeting) > 0;
        bool staleContext = meeting.SummaryNeedsReview || hasUnverified;
        if (hasUnverified)
            contextBuilder.AppendLine("Một số đoạn lời thoại cần xác minh đã được loại khỏi ngữ cảnh. Không suy diễn nội dung còn thiếu.");
        if (staleContext)
            contextBuilder.AppendLine("\nBiên bản trước đây chưa cập nhật. Chỉ đối chiếu lời thoại hiện có và ghi chú, không coi kết luận cũ là sự thật.");
        if (!staleContext && !string.IsNullOrWhiteSpace(meeting.SummaryMarkdown))
        {
            contextBuilder.AppendLine("\n=== TÓM TẮT HIỆN TẠI ===");
            contextBuilder.AppendLine(meeting.SummaryMarkdown);
        }
        if (!string.IsNullOrWhiteSpace(meeting.Notes))
        {
            contextBuilder.AppendLine("\n=== GHI CHÚ CỦA NGƯỜI DÙNG ===");
            contextBuilder.AppendLine(meeting.Notes);
        }
        string usableTranscript = MeetingEvidence.UsableTranscript(meeting);
        if (!string.IsNullOrWhiteSpace(usableTranscript))
        {
            int maxTranscriptForChat = GetSafeChunkCharBudget(config.Provider);
            var transcriptExcerpt = usableTranscript.Length > maxTranscriptForChat
                ? usableTranscript[..maxTranscriptForChat] + "\n...[đã rút gọn phần cuối do giới hạn ngữ cảnh]..."
                : usableTranscript;

            contextBuilder.AppendLine("\n=== TOÀN BỘ NỘI DUNG LỜI THOẠI (TRANSCRIPT) ===");
            contextBuilder.AppendLine(transcriptExcerpt);
        }

        var messages = new List<(string Role, string Content)>
        {
            ("system", contextBuilder.ToString())
        };

        foreach (var turn in staleContext ? Enumerable.Empty<MeetingChatMessage>() : meeting.ChatHistory.TakeLast(10))
        {
            var role = string.Equals(turn.Role, "assistant", StringComparison.OrdinalIgnoreCase) ? "assistant" : "user";
            messages.Add((role, turn.Content));
        }

        messages.Add(("user", userQuestion));
        return await SendChatAsync(config, messages, temperature, ct);
    }

    public async Task<string> SendChatAsync(
        ProviderConfig config,
        IReadOnlyList<(string Role, string Content)> messages,
        double temperature = 0.2,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        var model = string.IsNullOrWhiteSpace(config.SelectedModel)
            ? ProviderConfig.GetDefaultModel(config.Provider)
            : config.SelectedModel.Trim();

        var baseUrl = (string.IsNullOrWhiteSpace(config.BaseUrl)
            ? ProviderConfig.GetDefaultBaseUrl(config.Provider)
            : config.BaseUrl).TrimEnd('/');

        return config.Provider switch
        {
            LlmProviderType.Gemini => await SendGeminiChatAsync(baseUrl, config.ApiKey, model, messages, temperature, ct),
            LlmProviderType.Claude => await SendClaudeChatAsync(baseUrl, config.ApiKey, model, messages, temperature, ct),
            _ => await SendOpenAiCompatibleChatAsync(baseUrl, config.ApiKey, model, config.Provider, messages, temperature, ct)
        };
    }

    public static List<string> SplitTranscriptForMapReduce(string transcript, int maxChunkChars)
    {
        var chunks = new List<string>();
        if (transcript.Length <= maxChunkChars)
        {
            chunks.Add(transcript);
            return chunks;
        }

        var lines = transcript.Replace("\r\n", "\n").Split('\n');
        var current = new StringBuilder();
        foreach (var line in lines)
        {
            if (current.Length + line.Length + 1 > maxChunkChars && current.Length > 0)
            {
                chunks.Add(current.ToString().Trim());
                current.Clear();
            }

            if (line.Length > maxChunkChars)
            {
                for (int i = 0; i < line.Length; i += maxChunkChars)
                {
                    int len = Math.Min(maxChunkChars, line.Length - i);
                    chunks.Add(line.Substring(i, len));
                }
            }
            else
            {
                current.AppendLine(line);
            }
        }

        if (current.Length > 0)
        {
            chunks.Add(current.ToString().Trim());
        }

        return chunks;
    }

    private static int GetSafeChunkCharBudget(LlmProviderType provider) => provider switch
    {
        LlmProviderType.Gemini => 180_000,
        LlmProviderType.Claude => 140_000,
        LlmProviderType.OpenAI => 110_000,
        LlmProviderType.OpenRouter => 100_000,
        LlmProviderType.DeepSeek => 80_000,
        LlmProviderType.Groq => 24_000,
        LlmProviderType.Ollama => 22_000,
        _ => 28_000
    };

    private async Task<List<ModelInfo>> LoadOpenAiCompatibleModelsAsync(string baseUrl, string apiKey, LlmProviderType provider, CancellationToken ct)
    {
        RequireApiKeyIfCloud(provider, apiKey);

        var body = await SendWithRetryAsync(() =>
        {
            var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/models");
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
            }
            if (provider == LlmProviderType.OpenRouter)
            {
                req.Headers.TryAddWithoutValidation("HTTP-Referer", "https://meetingai.local");
                req.Headers.TryAddWithoutValidation("X-Title", "MeetingAI");
            }
            return req;
        }, ProviderConfig.GetDisplayName(provider), ct);

        var list = new List<ModelInfo>();
        using var doc = JsonDocument.Parse(body);

        JsonElement arrayEl;
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            arrayEl = doc.RootElement;
        }
        else if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            arrayEl = data;
        }
        else
        {
            return list;
        }

        foreach (var item in arrayEl.EnumerateArray())
        {
            string? id = null;
            if (item.ValueKind == JsonValueKind.String)
            {
                id = item.GetString();
            }
            else if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("id", out var idProp))
            {
                id = idProp.GetString();
            }
            if (string.IsNullOrWhiteSpace(id)) continue;

            if (provider == LlmProviderType.OpenAI && IsNonChatOpenAiModel(id))
                continue;

            var displayName = item.ValueKind == JsonValueKind.Object &&
                              item.TryGetProperty("name", out var nameProp) &&
                              !string.IsNullOrWhiteSpace(nameProp.GetString())
                ? $"{nameProp.GetString()} ({id})"
                : id;

            list.Add(new ModelInfo { Id = id, DisplayName = displayName });
        }

        return SortModelsNicely(list, provider);
    }

    private async Task<List<ModelInfo>> LoadOllamaModelsAsync(string baseUrl, string apiKey, CancellationToken ct)
    {
        try
        {
            var openAiStyle = await LoadOpenAiCompatibleModelsAsync(baseUrl, apiKey, LlmProviderType.Ollama, ct);
            if (openAiStyle.Count > 0) return openAiStyle;
        }
        catch
        {
            // Fall through to native Ollama /api/tags endpoint
        }

        var origin = baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
            ? baseUrl[..^3]
            : baseUrl;

        var body = await SendWithRetryAsync(
            () => new HttpRequestMessage(HttpMethod.Get, $"{origin.TrimEnd('/')}/api/tags"),
            "Ollama", ct);

        var list = new List<ModelInfo>();
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("models", out var models) && models.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in models.EnumerateArray())
            {
                var name = item.TryGetProperty("name", out var n) ? n.GetString() : null;
                if (!string.IsNullOrWhiteSpace(name))
                {
                    list.Add(new ModelInfo { Id = name, DisplayName = name });
                }
            }
        }
        return list.OrderBy(m => m.Id, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private async Task<List<ModelInfo>> LoadGeminiModelsAsync(string baseUrl, string apiKey, CancellationToken ct)
    {
        RequireApiKeyIfCloud(LlmProviderType.Gemini, apiKey);

        var url = $"{baseUrl}/models?pageSize=100";
        var body = await SendWithRetryAsync(() =>
        {
            var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey.Trim());
            return req;
        }, "Google Gemini", ct);

        var list = new List<ModelInfo>();
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("models", out var models) && models.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in models.EnumerateArray())
            {
                bool supportsGenerate = false;
                if (item.TryGetProperty("supportedGenerationMethods", out var methods) && methods.ValueKind == JsonValueKind.Array)
                {
                    foreach (var m in methods.EnumerateArray())
                    {
                        if (string.Equals(m.GetString(), "generateContent", StringComparison.OrdinalIgnoreCase))
                        {
                            supportsGenerate = true;
                            break;
                        }
                    }
                }
                if (!supportsGenerate) continue;

                var rawName = item.TryGetProperty("name", out var nameProp) ? nameProp.GetString() : null;
                if (string.IsNullOrWhiteSpace(rawName)) continue;

                var id = rawName.StartsWith("models/", StringComparison.OrdinalIgnoreCase)
                    ? rawName["models/".Length..]
                    : rawName;

                if (!id.Contains("gemini", StringComparison.OrdinalIgnoreCase) &&
                    !id.Contains("gemma", StringComparison.OrdinalIgnoreCase))
                    continue;

                var displayName = item.TryGetProperty("displayName", out var dp) && !string.IsNullOrWhiteSpace(dp.GetString())
                    ? $"{dp.GetString()} ({id})"
                    : id;

                list.Add(new ModelInfo { Id = id, DisplayName = displayName });
            }
        }

        return SortModelsNicely(list, LlmProviderType.Gemini);
    }

    private async Task<List<ModelInfo>> LoadClaudeModelsAsync(string baseUrl, string apiKey, CancellationToken ct)
    {
        RequireApiKeyIfCloud(LlmProviderType.Claude, apiKey);

        var body = await SendWithRetryAsync(() =>
        {
            var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/models?limit=100");
            req.Headers.TryAddWithoutValidation("x-api-key", apiKey.Trim());
            req.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
            return req;
        }, "Anthropic Claude", ct);

        var list = new List<ModelInfo>();
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in data.EnumerateArray())
            {
                var id = item.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
                if (string.IsNullOrWhiteSpace(id)) continue;

                var display = item.TryGetProperty("display_name", out var dn) && !string.IsNullOrWhiteSpace(dn.GetString())
                    ? $"{dn.GetString()} ({id})"
                    : id;

                list.Add(new ModelInfo { Id = id, DisplayName = display });
            }
        }

        return list;
    }

    private async Task<string> SendOpenAiCompatibleChatAsync(
        string baseUrl,
        string apiKey,
        string model,
        LlmProviderType provider,
        IReadOnlyList<(string Role, string Content)> messages,
        double temperature,
        CancellationToken ct)
    {
        RequireApiKeyIfCloud(provider, apiKey);

        var msgArray = new JsonArray();
        foreach (var (role, content) in messages)
        {
            msgArray.Add(new JsonObject
            {
                ["role"] = role,
                ["content"] = content
            });
        }

        var payload = new JsonObject
        {
            ["model"] = model,
            ["messages"] = msgArray
        };

        bool isReasoningModel = model.StartsWith("o1", StringComparison.OrdinalIgnoreCase) ||
                                model.StartsWith("o3", StringComparison.OrdinalIgnoreCase) ||
                                model.StartsWith("o4", StringComparison.OrdinalIgnoreCase) ||
                                model.StartsWith("gpt-5", StringComparison.OrdinalIgnoreCase);
        if (!isReasoningModel)
        {
            payload["temperature"] = temperature;
        }

        var payloadJson = payload.ToJsonString();
        var body = await SendWithRetryAsync(() =>
        {
            var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/chat/completions")
            {
                Content = new StringContent(payloadJson, Encoding.UTF8, "application/json")
            };
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
            }
            if (provider == LlmProviderType.OpenRouter)
            {
                req.Headers.TryAddWithoutValidation("HTTP-Referer", "https://meetingai.local");
                req.Headers.TryAddWithoutValidation("X-Title", "MeetingAI");
            }
            return req;
        }, ProviderConfig.GetDisplayName(provider), ct);

        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
            throw new InvalidOperationException("AI không trả về nội dung.");

        if (!choices[0].TryGetProperty("message", out var messageEl))
            throw new InvalidOperationException("Phản hồi từ AI không có trường message.");

        string rawText = string.Empty;
        if (messageEl.TryGetProperty("content", out var contentProp))
        {
            if (contentProp.ValueKind == JsonValueKind.String)
            {
                rawText = contentProp.GetString() ?? string.Empty;
            }
            else if (contentProp.ValueKind == JsonValueKind.Array)
            {
                var sb = new StringBuilder();
                foreach (var block in contentProp.EnumerateArray())
                {
                    if (block.TryGetProperty("text", out var t))
                        sb.Append(t.GetString());
                }
                rawText = sb.ToString();
            }
        }

        rawText = StripThinkingTags(rawText);
        if (string.IsNullOrWhiteSpace(rawText))
            throw new InvalidOperationException("AI trả về nội dung trống (có thể do bộ lọc an toàn hoặc hết token).");

        return rawText;
    }

    private async Task<string> SendGeminiChatAsync(
        string baseUrl,
        string apiKey,
        string model,
        IReadOnlyList<(string Role, string Content)> messages,
        double temperature,
        CancellationToken ct)
    {
        RequireApiKeyIfCloud(LlmProviderType.Gemini, apiKey);

        var cleanModel = model.StartsWith("models/", StringComparison.OrdinalIgnoreCase)
            ? model["models/".Length..]
            : model;

        var systemTexts = messages.Where(m => m.Role == "system").Select(m => m.Content).ToList();
        var normalizedTurns = NormalizeAlternatingTurns(messages.Where(m => m.Role != "system"));
        var contents = new JsonArray();
        foreach (var (role, content) in normalizedTurns)
        {
            contents.Add(new JsonObject
            {
                ["role"] = role == "assistant" ? "model" : "user",
                ["parts"] = new JsonArray { new JsonObject { ["text"] = content } }
            });
        }

        var payload = new JsonObject
        {
            ["contents"] = contents,
            ["generationConfig"] = new JsonObject
            {
                ["temperature"] = temperature
            }
        };

        if (systemTexts.Count > 0)
        {
            payload["systemInstruction"] = new JsonObject
            {
                ["parts"] = new JsonArray { new JsonObject { ["text"] = string.Join("\n\n", systemTexts) } }
            };
        }

        var payloadJson = payload.ToJsonString();
        var url = $"{baseUrl}/models/{Uri.EscapeDataString(cleanModel)}:generateContent";

        var body = await SendWithRetryAsync(() =>
        {
            var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(payloadJson, Encoding.UTF8, "application/json")
            };
            req.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey.Trim());
            return req;
        }, "Google Gemini", ct);

        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("candidates", out var candidates) || candidates.GetArrayLength() == 0)
            throw new InvalidOperationException("Gemini không trả về kết quả (có thể bị bộ lọc nội dung chặn).");

        var first = candidates[0];
        if (!first.TryGetProperty("content", out var contentEl) || !contentEl.TryGetProperty("parts", out var parts))
        {
            var reason = first.TryGetProperty("finishReason", out var fr) ? fr.GetString() : "UNKNOWN";
            throw new InvalidOperationException($"Gemini không thể tạo nội dung (Lý do: {reason}).");
        }

        var sb = new StringBuilder();
        foreach (var part in parts.EnumerateArray())
        {
            // Skip Gemini thought parts when present
            if (part.TryGetProperty("thought", out var isThought) && isThought.ValueKind == JsonValueKind.True)
                continue;
            if (part.TryGetProperty("text", out var txt))
                sb.Append(txt.GetString());
        }
        var result = sb.ToString().Trim();
        if (string.IsNullOrWhiteSpace(result))
            throw new InvalidOperationException("Gemini trả về nội dung trống (có thể hết token hoặc bị bộ lọc nội dung chặn).");
        return result;
    }

    private async Task<string> SendClaudeChatAsync(
        string baseUrl,
        string apiKey,
        string model,
        IReadOnlyList<(string Role, string Content)> messages,
        double temperature,
        CancellationToken ct)
    {
        RequireApiKeyIfCloud(LlmProviderType.Claude, apiKey);

        var systemPrompt = string.Join("\n\n", messages.Where(m => m.Role == "system").Select(m => m.Content));
        var normalizedTurns = NormalizeAlternatingTurns(messages.Where(m => m.Role != "system"));
        var msgArray = new JsonArray();
        foreach (var (role, content) in normalizedTurns)
        {
            msgArray.Add(new JsonObject
            {
                ["role"] = role == "assistant" ? "assistant" : "user",
                ["content"] = content
            });
        }

        var payload = new JsonObject
        {
            ["model"] = model,
            ["max_tokens"] = 8192,
            ["temperature"] = temperature,
            ["messages"] = msgArray
        };

        if (!string.IsNullOrWhiteSpace(systemPrompt))
        {
            payload["system"] = systemPrompt;
        }

        var payloadJson = payload.ToJsonString();
        var body = await SendWithRetryAsync(() =>
        {
            var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/messages")
            {
                Content = new StringContent(payloadJson, Encoding.UTF8, "application/json")
            };
            req.Headers.TryAddWithoutValidation("x-api-key", apiKey.Trim());
            req.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
            return req;
        }, "Anthropic Claude", ct);

        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("content", out var contentArr) || contentArr.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("Claude không trả về nội dung.");

        var sb = new StringBuilder();
        foreach (var block in contentArr.EnumerateArray())
        {
            if (block.TryGetProperty("type", out var t) && t.GetString() == "text" &&
                block.TryGetProperty("text", out var txt))
            {
                sb.Append(txt.GetString());
            }
        }
        var result = sb.ToString().Trim();
        if (string.IsNullOrWhiteSpace(result))
            throw new InvalidOperationException("Claude trả về nội dung trống.");
        return result;
    }

    /// <summary>
    /// Ensures chat history strictly alternates user/assistant roles and starts with a user turn,
    /// preventing HTTP 400 validation errors on Anthropic Claude and Google Gemini APIs.
    /// </summary>
    public static List<(string Role, string Content)> NormalizeAlternatingTurns(IEnumerable<(string Role, string Content)> turns)
    {
        var result = new List<(string Role, string Content)>();
        foreach (var (rawRole, content) in turns)
        {
            if (string.IsNullOrWhiteSpace(content)) continue;
            var role = string.Equals(rawRole, "assistant", StringComparison.OrdinalIgnoreCase) ? "assistant" : "user";
            if (result.Count == 0 && role == "assistant")
            {
                // Prepend minimal user placeholder if history begins with assistant
                result.Add(("user", "(Tiếp tục ngữ cảnh cuộc họp)"));
            }

            if (result.Count > 0 && result[^1].Role == role)
            {
                result[^1] = (role, result[^1].Content + "\n\n" + content);
            }
            else
            {
                result.Add((role, content));
            }
        }
        return result;
    }

    private static string StripThinkingTags(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var cleaned = System.Text.RegularExpressions.Regex.Replace(
            text,
            @"<think>[\s\S]*?</think>\s*",
            string.Empty,
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return cleaned.Trim();
    }

    private async Task<string> SendWithRetryAsync(
        Func<HttpRequestMessage> requestFactory,
        string providerName,
        CancellationToken ct)
    {
        const int maxAttempts = 3;
        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            HttpResponseMessage resp;
            try
            {
                using var req = requestFactory();
                resp = await _http.SendAsync(req, ct);
            }
            catch (HttpRequestException) when (attempt < maxAttempts)
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt * 2), ct);
                continue;
            }

            using (resp)
            {
                var body = await resp.Content.ReadAsStringAsync(ct);

                if (resp.IsSuccessStatusCode)
                    return body;

                bool isTransient = resp.StatusCode is HttpStatusCode.TooManyRequests
                    or HttpStatusCode.BadGateway
                    or HttpStatusCode.ServiceUnavailable
                    or HttpStatusCode.GatewayTimeout;

                if (isTransient && attempt < maxAttempts)
                {
                    var delay = TimeSpan.FromSeconds(attempt * 2);
                    if (resp.Headers.RetryAfter?.Delta is TimeSpan delta && delta > TimeSpan.Zero)
                    {
                        delay = delta > TimeSpan.FromSeconds(15) ? TimeSpan.FromSeconds(15) : delta;
                    }
                    await Task.Delay(delay, ct);
                    continue;
                }

                EnsureSuccess(resp, body, providerName);
            }
        }

        throw new HttpRequestException($"[{providerName}] Không thể kết nối sau {maxAttempts} lần thử.");
    }

    private static void RequireApiKeyIfCloud(LlmProviderType provider, string? apiKey)
    {
        if (provider is LlmProviderType.Ollama or LlmProviderType.CustomOpenAI)
            return;

        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException($"Vui lòng nhập API Key cho {ProviderConfig.GetDisplayName(provider)} trong phần Cài đặt.");
    }

    private static bool IsNonChatOpenAiModel(string id)
    {
        var lower = id.ToLowerInvariant();
        return lower.Contains("embedding") ||
               lower.Contains("dall-e") ||
               lower.Contains("tts-") ||
               lower.Contains("whisper") ||
               lower.Contains("moderation") ||
               lower.Contains("babbage") ||
               lower.Contains("davinci") ||
               lower.Contains("sora") ||
               lower.Contains("gpt-image") ||
               lower.Contains("transcribe") ||
               lower.Contains("realtime");
    }

    private static List<ModelInfo> SortModelsNicely(List<ModelInfo> list, LlmProviderType provider)
    {
        return list
            .GroupBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(m => GetModelPriority(m.Id, provider))
            .ThenBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static int GetModelPriority(string id, LlmProviderType provider)
    {
        var l = id.ToLowerInvariant();
        if (provider == LlmProviderType.OpenAI)
        {
            if (l.StartsWith("gpt-5")) return 0;
            if (l.StartsWith("gpt-4.1")) return 1;
            if (l.StartsWith("gpt-4o")) return 2;
            if (l.StartsWith("o4") || l.StartsWith("o3")) return 3;
            if (l.StartsWith("gpt-4")) return 4;
            return 5;
        }
        if (provider == LlmProviderType.Gemini)
        {
            if (l.Contains("gemini-3")) return 0;
            if (l.Contains("gemini-2.5-pro")) return 1;
            if (l.Contains("gemini-2.5-flash")) return 2;
            if (l.Contains("gemini-2.0-flash")) return 3;
            if (l.Contains("gemini-1.5")) return 4;
            return 5;
        }
        return 5;
    }

    private static void EnsureSuccess(HttpResponseMessage resp, string body, string providerName)
    {
        if (resp.IsSuccessStatusCode) return;
        if (resp.StatusCode == HttpStatusCode.Unauthorized)
            throw new HttpRequestException($"[{providerName}] HTTP 401: API Key không hợp lệ, hết hạn hoặc không đúng nhà cung cấp. Kiểm tra API Key và Base URL trong Cài đặt rồi thử lại.", null, resp.StatusCode);
        if (resp.StatusCode == HttpStatusCode.Forbidden)
            throw new HttpRequestException($"[{providerName}] HTTP 403: API Key chưa được cấp quyền sử dụng model hoặc dịch vụ. Kiểm tra quyền truy cập.", null, resp.StatusCode);

        string detail = body;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var err))
            {
                if (err.ValueKind == JsonValueKind.Object && err.TryGetProperty("message", out var msg))
                    detail = msg.GetString() ?? body;
                else if (err.ValueKind == JsonValueKind.String)
                    detail = err.GetString() ?? body;
            }
        }
        catch { }

        if (detail.Length > 350) detail = detail[..350] + "...";
        throw new HttpRequestException($"[{providerName}] HTTP {(int)resp.StatusCode}: {detail}");
    }
}
