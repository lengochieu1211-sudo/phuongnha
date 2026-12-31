using SysPulseMonitor.Services;
using System.IO.Compression;

var root=Path.Combine(Path.GetTempPath(),"SysPulseVoiceCompactSmoke-"+Guid.NewGuid().ToString("N"));
using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(6));
try {
    if (!BundledVietnameseVoice.IsCompactUpdate || !BundledVietnameseVoice.VerifyCompactManifest() || BundledVietnameseVoice.VerifyEmbedded())
        throw new Exception("Compact build unexpectedly includes voice ZIP or lacks pinned manifest");
    var voice=new BundledVietnameseVoice(root);
    bool missing=false;
    try { await voice.InstallAsync(null,deadline.Token); } catch(FileNotFoundException) { missing=true; }
    if(!missing || Directory.Exists(root)) throw new Exception("Missing cache accepted or recreated");
    Console.WriteLine("PASS compact package: missing cache refuses preparation, no directory created");
    ZipFile.ExtractToDirectory(Path.GetFullPath("src/SysPulseMonitor/Resources/VoicePackR2.zip"),root);
    await voice.InstallAsync(null,deadline.Token);
    await voice.VerifyAsync(deadline.Token);
    await voice.VerifyOfflineGuardAsync(deadline.Token);
    Directory.CreateDirectory("ui-evidence");
    string wav=Path.GetFullPath("ui-evidence/pulse-cached-vi.wav");
    double seconds=await voice.SynthesizeAsync("Xin chào, tôi là Pulse, trợ lý của SysPulse. Đây là giọng R2 đã cài.",wav,0,85,deadline.Token);
    if(seconds<1||seconds>60||new FileInfo(wav).Length<1000)throw new Exception("Invalid audio output");
    Console.WriteLine($"PASS actual cached R2 offline Vietnamese WAV: {seconds:F2}s");
    string config=Path.Combine(root,"models","vi_VN-vais1000-medium.onnx.json");
    File.AppendAllText(config," ");
    byte[] tampered=File.ReadAllBytes(config);
    bool rejected=false;
    try { await voice.SynthesizeAsync("Kiểm thử",Path.Combine(root,"must-not-exist.wav"),0,85,deadline.Token); } catch(InvalidDataException){rejected=true;}
    if(!rejected || File.Exists(Path.Combine(root,"must-not-exist.wav")) || !tampered.SequenceEqual(File.ReadAllBytes(config)))throw new Exception("Tampered asset accepted or overwritten");
    Console.WriteLine("PASS tampered cache refuses synthesis; no overwrite");
}
finally { if(Directory.Exists(root))Directory.Delete(root,true); }
