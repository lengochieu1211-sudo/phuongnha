using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace SysPulseMonitor.Services;

// Versioned one-file transfer, only on a user-selected private IPv4 interface.
// No background listener, remote paths, commands, cloud service or implicit trust.
public sealed record LanTicket(string Ip,int Port,string CertificateSha256,string Token);
public sealed record LanOffer(string Token,string Name,long Size,string Sha256);
public sealed record LanReply(bool Accepted,string Code);
public static class LanFileTransfer
{
    public const long MaxFileBytes=2L*1024*1024*1024;
    internal const int MaxFrame=8192;
    public static bool IsPrivate(IPAddress ip,bool loopbackFixture=false)
    {
        if(ip.AddressFamily!=AddressFamily.InterNetwork)return false;
        var b=ip.GetAddressBytes();
        return (loopbackFixture&&IPAddress.IsLoopback(ip))||b[0]==10||b[0]==172&&b[1] is >=16 and <=31||b[0]==192&&b[1]==168||b[0]==169&&b[1]==254;
    }
    public static IReadOnlyList<IPAddress> LocalAddresses()=>NetworkInterface.GetAllNetworkInterfaces()
        .Where(n=>n.OperationalStatus==OperationalStatus.Up&&n.NetworkInterfaceType!=NetworkInterfaceType.Loopback)
        .SelectMany(n=>n.GetIPProperties().UnicastAddresses.Select(a=>a.Address))
        .Where(a=>IsPrivate(a)).Distinct().ToArray();
    private static bool Hex(string? text,int length)=>text!=null&&text.Length==length&&text.All(Uri.IsHexDigit);
    public static string EncodeTicket(LanTicket t)=>"SP1:"+Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(t));
    public static LanTicket DecodeTicket(string text,bool loopbackFixture=false)
    {
        if(text.Length>1024||!text.StartsWith("SP1:",StringComparison.Ordinal))throw new InvalidDataException("Invalid pairing code.");
        LanTicket t;
        try{t=JsonSerializer.Deserialize<LanTicket>(Convert.FromBase64String(text[4..]))??throw new InvalidDataException();}
        catch(Exception e) when(e is FormatException or JsonException){throw new InvalidDataException("Invalid pairing code.");}
        if(!IPAddress.TryParse(t.Ip,out var ip)||!IsPrivate(ip,loopbackFixture)||t.Port is <1 or >65535||
           !Hex(t.CertificateSha256,64)||!Hex(t.Token,32))throw new InvalidDataException("Invalid private-LAN pairing code.");
        return t;
    }
    public static bool ValidName(string? name)
    {
        if(string.IsNullOrWhiteSpace(name)||name.Length>255||name is "." or ".."||name.EndsWith('.')||name.EndsWith(' ')||
           name.Any(c=>char.IsControl(c)||c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|'||
                char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format))return false;
        string stem=name.Split('.')[0].TrimEnd();
        return !new[]{"CON","PRN","AUX","NUL","COM1","COM2","COM3","COM4","COM5","COM6","COM7","COM8","COM9","LPT1","LPT2","LPT3","LPT4","LPT5","LPT6","LPT7","LPT8","LPT9"}.Contains(stem,StringComparer.OrdinalIgnoreCase);
    }
    internal static bool IsPinToken(string? t)=>t!=null&&t.Length==12&&t.StartsWith("PIN:",StringComparison.Ordinal)&&t[4..].All(c=>c is >= '0' and <= '9');
    internal static bool ValidOffer(LanOffer? o)=>o!=null&&ValidName(o.Name)&&o.Size is >=0 and <=MaxFileBytes&&Hex(o.Sha256,64)&&(Hex(o.Token,32)||IsPinToken(o.Token));
    // Code combines an independently read 48-bit certificate fingerprint prefix and an 8-digit
    // one-use PIN. Discovery never contains the PIN; sender does not transmit it before pinning TLS.
    public static string ShortCode(string certificateSha256,string pin)
    {
        if(!Hex(certificateSha256,64)||!IsPinToken("PIN:"+pin))throw new InvalidDataException("Invalid short pairing code.");
        string f=certificateSha256[..12].ToUpperInvariant();
        return f[..4]+"-"+f[4..8]+"-"+f[8..12]+"-"+pin;
    }
    public static LanTicket FromShortCode(LanPeer peer,string code,bool loopbackFixture=false)
    {
        if(code.Length>32||!LanFileTransfer.IsPrivate(peer.Address,loopbackFixture)||peer.Port is <1 or >65535||!Hex(peer.CertificateSha256,64))
            throw new InvalidDataException("Invalid peer or short code.");
        string normalized=code.Trim().Replace("-","").ToUpperInvariant();
        if(normalized.Length!=20||!Hex(normalized[..12],12)||!IsPinToken("PIN:"+normalized[12..])||
           !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(normalized[..12]),Convert.FromHexString(peer.CertificateSha256[..12])))
            throw new InvalidDataException("Short code does not match receiver fingerprint.");
        return new(peer.Address.ToString(),peer.Port,peer.CertificateSha256,"PIN:"+normalized[12..]);
    }
    internal static bool TokenMatches(string expectedFull,string expectedPin,string supplied)
        =>Hex(supplied,32)?SafeEqualsHex(expectedFull,supplied):IsPinToken(supplied)&&CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(expectedPin),System.Text.Encoding.ASCII.GetBytes(supplied[4..]));
    internal static bool SafeEqualsHex(string a,string b)=>CryptographicOperations.FixedTimeEquals(Convert.FromHexString(a),Convert.FromHexString(b));
    internal static async Task WriteFrame<T>(Stream s,T value,CancellationToken ct)
    {
        byte[] data=JsonSerializer.SerializeToUtf8Bytes(value);
        if(data.Length is <1 or >MaxFrame)throw new InvalidDataException("Frame too large.");
        var h=new byte[4];BinaryPrimitives.WriteInt32BigEndian(h,data.Length);
        await s.WriteAsync(h,ct).ConfigureAwait(false);await s.WriteAsync(data,ct).ConfigureAwait(false);await s.FlushAsync(ct).ConfigureAwait(false);
    }
    internal static async Task<T> ReadFrame<T>(Stream s,CancellationToken ct) where T:class
    {
        var h=new byte[4];await s.ReadExactlyAsync(h,ct).ConfigureAwait(false);
        int len=BinaryPrimitives.ReadInt32BigEndian(h);
        if(len is <1 or >MaxFrame)throw new InvalidDataException("Invalid frame length.");
        var data=new byte[len];await s.ReadExactlyAsync(data,ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(data)??throw new InvalidDataException("Invalid frame.");
    }
    public static Task SendAsync(string pairing,string path,IProgress<long>? progress,CancellationToken ct,bool loopbackFixture=false)
        =>SendCoreAsync(DecodeTicket(pairing.Trim(),loopbackFixture),path,progress,ct);
    public static Task SendShortAsync(LanPeer peer,string code,string path,IProgress<long>? progress,CancellationToken ct,bool loopbackFixture=false)
        =>SendCoreAsync(FromShortCode(peer,code,loopbackFixture),path,progress,ct);
    private static async Task SendCoreAsync(LanTicket t,string path,IProgress<long>? progress,CancellationToken ct)
    {
        var name=Path.GetFileName(path);
        if(!ValidName(name))throw new InvalidDataException("Unsupported file name.");
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromMinutes(30));var token=deadline.Token;
        await using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous|FileOptions.SequentialScan);
        long len=file.Length;
        if(len>MaxFileBytes)throw new InvalidDataException("File exceeds 2 GiB.");
        string hash=Convert.ToHexString(await SHA256.HashDataAsync(file,token).ConfigureAwait(false));file.Position=0;
        using var tcp=new TcpClient(AddressFamily.InterNetwork);
        using(var hs=CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            hs.CancelAfter(TimeSpan.FromSeconds(15));
            await tcp.ConnectAsync(IPAddress.Parse(t.Ip),t.Port,hs.Token).ConfigureAwait(false);
        }
        using var ssl=new SslStream(tcp.GetStream(),false,(_,cert,_,_)=>cert!=null&&CryptographicOperations.FixedTimeEquals(SHA256.HashData(cert.GetRawCertData()),Convert.FromHexString(t.CertificateSha256)));
        using(var hs=CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            hs.CancelAfter(TimeSpan.FromSeconds(15));
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions{TargetHost="SysPulseConnect",EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13,CertificateRevocationCheckMode=X509RevocationMode.NoCheck},hs.Token).ConfigureAwait(false);
        }
        await WriteFrame(ssl,new LanOffer(t.Token,name,len,hash),token).ConfigureAwait(false);
        using(var approval=CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            approval.CancelAfter(TimeSpan.FromMinutes(3));
            var reply=await ReadFrame<LanReply>(ssl,approval.Token).ConfigureAwait(false);
            if(!reply.Accepted||reply.Code!="accept")throw new IOException("Receiver declined or could not accept.");
        }
        var buf=new byte[65536];long sent=0;long last=0;
        while(sent<len)
        {
            int n=await file.ReadAsync(buf.AsMemory(0,(int)Math.Min(buf.Length,len-sent)),token).ConfigureAwait(false);
            if(n==0)throw new IOException("File changed during transfer.");
            await ssl.WriteAsync(buf.AsMemory(0,n),token).ConfigureAwait(false);sent+=n;
            if(Environment.TickCount64-last>=200){progress?.Report(sent);last=Environment.TickCount64;}
        }
        await ssl.FlushAsync(token).ConfigureAwait(false);
        var result=await ReadFrame<LanReply>(ssl,token).ConfigureAwait(false);
        if(!result.Accepted||result.Code!="verified")throw new IOException("Receiver did not verify the completed file.");
        progress?.Report(sent);
    }
}

public sealed class LanReceiveSession : IDisposable
{
    private readonly TcpListener _listener;
    private readonly ECDsa _key;
    private readonly X509Certificate2 _cert;
    private readonly string _token;
    private readonly string _pin;
    private readonly bool _fixture;
    private int _used;
    private readonly DateTimeOffset _created=DateTimeOffset.UtcNow;
    public LanTicket Ticket { get; }
    public string PairingShortCode=>LanFileTransfer.ShortCode(Ticket.CertificateSha256,_pin);
    public LanReceiveSession(IPAddress local,bool loopbackFixture=false)
    {
        if(!LanFileTransfer.IsPrivate(local,loopbackFixture))throw new ArgumentException("Select a private local IPv4 address.");
        _fixture=loopbackFixture;
        _key=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req=new CertificateRequest("CN=SysPulseConnect",_key,HashAlgorithmName.SHA256);
        var generated=req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1),DateTimeOffset.UtcNow.AddHours(1));
        // Windows Schannel cannot use an ephemeral private-key handle. Import a
        // session-only user key container, not a trusted certificate store entry.
        if(OperatingSystem.IsWindows())
        {
            using(generated)
            {
                string password=Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
                byte[] pfx=generated.Export(X509ContentType.Pkcs12,password);
                try{_cert=new X509Certificate2(pfx,password,X509KeyStorageFlags.UserKeySet);}
                finally{CryptographicOperations.ZeroMemory(pfx);}
            }
        }
        else _cert=generated;
        _token=Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        _pin=RandomNumberGenerator.GetInt32(0,100_000_000).ToString("D8",System.Globalization.CultureInfo.InvariantCulture);
        _listener=new TcpListener(local,0); // one selected interface, no wildcard
        try{_listener.Start(1);}
        catch{_cert.Dispose();_key.Dispose();throw;}
        Ticket=new(local.ToString(),((IPEndPoint)_listener.LocalEndpoint).Port,Convert.ToHexString(SHA256.HashData(_cert.RawData)),_token);
    }
    public async Task<string?> ReceiveAsync(Func<LanOffer,CancellationToken,Task<string?>> approve,IProgress<long>? progress,CancellationToken ct)
    {
        if(Interlocked.Exchange(ref _used,1)!=0)throw new InvalidOperationException("One transfer per pairing.");
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromMinutes(30));
        var token=deadline.Token;
        string? temp=null;
        try
        {
            TcpClient tcp;
            using(var wait=CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                var left=TimeSpan.FromMinutes(5)-(DateTimeOffset.UtcNow-_created);
                if(left<=TimeSpan.Zero)throw new OperationCanceledException("Pairing expired.");
                wait.CancelAfter(left);
                tcp=await _listener.AcceptTcpClientAsync(wait.Token).ConfigureAwait(false);
            }
            _listener.Stop(); // no second connection after accept
            using(tcp)
            {
                if(tcp.Client.RemoteEndPoint is not IPEndPoint remote||!LanFileTransfer.IsPrivate(remote.Address,_fixture))
                    throw new IOException("Not a private LAN peer.");
                using var ssl=new SslStream(tcp.GetStream(),false);
                LanOffer offer;
                using(var handshake=CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    handshake.CancelAfter(TimeSpan.FromSeconds(15));
                    await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions{ServerCertificate=_cert,EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13,ClientCertificateRequired=false},handshake.Token).ConfigureAwait(false);
                    offer=await LanFileTransfer.ReadFrame<LanOffer>(ssl,handshake.Token).ConfigureAwait(false);
                }
                if(!LanFileTransfer.ValidOffer(offer)||!LanFileTransfer.TokenMatches(_token,_pin,offer.Token))
                    throw new IOException("Invalid or expired pairing.");
                string? destination;
                using(var decision=CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    decision.CancelAfter(TimeSpan.FromMinutes(3));
                    // Secret token deliberately absent from the UI callback.
                    destination=await approve(offer with{Token=""},decision.Token).WaitAsync(decision.Token).ConfigureAwait(false);
                }
                if(string.IsNullOrWhiteSpace(destination)||File.Exists(destination))
                {
                    await LanFileTransfer.WriteFrame(ssl,new LanReply(false,"declined"),token).ConfigureAwait(false);return null;
                }
                destination=Path.GetFullPath(destination);
                string folder=Path.GetDirectoryName(destination)??throw new IOException("Invalid destination.");
                if(!Directory.Exists(folder)||!LanFileTransfer.ValidName(Path.GetFileName(destination)))throw new IOException("Invalid destination.");
                temp=Path.Combine(folder,".syspulse-"+Guid.NewGuid().ToString("N")+".part");
                await using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.Asynchronous|FileOptions.SequentialScan))
                {
                    await LanFileTransfer.WriteFrame(ssl,new LanReply(true,"accept"),token).ConfigureAwait(false);
                    using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    long got=0,last=0;var buf=new byte[65536];
                    while(got<offer.Size)
                    {
                        int n=await ssl.ReadAsync(buf.AsMemory(0,(int)Math.Min(buf.Length,offer.Size-got)),token).ConfigureAwait(false);
                        if(n==0)throw new EndOfStreamException("Incomplete transfer.");
                        hash.AppendData(buf,0,n);await output.WriteAsync(buf.AsMemory(0,n),token).ConfigureAwait(false);got+=n;
                        if(Environment.TickCount64-last>=200){progress?.Report(got);last=Environment.TickCount64;}
                    }
                    if(!LanFileTransfer.SafeEqualsHex(Convert.ToHexString(hash.GetHashAndReset()),offer.Sha256))
                        throw new IOException("File integrity verification failed.");
                    await output.FlushAsync(token).ConfigureAwait(false);
                }
                token.ThrowIfCancellationRequested();
                File.Move(temp,destination,false);temp=null;
                await LanFileTransfer.WriteFrame(ssl,new LanReply(true,"verified"),token).ConfigureAwait(false);
                progress?.Report(offer.Size);return destination;
            }
        }
        finally{_listener.Stop();if(temp!=null)try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
    public void Dispose(){_listener.Stop();_cert.Dispose();_key.Dispose();}
}
