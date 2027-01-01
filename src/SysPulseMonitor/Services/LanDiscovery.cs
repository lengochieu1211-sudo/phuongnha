using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace SysPulseMonitor.Services;

// Discovery is an untrusted hint only. Never carries the pairing token or initiates a transfer.
public sealed record LanPeer(IPAddress Address,int Port,string CertificateSha256)
{
    public string Display => $"SysPulse-{CertificateSha256[..8]} · {Address} :{Port}";
    public bool Matches(LanTicket t)=>Address.ToString()==t.Ip&&Port==t.Port&&CertificateSha256.Equals(t.CertificateSha256,StringComparison.OrdinalIgnoreCase);
}
public static class LanDiscovery
{
    public static readonly IPAddress Group=IPAddress.Parse("239.255.42.99");
    public const int Port=49682;
    private const string Prefix="SPDISC1";
    private static bool Hex(string s,int n)=>s.Length==n&&s.All(Uri.IsHexDigit);
    public static string NewQuery()=>Prefix+"?"+Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
    internal static string? ReplyFor(string query,LanTicket ticket)
    {
        if(!query.StartsWith(Prefix+"?",StringComparison.Ordinal)||!Hex(query[(Prefix.Length+1)..],24))return null;
        return Prefix+"!"+query[(Prefix.Length+1)..]+"|"+ticket.Port+"|"+ticket.CertificateSha256;
    }
    internal static LanPeer? ParseReply(string data,string query,IPAddress source,bool fixture=false)
    {
        if(!LanFileTransfer.IsPrivate(source,fixture)||data.Length>160||!query.StartsWith(Prefix+"?",StringComparison.Ordinal))return null;
        string[] parts=data.Split('|');
        if(parts.Length!=3||parts[0]!=Prefix+"!"+query[(Prefix.Length+1)..]||
            !int.TryParse(parts[1],out int port)||port is <1 or >65535||!Hex(parts[2],64))return null;
        return new(source,port,parts[2].ToUpperInvariant());
    }
    private static IPAddress? Mask(IPAddress local)=>NetworkInterface.GetAllNetworkInterfaces()
       .SelectMany(n=>n.GetIPProperties().UnicastAddresses).FirstOrDefault(a=>a.Address.Equals(local))?.IPv4Mask;
    internal static bool SameSubnet(IPAddress local,IPAddress remote,IPAddress? mask,bool fixture=false)
    {
        if(!LanFileTransfer.IsPrivate(local,fixture)||!LanFileTransfer.IsPrivate(remote,fixture)||mask==null||mask.AddressFamily!=AddressFamily.InterNetwork)return false;
        var a=local.GetAddressBytes();var b=remote.GetAddressBytes();var m=mask.GetAddressBytes();
        if(m.All(x=>x==0))return false;
        return Enumerable.Range(0,4).All(i=>(a[i]&m[i])==(b[i]&m[i]));
    }
    public static async Task AdvertiseAsync(LanTicket ticket,CancellationToken ct)
    {
        var local=IPAddress.Parse(ticket.Ip);var mask=Mask(local);
        if(mask==null||!LanFileTransfer.IsPrivate(local))return;
        using var udp=new UdpClient(AddressFamily.InterNetwork);
        // Bind for multicast only during the user's explicit receiving session.
        udp.Client.ExclusiveAddressUse=false;udp.Client.SetSocketOption(SocketOptionLevel.Socket,SocketOptionName.ReuseAddress,true);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any,Port));
        udp.JoinMulticastGroup(Group,local);
        udp.Client.SetSocketOption(SocketOptionLevel.IP,SocketOptionName.MulticastInterface,local.GetAddressBytes());
        await RespondAsync(udp,ticket,local,mask,ct).ConfigureAwait(false);
    }
    internal static async Task RespondAsync(UdpClient udp,LanTicket ticket,IPAddress local,IPAddress mask,CancellationToken ct,bool fixture=false)
    {
        long next=0;
        while(!ct.IsCancellationRequested)
        {
            var packet=await udp.ReceiveAsync(ct).ConfigureAwait(false);
            if(packet.Buffer.Length>64||!SameSubnet(local,packet.RemoteEndPoint.Address,mask,fixture))continue;
            var reply=ReplyFor(Encoding.ASCII.GetString(packet.Buffer),ticket);
            if(reply==null||Environment.TickCount64<next)continue;
            next=Environment.TickCount64+100;
            byte[] data=Encoding.ASCII.GetBytes(reply);
            await udp.SendAsync(data,data.Length,packet.RemoteEndPoint).ConfigureAwait(false);
        }
    }
    public static async Task<IReadOnlyList<LanPeer>> FindAsync(IPAddress local,CancellationToken ct)
    {
        var mask=Mask(local);
        if(mask==null||!LanFileTransfer.IsPrivate(local))return Array.Empty<LanPeer>();
        using var udp=new UdpClient(new IPEndPoint(local,0));
        udp.Client.SetSocketOption(SocketOptionLevel.IP,SocketOptionName.MulticastInterface,local.GetAddressBytes());
        udp.Client.SetSocketOption(SocketOptionLevel.IP,SocketOptionName.MulticastTimeToLive,1);
        return await FindCoreAsync(udp,new IPEndPoint(Group,Port),local,mask,ct).ConfigureAwait(false);
    }
    internal static async Task<IReadOnlyList<LanPeer>> FindCoreAsync(UdpClient udp,IPEndPoint destination,IPAddress local,IPAddress mask,CancellationToken ct,bool fixture=false)
    {
        string q=NewQuery();byte[] bytes=Encoding.ASCII.GetBytes(q);var found=new Dictionary<string,LanPeer>();
        await udp.SendAsync(bytes,bytes.Length,destination).ConfigureAwait(false);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(2.5));
        try
        {
            while(found.Count<64)
            {
                var p=await udp.ReceiveAsync(timeout.Token).ConfigureAwait(false);
                if(p.Buffer.Length>160||!SameSubnet(local,p.RemoteEndPoint.Address,mask,fixture))continue;
                var peer=ParseReply(Encoding.ASCII.GetString(p.Buffer),q,p.RemoteEndPoint.Address,fixture);
                if(peer!=null)found[peer.Address+":"+peer.Port+":"+peer.CertificateSha256]=peer;
            }
        }
        catch(OperationCanceledException) when(!ct.IsCancellationRequested){}
        ct.ThrowIfCancellationRequested();return found.Values.ToArray();
    }
}
