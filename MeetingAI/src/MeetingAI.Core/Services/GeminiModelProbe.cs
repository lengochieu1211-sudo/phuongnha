using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MeetingAI.Core.Models;

namespace MeetingAI.Core.Services;

/// <summary>Explicit, single synthetic generation request. Never uploads audio or meeting text, never changes models or retries.</summary>
public sealed class GeminiModelProbe
{
    private static readonly HttpClient DefaultClient=new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(30)};
    private readonly HttpClient _http;
    public GeminiModelProbe(HttpClient? http=null)=>_http=http??DefaultClient;
    public async Task<(bool Ok,string Message)> TestAsync(ProviderConfig cfg,CancellationToken ct=default)
    {
        if(cfg.Provider!=LlmProviderType.Gemini||string.IsNullOrWhiteSpace(cfg.ApiKey))return(false,"Chưa nhập API Key Gemini.");
        string url=string.IsNullOrWhiteSpace(cfg.BaseUrl)?ProviderConfig.GetDefaultBaseUrl(LlmProviderType.Gemini):cfg.BaseUrl.TrimEnd('/');
        if(url!="https://generativelanguage.googleapis.com/v1beta"&&url!="https://generativelanguage.googleapis.com/v1")
            return (false,"Thử model chỉ kết nối tới địa chỉ Google Gemini chính thức.");
        string model=LlmService.NormalizeGeminiModel(cfg.SelectedModel);
        if(!Regex.IsMatch(model,@"^[A-Za-z0-9][A-Za-z0-9._-]{0,150}$"))return(false,"Chọn hoặc nhập đúng tên model.");
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            using var req=new HttpRequestMessage(HttpMethod.Post,url+"/models/"+Uri.EscapeDataString(model)+":generateContent");
            req.Headers.TryAddWithoutValidation("x-goog-api-key",cfg.ApiKey.Trim());
            req.Content=new StringContent("""{"contents":[{"role":"user","parts":[{"text":"Reply with only OK."}]}],"generationConfig":{"maxOutputTokens":256}}""",Encoding.UTF8,"application/json");
            using var response=await _http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,deadline.Token);
            if(!response.IsSuccessStatusCode)
            {
                int code=(int)response.StatusCode;
                string hint=code switch{401 or 403=>"Kiểm tra API Key và quyền dự án.",404=>"Model hoặc phiên bản API không khả dụng. Tải danh sách, chọn model khác.",429=>"Hết hạn mức hoặc API đang quá tải.",_=>"Kiểm tra model và kết nối."};
                return(false,$"Gemini HTTP {code}: {hint} Không tự gửi lại.");
            }
            const int limit=256*1024;
            if(response.Content.Headers.ContentLength is >limit)return(false,"Gemini trả HTTP 200 nhưng phản hồi quá lớn.");
            await using var stream=await response.Content.ReadAsStreamAsync(deadline.Token);
            using var memory=new MemoryStream();var buffer=new byte[8192];
            while(true)
            {int n=await stream.ReadAsync(buffer,deadline.Token);if(n==0)break;if(memory.Length+n>limit)return(false,"Gemini trả HTTP 200 nhưng phản hồi quá lớn.");memory.Write(buffer,0,n);}
            using var doc=JsonDocument.Parse(memory.ToArray());
            var root=doc.RootElement;
            bool text=root.ValueKind==JsonValueKind.Object&&root.TryGetProperty("candidates",out var candidates)&&candidates.ValueKind==JsonValueKind.Array&&
                candidates.EnumerateArray().Any(c=>c.ValueKind==JsonValueKind.Object&&c.TryGetProperty("content",out var content)&&content.ValueKind==JsonValueKind.Object&&content.TryGetProperty("parts",out var parts)&&parts.ValueKind==JsonValueKind.Array&&
                    parts.EnumerateArray().Any(p=>p.ValueKind==JsonValueKind.Object&&(!p.TryGetProperty("thought",out var thought)||thought.ValueKind!=JsonValueKind.True)&&p.TryGetProperty("text",out var t)&&t.ValueKind==JsonValueKind.String&&!string.IsNullOrWhiteSpace(t.GetString())));
            return text?(true,"Gemini đã tạo được văn bản thử. Chưa xác minh quyền Audio, hạn mức hoặc tốc độ thực tế."):
                (false,"Gemini trả HTTP 200 nhưng chưa có văn bản kết quả. Thử model khác hoặc kiểm tra hạn mức.");
        }
        catch(OperationCanceledException) when(!ct.IsCancellationRequested){return(false,"Gemini quá thời gian chờ. Không tự gửi lại.");}
        catch(HttpRequestException){return(false,"Không kết nối được Google Gemini. Không tự gửi lại.");}
        catch(JsonException){return(false,"Gemini trả dữ liệu không hợp lệ.");}
    }
}
