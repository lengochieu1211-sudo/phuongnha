using SysPulseMonitor.Services;

var root=Path.Combine(Path.GetTempPath(),"SysPulseVoiceSmoke-"+Guid.NewGuid().ToString("N"));
using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(5));
try {
    var voice=new BundledVietnameseVoice(root);
    await voice.InstallAsync(new Progress<string>(s=>Console.WriteLine(s)),deadline.Token);
    await voice.VerifyAsync(deadline.Token);
    await voice.VerifyOfflineGuardAsync(deadline.Token);
    Directory.CreateDirectory("ui-evidence");
    string wav=Path.GetFullPath("ui-evidence/pulse-bundled-vi.wav");
    double seconds=await voice.SynthesizeAsync("Xin chào, tôi là Pulse, trợ lý của SysPulse. Nhiệt độ bộ xử lý đang ở mức năm mươi tám độ C.",wav,0,85,deadline.Token);
    if(seconds<1||seconds>60||new FileInfo(wav).Length<1000)throw new Exception("Invalid audio output");
    Console.WriteLine($"PASS actual verified offline Vietnamese R2 WAV: {seconds:F2}s");
    File.AppendAllText(Path.Combine(root,"models","vi_VN-vais1000-medium.onnx.json")," ");
    bool rejected=false;
    try { await voice.VerifyAsync(deadline.Token); } catch(InvalidDataException){rejected=true;}
    if(!rejected)throw new Exception("Tampered asset accepted");
    Console.WriteLine("PASS tampered config rejected");
}
finally { if(Directory.Exists(root))Directory.Delete(root,true); }
