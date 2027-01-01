using System.Net;
using System.Text;
using SysPulseMonitor.Services;
byte[] fixture=Encoding.UTF8.GetBytes("SysPulse interoperability fixture — dữ liệu kiểm thử");
using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(100));
if(args.Length==3&&args[0]=="receive")
{
 using var r=new LanReceiveSession(IPAddress.Loopback,true);
 var android=r.Ticket with{Ip="10.0.2.2"};
 File.WriteAllText(args[1],LanFileTransfer.EncodeTicket(android));
 string? path=await r.ReceiveAsync((o,_)=>Task.FromResult<string?>(o.Name=="fixture.bin"&&o.Size==fixture.Length?args[2]:null),null,cts.Token);
 if(path==null||!File.ReadAllBytes(path).SequenceEqual(fixture))throw new Exception("Android→desktop mismatch");
 Console.WriteLine("Android→desktop verified bytes PASS");
}
else if(args.Length==4&&args[0]=="send")
{
 var original=LanFileTransfer.DecodeTicket(File.ReadAllText(args[1]).Trim(),true);
 var forwarded=original with{Ip="127.0.0.1",Port=int.Parse(args[3])};
 File.WriteAllBytes(args[2],fixture);
 await LanFileTransfer.SendAsync(LanFileTransfer.EncodeTicket(forwarded),args[2],null,cts.Token,true);
 Console.WriteLine("Desktop→Android verified acknowledgment PASS");
}
else throw new ArgumentException("Fixture arguments");
