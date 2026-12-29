using System.Collections.Specialized;
using System.Net;
using System.Text;

namespace MeetingAI.Core.Services;

// Thin adapters; the HTTP transport continues to stream directly to HttpListener,
// while native commands keep only bounded JSON in memory.
internal sealed class DispatchRequest : IDisposable
{
    private readonly HttpListenerRequest? _http;
    private readonly MemoryStream? _memory;
    public DispatchRequest(HttpListenerRequest http) => _http = http;
    public DispatchRequest(string method, string path, byte[] body)
    {
        HttpMethod = method;
        Url = new Uri("http://native.invalid" + path);
        _memory = new MemoryStream(body, writable: false);
    }
    public Uri? Url { get => _http?.Url ?? _url; private init => _url = value; }
    private Uri? _url;
    public string HttpMethod { get => _http?.HttpMethod ?? _method; private init => _method = value; }
    private string _method = "GET";
    public string? UserHostName => _http?.UserHostName;
    public NameValueCollection Headers => _http?.Headers ?? new NameValueCollection();
    public CookieCollection Cookies => _http?.Cookies ?? new CookieCollection();
    public NameValueCollection QueryString => _http?.QueryString ?? new NameValueCollection();
    public Stream InputStream => _http?.InputStream ?? _memory!;
    public long ContentLength64 => _http?.ContentLength64 ?? _memory!.Length;
    public Encoding ContentEncoding => _http?.ContentEncoding ?? Encoding.UTF8;
    public void Dispose() => _memory?.Dispose();
}

internal sealed class DispatchResponse : IDisposable
{
    private readonly HttpListenerResponse? _http;
    private readonly MemoryStream? _memory;
    private readonly NameValueCollection _headers = new();
    private int _status = 200;
    private long _length;
    private string? _type;
    public DispatchResponse(HttpListenerResponse http) => _http = http;
    public DispatchResponse() => _memory = new MemoryStream();
    public NameValueCollection Headers => _http?.Headers ?? _headers;
    public int StatusCode { get => _http?.StatusCode ?? _status; set { if (_http != null) _http.StatusCode = value; else _status = value; } }
    public long ContentLength64 { get => _http?.ContentLength64 ?? _length; set { if (_http != null) _http.ContentLength64 = value; else _length = value; } }
    public string? ContentType { get => _http?.ContentType ?? _type; set { if (_http != null) _http.ContentType = value; else _type = value; } }
    public Stream OutputStream => _http?.OutputStream ?? _memory!;
    public byte[] NativeBytes => _memory?.ToArray() ?? throw new InvalidOperationException();
    public void Close() => _http?.Close();
    public void Dispose() => _memory?.Dispose();
}
