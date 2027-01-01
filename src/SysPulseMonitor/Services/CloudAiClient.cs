using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SysPulseMonitor.Services;

public enum CloudAiProvider { OpenAI, Gemini, Claude, Groq }
public sealed record CloudAiTurn(string Role, string Text);
public sealed class CloudAiException(string message) : Exception(message)
{
    public string LocalizedMessage(bool vi)
    {
        if(!vi)return Message;
        return Message switch
        {
            "API key missing or invalid format."=>"Thiếu khóa API hoặc định dạng khóa không hợp lệ.",
            "HTTP 401: API key / authentication failed."=>"HTTP 401: Không xác thực được khóa API.",
            "HTTP 403: access denied."=>"HTTP 403: Không có quyền truy cập.",
            "HTTP 404: endpoint or model unavailable."=>"HTTP 404: Địa chỉ API hoặc mô hình không khả dụng.",
            "HTTP 429: quota / rate limit."=>"HTTP 429: Đã vượt hạn mức hoặc giới hạn tần suất.",
            "Provider response exceeds 2 MiB."=>"Phản hồi của nhà cung cấp vượt quá 2 MiB.",
            "Model catalog exceeds limit; no partial list saved."=>"Danh sách mô hình vượt giới hạn; không lưu danh sách thiếu.",
            "Invalid model pagination; no partial list saved."=>"Phân trang danh sách mô hình không hợp lệ; không lưu danh sách thiếu.",
            "Model catalog exceeds page limit; no partial list saved."=>"Danh sách mô hình vượt giới hạn số trang; không lưu danh sách thiếu.",
            "Select a valid model ID."=>"Chọn mã mô hình hợp lệ.",
            "Invalid or oversized chat context."=>"Ngữ cảnh trò chuyện không hợp lệ hoặc vượt giới hạn.",
            "Provider returned no text."=>"Nhà cung cấp không trả về nội dung.",
            "Provider returned oversized text."=>"Nội dung phản hồi vượt giới hạn.",
            _ when Message.StartsWith("HTTP ",StringComparison.Ordinal)&&Message.Length>=8&&int.TryParse(Message.Substring(5,3),out int code)=>$"HTTP {code}: Yêu cầu tới nhà cung cấp thất bại.",
            _=>"Yêu cầu AI thất bại. Kiểm tra kết nối và cấu hình API."
        };
    }
}

/// <summary>Explicit text-only requests. No tools, automatic fallback, telemetry, retry or background requests.</summary>
public sealed class CloudAiClient : IDisposable
{
    private readonly HttpClient _http;
    public CloudAiClient(HttpMessageHandler? handler = null)
    {
        _http = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        _http.Timeout = Timeout.InfiniteTimeSpan;
    }
    public static string Host(CloudAiProvider p) => p switch
    {
        CloudAiProvider.OpenAI => "https://api.openai.com/v1/",
        CloudAiProvider.Gemini => "https://generativelanguage.googleapis.com/v1beta/",
        CloudAiProvider.Claude => "https://api.anthropic.com/v1/",
        CloudAiProvider.Groq => "https://api.groq.com/openai/v1/",
        _ => throw new ArgumentOutOfRangeException(nameof(p))
    };
    private static void ValidateKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 4096 || key.Any(c => c < 33 || c > 126))
            throw new CloudAiException("API key missing or invalid format.");
    }
    private static bool ValidModel(string id) => id.Length is >0 and <=256 && Regex.IsMatch(id, @"\A[A-Za-z0-9][A-Za-z0-9._:/-]*\z") && !id.Contains("..");
    private HttpRequestMessage Request(CloudAiProvider p, string key, HttpMethod method, string relative)
    {
        ValidateKey(key);
        var req = new HttpRequestMessage(method, Host(p) + relative);
        if (p == CloudAiProvider.Gemini) req.Headers.Add("x-goog-api-key", key);
        else if (p == CloudAiProvider.Claude)
        {
            req.Headers.Add("x-api-key", key);
            req.Headers.Add("anthropic-version", "2023-06-01");
        }
        else req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return req;
    }
    private async Task<JsonDocument> JsonAsync(HttpRequestMessage request, CancellationToken token)
    {
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            int code=(int)response.StatusCode;
            // Never include server response bodies, request headers or secrets in errors.
            throw new CloudAiException(code switch {401 => "HTTP 401: API key / authentication failed.",403 => "HTTP 403: access denied.",404 => "HTTP 404: endpoint or model unavailable.",429 => "HTTP 429: quota / rate limit.",_ => $"HTTP {code}: provider request failed."});
        }
        const int max=2*1024*1024;
        if(response.Content.Headers.ContentLength > max) throw new CloudAiException("Provider response exceeds 2 MiB.");
        using var stream=await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var output=new MemoryStream();
        var buffer=new byte[8192];
        int read;
        while((read=await stream.ReadAsync(buffer.AsMemory(),token).ConfigureAwait(false))!=0)
        {
            if(output.Length+read>max)throw new CloudAiException("Provider response exceeds 2 MiB.");
            output.Write(buffer,0,read);
        }
        return JsonDocument.Parse(output.ToArray(),new JsonDocumentOptions{MaxDepth=48});
    }
    private static string? Str(JsonElement value,string name) => value.TryGetProperty(name,out var p)&&p.ValueKind==JsonValueKind.String?p.GetString():null;
    private static bool True(JsonElement value,string name) => value.TryGetProperty(name,out var p)&&p.ValueKind==JsonValueKind.True;
    public async Task<IReadOnlyList<string>> ListModelsAsync(CloudAiProvider provider,string key,CancellationToken token)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        var ids=new HashSet<string>(StringComparer.Ordinal);
        var seen=new HashSet<string>(StringComparer.Ordinal);
        string? cursor=null;
        for(int page=0;page<100;page++)
        {
            string path=provider==CloudAiProvider.Gemini ? "models?pageSize=100" : provider==CloudAiProvider.Claude ? "models?limit=100" : "models";
            if(cursor!=null) path+=(path.Contains('?')?"&":"?")+(provider==CloudAiProvider.Gemini?"pageToken":provider==CloudAiProvider.Claude?"after_id":"after")+"="+Uri.EscapeDataString(cursor);
            using var req=Request(provider,key,HttpMethod.Get,path);
            using var doc=await JsonAsync(req,deadline.Token).ConfigureAwait(false);
            var root=doc.RootElement;
            foreach(var item in root.GetProperty(provider==CloudAiProvider.Gemini?"models":"data").EnumerateArray())
            {
                string? id=Str(item,provider==CloudAiProvider.Gemini?"name":"id");
                if(provider==CloudAiProvider.Gemini)
                {
                    if(id==null||!id.StartsWith("models/",StringComparison.Ordinal)||
                       !item.TryGetProperty("supportedGenerationMethods",out var methods)||
                       !methods.EnumerateArray().Any(x=>x.GetString()=="generateContent")) continue;
                    id=id["models/".Length..];
                    if(id.Contains('/'))continue;
                }
                if(id!=null&&ValidModel(id))ids.Add(id);
                if(ids.Count>10000)throw new CloudAiException("Model catalog exceeds limit; no partial list saved.");
            }
            bool more=provider==CloudAiProvider.Gemini ? !string.IsNullOrEmpty(Str(root,"nextPageToken")) : True(root,"has_more");
            if(!more)return ids.OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ToArray();
            cursor=Str(root,provider==CloudAiProvider.Gemini?"nextPageToken":"last_id");
            if(string.IsNullOrEmpty(cursor)||cursor.Length>4096||!seen.Add(cursor))throw new CloudAiException("Invalid model pagination; no partial list saved.");
        }
        throw new CloudAiException("Model catalog exceeds page limit; no partial list saved.");
    }

    // Prepare a request without mutating visible history or committed context.
    // A different model is an explicit new context; old turns never cross the boundary.
    public static List<CloudAiTurn> PrepareTurns(IReadOnlyList<CloudAiTurn> prior,string committedModel,string requestedModel,string question)
    {
        var turns=(string.Equals(committedModel,requestedModel,StringComparison.Ordinal)?prior:Array.Empty<CloudAiTurn>())
            .Append(new CloudAiTurn("user",question)).ToList();
        while(turns.Count>21||turns.Sum(x=>(long)x.Text.Length)>32000)
        {
            if(turns.Count<=1)break;
            turns.RemoveRange(0,Math.Min(2,turns.Count-1));
        }
        return turns;
    }

    public async Task<string> AskAsync(CloudAiProvider provider,string key,string model,IReadOnlyList<CloudAiTurn> turns,CancellationToken token)
    {
        if(!ValidModel(model)||provider==CloudAiProvider.Gemini&&model.Contains('/'))throw new CloudAiException("Select a valid model ID.");
        if(turns.Count is <1 or >21 || turns.Sum(t=>(long)t.Text.Length)>32000 || turns.Any(t=>t.Role is not ("user" or "assistant")||string.IsNullOrWhiteSpace(t.Text))||turns[^1].Role!="user")
            throw new CloudAiException("Invalid or oversized chat context.");
        const string instruction="You are Pulse, a computer troubleshooting advisor. Provide concise, factual, safe troubleshooting guidance. You cannot operate the device or see its files, sensors or screen unless the user explicitly describes them. Do not claim actions were performed. Distinguish uncertainty. Reply in the user's language.";
        string path;
        object payload;
        if(provider==CloudAiProvider.Gemini)
        {
            path="models/"+Uri.EscapeDataString(model)+":generateContent";
            payload=new {systemInstruction=new {parts=new[]{new{text=instruction}}},contents=turns.Select(t=>new{role=t.Role=="assistant"?"model":"user",parts=new[]{new{text=t.Text}}}),generationConfig=new{maxOutputTokens=2048}};
        }
        else if(provider==CloudAiProvider.Claude)
        {
            path="messages";
            payload=new {model,system=instruction,max_tokens=2048,messages=turns.Select(t=>new{role=t.Role,content=t.Text})};
        }
        else
        {
            path="chat/completions";
            var messages=new List<object>{new{role="system",content=instruction}};
            messages.AddRange(turns.Select(t=>(object)new{role=t.Role,content=t.Text}));
            payload=new {model,messages,max_completion_tokens=2048,stream=false};
        }
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));
        using var req=Request(provider,key,HttpMethod.Post,path);
        req.Content=new StringContent(JsonSerializer.Serialize(payload),Encoding.UTF8,"application/json");
        using var doc=await JsonAsync(req,deadline.Token).ConfigureAwait(false);
        var root=doc.RootElement;
        string? result;
        if(provider==CloudAiProvider.Gemini)
            result=string.Join("\n",root.GetProperty("candidates")[0].GetProperty("content").GetProperty("parts").EnumerateArray().Where(x=>!True(x,"thought")).Select(x=>Str(x,"text")).Where(x=>!string.IsNullOrWhiteSpace(x)));
        else if(provider==CloudAiProvider.Claude)
            result=string.Join("\n",root.GetProperty("content").EnumerateArray().Where(x=>Str(x,"type")=="text").Select(x=>Str(x,"text")).Where(x=>!string.IsNullOrWhiteSpace(x)));
        else result=Str(root.GetProperty("choices")[0].GetProperty("message"),"content");
        if(string.IsNullOrWhiteSpace(result))throw new CloudAiException("Provider returned no text.");
        if(result.Length>32000)throw new CloudAiException("Provider returned oversized text.");
        return result;
    }
    public void Dispose()=>_http.Dispose();
}
