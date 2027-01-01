using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace SysPulseMonitor.Services;

// Separate screen-only protocol. No commands, file writes, input events, discovery,
// persistent listener or Internet relay. Both parties opt in; sender approves peer.
public sealed record ScreenShareOffer(string Token,string Mode);
public sealed class LanScreenShare : IDisposable
{
    public const int MaxJpegBytes=1024*1024,MaxWidth=1280,MaxHeight=720;
    private readonly TcpListener _listener;
    private readonly X509Certificate2 _certificate;
    private readonly ECDsa _key;
    private readonly bool _fixture;
    private readonly CancellationTokenSource _disposed=new();
    private readonly DateTimeOffset _created=DateTimeOffset.UtcNow;
    private int _used;
    public LanTicket Ticket {get;}
    public string Code=>Encode(Ticket);
    public static string Encode(LanTicket ticket)=>"SPS1:"+LanFileTransfer.EncodeTicket(ticket)[4..];
    public static LanTicket Decode(string code,bool fixture=false)
    {
        if(code.Length>1024||!code.StartsWith("SPS1:",StringComparison.Ordinal))throw new InvalidDataException("Invalid screen-share ticket.");
        return LanFileTransfer.DecodeTicket("SP1:"+code[5..],fixture);
    }
    public LanScreenShare(IPAddress local,bool loopbackFixture=false)
    {
        if(!LanFileTransfer.IsPrivate(local,loopbackFixture))throw new ArgumentException("Select a private IPv4 interface.");
        _fixture=loopbackFixture;
        _key=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request=new CertificateRequest("CN=SysPulseScreen",_key,HashAlgorithmName.SHA256);
        var cert=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1),DateTimeOffset.UtcNow.AddMinutes(25));
        if(OperatingSystem.IsWindows())
        {
            using(cert)
            {
                string password=Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
                var pfx=cert.Export(X509ContentType.Pkcs12,password);
                try{_certificate=new X509Certificate2(pfx,password,X509KeyStorageFlags.UserKeySet);}
                finally{CryptographicOperations.ZeroMemory(pfx);}
            }
        }
        else _certificate=cert;
        _listener=new TcpListener(local,0);
        try{_listener.Start(1);}
        catch{_certificate.Dispose();_key.Dispose();throw;}
        Ticket=new(local.ToString(),((IPEndPoint)_listener.LocalEndpoint).Port,
            Convert.ToHexString(SHA256.HashData(_certificate.RawData)),Convert.ToHexString(RandomNumberGenerator.GetBytes(16)));
    }

    // Reject oversized/invalid JPEG dimensions before image decoding (including
    // progressive SOF). No image is written to disk or forwarded to another peer.
    internal static bool ValidJpeg(byte[] data)
    {
        if(data.Length<12||data.Length>MaxJpegBytes||data[0]!=255||data[1]!=216||data[^2]!=255||data[^1]!=217)return false;
        int i=2;
        while(i+3<data.Length)
        {
            if(data[i++]!=255)return false;
            while(i<data.Length&&data[i]==255)i++;
            if(i>=data.Length)return false;
            byte marker=data[i++];
            if(marker is 0xda or 0xd9)return false;
            if(marker is 0x01 or >=0xd0 and <=0xd7)continue;
            if(i+2>data.Length)return false;
            int len=BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(i,2));
            if(len<2||i+len>data.Length)return false;
            if(marker is 0xc0 or 0xc1 or 0xc2)
            {
                if(len<8||data[i+2]!=8)return false;
                int h=BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(i+3,2)),w=BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(i+5,2));
                return w is >0 and <=MaxWidth&&h is >0 and <=MaxHeight&&data[i+7] is 1 or 3;
            }
            i+=len;
        }
        return false;
    }

    internal static bool OfferValid(ScreenShareOffer? offer,LanTicket ticket)
        =>offer!=null&&offer.Mode=="view-only"&&offer.Token?.Length==32&&offer.Token.All(Uri.IsHexDigit)&&LanFileTransfer.SafeEqualsHex(ticket.Token,offer.Token);

    private static CancellationTokenSource Deadline(CancellationToken ct,TimeSpan timeout)
    {
        var linked=CancellationTokenSource.CreateLinkedTokenSource(ct);linked.CancelAfter(timeout);return linked;
    }

    public async Task ShareAsync(Func<IPAddress,CancellationToken,Task<bool>> approve,
        Func<CancellationToken,Task<byte[]>> capture,Action connected,CancellationToken ct)
    {
        if(Interlocked.Exchange(ref _used,1)!=0)throw new InvalidOperationException("One session per ticket.");
        using var cancelled=CancellationTokenSource.CreateLinkedTokenSource(ct,_disposed.Token);
        TcpClient tcp;
        var remaining=TimeSpan.FromMinutes(3)-(DateTimeOffset.UtcNow-_created);
        if(remaining<=TimeSpan.Zero)throw new OperationCanceledException();
        try
        {
            using var wait=Deadline(cancelled.Token,remaining);
            tcp=await _listener.AcceptTcpClientAsync(wait.Token).ConfigureAwait(false);
        }
        finally{_listener.Stop();}
        using(tcp)
        {
            if(tcp.Client.RemoteEndPoint is not IPEndPoint peer||!LanFileTransfer.IsPrivate(peer.Address,_fixture))throw new IOException("Invalid LAN peer.");
            using var ssl=new SslStream(tcp.GetStream(),false);
            using(var hs=Deadline(cancelled.Token,TimeSpan.FromSeconds(12)))
            {
                await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions{ServerCertificate=_certificate,EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13,ClientCertificateRequired=false},hs.Token).ConfigureAwait(false);
                var offer=await LanFileTransfer.ReadFrame<ScreenShareOffer>(ssl,hs.Token).ConfigureAwait(false);
                if(!OfferValid(offer,Ticket))throw new IOException("Unverified screen-share ticket.");
            }
            bool allowed;
            using(var decision=Deadline(cancelled.Token,TimeSpan.FromSeconds(45)))
                allowed=await approve(peer.Address,decision.Token).WaitAsync(decision.Token).ConfigureAwait(false);
            using(var notify=Deadline(cancelled.Token,TimeSpan.FromSeconds(5)))
                await LanFileTransfer.WriteFrame(ssl,new LanReply(allowed,allowed?"view-only":"declined"),notify.Token).ConfigureAwait(false);
            if(!allowed)return;
            using var active=Deadline(cancelled.Token,TimeSpan.FromMinutes(15));
            connected();
            byte[] header=new byte[4],ack=new byte[1];
            while(!active.IsCancellationRequested)
            {
                var frame=await capture(active.Token).ConfigureAwait(false);
                active.Token.ThrowIfCancellationRequested();
                if(!ValidJpeg(frame))throw new InvalidDataException("Invalid captured frame.");
                using(var timeout=Deadline(active.Token,TimeSpan.FromSeconds(8)))
                {
                    BinaryPrimitives.WriteInt32BigEndian(header,frame.Length);
                    await ssl.WriteAsync(header,timeout.Token).ConfigureAwait(false);
                    await ssl.WriteAsync(frame,timeout.Token).ConfigureAwait(false);
                    await ssl.FlushAsync(timeout.Token).ConfigureAwait(false);
                    await ssl.ReadExactlyAsync(ack,timeout.Token).ConfigureAwait(false);
                    if(ack[0]!=1)throw new IOException("Invalid frame acknowledgement.");
                }
                await Task.Delay(333,active.Token).ConfigureAwait(false);
            }
        }
    }

    public static async Task ViewAsync(string code,Func<byte[],CancellationToken,Task> receive,Action connected,CancellationToken ct,bool fixture=false)
    {
        var ticket=Decode(code,fixture);
        using var tcp=new TcpClient(AddressFamily.InterNetwork);
        using(var hs=Deadline(ct,TimeSpan.FromSeconds(12)))
            await tcp.ConnectAsync(IPAddress.Parse(ticket.Ip),ticket.Port,hs.Token).ConfigureAwait(false);
        byte[] fingerprint=Convert.FromHexString(ticket.CertificateSha256);
        using var ssl=new SslStream(tcp.GetStream(),false,(_,cert,_,_)=>cert!=null&&CryptographicOperations.FixedTimeEquals(SHA256.HashData(cert.GetRawCertData()),fingerprint));
        using(var hs=Deadline(ct,TimeSpan.FromSeconds(12)))
        {
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions{TargetHost="SysPulseScreen",EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13,CertificateRevocationCheckMode=X509RevocationMode.NoCheck},hs.Token).ConfigureAwait(false);
            await LanFileTransfer.WriteFrame(ssl,new ScreenShareOffer(ticket.Token,"view-only"),hs.Token).ConfigureAwait(false);
        }
        using(var decision=Deadline(ct,TimeSpan.FromSeconds(50)))
        {
            var reply=await LanFileTransfer.ReadFrame<LanReply>(ssl,decision.Token).ConfigureAwait(false);
            if(!reply.Accepted||reply.Code!="view-only")throw new IOException("Screen sharing not approved.");
        }
        using var active=Deadline(ct,TimeSpan.FromMinutes(15));
        connected();
        var header=new byte[4];var ack=new byte[]{1};
        while(!active.IsCancellationRequested)
        {
            using var timeout=Deadline(active.Token,TimeSpan.FromSeconds(10));
            await ssl.ReadExactlyAsync(header,timeout.Token).ConfigureAwait(false);
            int len=BinaryPrimitives.ReadInt32BigEndian(header);
            if(len<12||len>MaxJpegBytes)throw new InvalidDataException("Invalid frame size.");
            byte[] frame=new byte[len];
            await ssl.ReadExactlyAsync(frame,timeout.Token).ConfigureAwait(false);
            if(!ValidJpeg(frame))throw new InvalidDataException("Invalid JPEG frame.");
            await receive(frame,timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(false);
            await ssl.WriteAsync(ack,timeout.Token).ConfigureAwait(false);
            await ssl.FlushAsync(timeout.Token).ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        _disposed.Cancel();_listener.Stop();_certificate.Dispose();_key.Dispose();_disposed.Dispose();
    }
}
