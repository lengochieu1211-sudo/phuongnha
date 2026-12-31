using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace SysPulseMonitor.Services;

/// <summary>
/// Optional local, user-installed Vietnamese voice. The exact upstream Piper
/// bundle/model pins were independently checked against the HNL CAD Voice R52
/// provenance; no external binary is taken from that CAD application.
/// Text is sent only to the verified local process, never a web service.
/// </summary>
public sealed class LocalVietnameseVoice
{
    private const string PiperUrl = "https://github.com/rhasspy/piper/releases/download/2023.11.14-2/piper_windows_amd64.zip";
    private const string PiperSha = "f3c58906402b24f3a96d92145f58acba6d86c9b5db896d207f78dc80811efcea";
    private const string ModelBase = "https://huggingface.co/rhasspy/piper-voices/resolve/375a0fe641dea077c2a47b4e9a056d6da521eed3/vi/vi_VN/vais1000/medium/";
    private const string Model = "vi_VN-vais1000-medium.onnx";
    private const string ModelSha = "ec7c89e2c85f4d1edc24b6120c18aaf1bda614f06b511567eb9c7c0de15e2dab";
    private const string ConfigSha = "fafb9da1354ed4b77c31af228ed41fb41cd825c14cffa105454b25e6ae751ee0";
    private const string CardSha = "302db8a930ffc2b1c2181db26deaf8272116eca2b08b8f80da6375b0a994af7b";
    public const long DownloadBytes = 22477236 + 63201294 + 4912 + 361;
    private const long MaxExtractBytes = 150L * 1024 * 1024;
    private static readonly SemaphoreSlim InstallGate = new(1, 1);
    private static readonly Lazy<Dictionary<string,(string Hash,long Bytes)>> EngineFiles = new(ReadEnginePins);
    public string Root { get; }
    public static string DefaultRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SysPulseMonitor-TEST", "Voice-VI-R1");
    public LocalVietnameseVoice(string? root = null) => Root = Path.GetFullPath(root ?? DefaultRoot);
    public bool FilesPresent => File.Exists(Path.Combine(Root, "piper", "piper.exe"))
        && File.Exists(Path.Combine(Root, "models", Model))
        && File.Exists(Path.Combine(Root, "models", Model + ".json"));

    private static Dictionary<string,(string Hash,long Bytes)> ReadEnginePins()
    {
        using var stream = typeof(LocalVietnameseVoice).Assembly.GetManifestResourceStream("SysPulseMonitor.Resources.VoicePackManifest.txt")
            ?? throw new InvalidDataException("Missing embedded engine manifest");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var pins = new Dictionary<string,(string,long)>(StringComparer.OrdinalIgnoreCase);
        while (reader.ReadLine() is string line)
        {
            var parts = line.Split('\t');
            if (parts.Length != 3 || parts[0].Length != 64 || !long.TryParse(parts[1], out long size)
                || size < 0 || size > MaxExtractBytes || !pins.TryAdd(parts[2], (parts[0],size)))
                throw new InvalidDataException("Invalid embedded engine manifest");
        }
        if (!pins.ContainsKey("piper/piper.exe")) throw new InvalidDataException("Missing Piper engine pin");
        return pins;
    }

    private static string SafePath(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.Contains(':'))
            throw new InvalidDataException("Invalid voice-pack path");
        string prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string path = Path.GetFullPath(Path.Combine(prefix, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Voice-pack path outside destination");
        return path;
    }

    private static void CheckPlainPath(string root, string path)
    {
        string basePath = Path.GetFullPath(root);
        string? current = path;
        while (current != null)
        {
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Voice pack contains a link/reparse point");
            if (string.Equals(current, basePath, StringComparison.OrdinalIgnoreCase)) return;
            current = Path.GetDirectoryName(current);
        }
        throw new InvalidDataException("Invalid voice-pack parent");
    }

    private static async Task VerifyFile(string root,string relative,string hash,long? size,CancellationToken ct)
    {
        string path = SafePath(root, relative);
        if (!File.Exists(path)) throw new FileNotFoundException("Missing voice file: "+relative);
        CheckPlainPath(root,path);
        var info = new FileInfo(path);
        if (info.Length > MaxExtractBytes || (size.HasValue && info.Length != size.Value))
            throw new InvalidDataException("Voice file size mismatch: "+relative);
        await using var stream = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,64*1024,true);
        var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream,ct));
        if (!actual.Equals(hash,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Voice file SHA-256 mismatch: "+relative);
    }

    public async Task VerifyAsync(CancellationToken ct = default)
    {
        if (!FilesPresent) throw new FileNotFoundException("Chưa tải giọng Việt cục bộ / Offline voice not installed.");
        if ((File.GetAttributes(Root)&FileAttributes.ReparsePoint)!=0) throw new InvalidDataException("Voice root is a link");
        var expected = new HashSet<string>(EngineFiles.Value.Keys,StringComparer.OrdinalIgnoreCase);
        foreach (var file in EngineFiles.Value)
            await VerifyFile(Root,file.Key,file.Value.Hash,file.Value.Bytes,ct);
        // Never allow extra DLLs or executables in the verified engine directory.
        var dirs = new Stack<string>();
        dirs.Push(SafePath(Root,"piper"));
        int count = 0;
        while (dirs.Count > 0)
        {
            foreach (var file in Directory.EnumerateFileSystemEntries(dirs.Pop()))
            {
                ct.ThrowIfCancellationRequested();
                if (++count > 1000) throw new InvalidDataException("Too many voice engine entries");
                var attrs = File.GetAttributes(file);
                if ((attrs & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Unexpected voice link");
                if ((attrs & FileAttributes.Directory) != 0) { dirs.Push(file); continue; }
                string relative = Path.GetRelativePath(Root,file).Replace('\\','/');
                if (!expected.Contains(relative)) throw new InvalidDataException("Unexpected Piper file: "+relative);
            }
        }
        await VerifyFile(Root,"models/"+Model,ModelSha,63201294,ct);
        await VerifyFile(Root,"models/"+Model+".json",ConfigSha,null,ct);
        await VerifyFile(Root,"models/MODEL_CARD",CardSha,361,ct);
    }

    // Called only after explicit UI confirmation. Downloads public assets, no text or telemetry.
    public async Task InstallAsync(IProgress<string>? progress = null,CancellationToken ct = default)
    {
        await InstallGate.WaitAsync(ct);
        string? stage=null;
        try
        {
            if (Directory.Exists(Root))
            {
                await VerifyAsync(ct);
                progress?.Report("Verified existing voice pack");
                return;
            }
            var parent = Path.GetDirectoryName(Root) ?? throw new InvalidDataException("Invalid voice root");
            Directory.CreateDirectory(parent);
            stage = Path.Combine(parent,"Voice-stage-"+Guid.NewGuid().ToString("N"));
            string pack = Path.Combine(stage,"pack");
            Directory.CreateDirectory(pack);
            using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(8) };
            progress?.Report("1/3 – Piper engine");
            string zip = Path.Combine(stage,"piper.zip");
            await Download(client,PiperUrl,zip,PiperSha,22477236,ct);
            using (var archive=ZipFile.OpenRead(zip))
            {
                long total=0;
                foreach(var entry in archive.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    string rel=entry.FullName.Replace('\\','/').TrimEnd('/');
                    if (rel.Length==0) continue;
                    string output=SafePath(pack,rel);
                    if ((entry.ExternalAttributes >> 16 & 0xF000)==0xA000)
                        throw new InvalidDataException("Unexpected link inside Piper zip");
                    if (entry.Name.Length==0) { Directory.CreateDirectory(output); continue; }
                    if (!EngineFiles.Value.TryGetValue(rel,out var pin) || pin.Bytes!=entry.Length)
                        throw new InvalidDataException("Unexpected file inside Piper zip: "+rel);
                    total+=entry.Length;
                    if(total>MaxExtractBytes) throw new InvalidDataException("Oversized Piper zip");
                    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                    await using var source=entry.Open();
                    await using var dest=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None,64*1024,true);
                    await source.CopyToAsync(dest,ct);
                }
            }
            progress?.Report("2/3 – Vietnamese model");
            Directory.CreateDirectory(SafePath(pack,"models"));
            await Download(client,ModelBase+Model,SafePath(pack,"models/"+Model),ModelSha,63201294,ct);
            await Download(client,ModelBase+Model+".json",SafePath(pack,"models/"+Model+".json"),ConfigSha,16384,ct, exactSize:false);
            await Download(client,ModelBase+"MODEL_CARD",SafePath(pack,"models/MODEL_CARD"),CardSha,361,ct);
            progress?.Report("3/3 – SHA-256 verification");
            await new LocalVietnameseVoice(pack).VerifyAsync(ct);
            ct.ThrowIfCancellationRequested();
            if(Directory.Exists(Root)) throw new IOException("Voice destination already exists; no overwrite");
            Directory.Move(pack,Root);
            progress?.Report("Voice offline ready");
        }
        finally
        {
            if(stage!=null) { try { Directory.Delete(stage,true); } catch { } }
            InstallGate.Release();
        }
    }

    private static async Task Download(HttpClient client,string url,string destination,string hash,long maxBytes,CancellationToken ct,bool exactSize=true)
    {
        using var response=await client.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,ct);
        response.EnsureSuccessStatusCode();
        if(response.Content.Headers.ContentLength is long length && (length>maxBytes || (exactSize&&length!=maxBytes)))
            throw new InvalidDataException("Unexpected download size");
        await using var input=await response.Content.ReadAsStreamAsync(ct);
        using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var output=new FileStream(destination,FileMode.CreateNew,FileAccess.Write,FileShare.None,64*1024,true);
        byte[] buffer=new byte[64*1024];long total=0;int n;
        while((n=await input.ReadAsync(buffer.AsMemory(),ct))>0)
        {
            total+=n;if(total>maxBytes)throw new InvalidDataException("Voice download exceeded size limit");
            sha.AppendData(buffer,0,n);await output.WriteAsync(buffer.AsMemory(0,n),ct);
        }
        if(exactSize&&total!=maxBytes || !Convert.ToHexString(sha.GetHashAndReset()).Equals(hash,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Voice download SHA-256/size mismatch");
    }

    // Synthesis occurs in an isolated verified local process, never PowerShell.
    public async Task<double> SynthesizeAsync(string text,string wav,int rate,int volume,CancellationToken ct=default)
    {
        if(string.IsNullOrWhiteSpace(text)) throw new ArgumentException("No speech text");
        if(text.Length>6000) throw new ArgumentException("Speech text too long");
        await VerifyAsync(ct);
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));
        var token=deadline.Token;
        var psi=new ProcessStartInfo(SafePath(Root,"piper/piper.exe"))
        {
            WorkingDirectory=SafePath(Root,"piper"), UseShellExecute=false, CreateNoWindow=true,
            RedirectStandardInput=true, RedirectStandardError=true, RedirectStandardOutput=true,
            StandardInputEncoding=new UTF8Encoding(false)
        };
        psi.ArgumentList.Add("--model");psi.ArgumentList.Add(SafePath(Root,"models/"+Model));
        psi.ArgumentList.Add("--output_file");psi.ArgumentList.Add(wav);
        psi.ArgumentList.Add("--length_scale");psi.ArgumentList.Add((1.0/Math.Clamp(1+rate*0.12,0.55,1.8)).ToString("0.00",CultureInfo.InvariantCulture));
        token.ThrowIfCancellationRequested();
        using var proc=Process.Start(psi)??throw new IOException("Unable to start Piper");
        using var cancellation=token.Register(()=>{try{if(!proc.HasExited)proc.Kill(entireProcessTree:true);}catch{}});
        var stdout=proc.StandardOutput.ReadToEndAsync(token);
        var stderr=proc.StandardError.ReadToEndAsync(token);
        await proc.StandardInput.WriteLineAsync(text.Replace('\r',' ').Replace('\n',' ').AsMemory(),token);
        proc.StandardInput.Close();
        await proc.WaitForExitAsync(token);
        await Task.WhenAll(stdout,stderr);
        if(proc.ExitCode!=0) throw new IOException("Piper failed with exit code "+proc.ExitCode);
        if(!File.Exists(wav))throw new IOException("Piper produced no WAV");
        return ApplyVolumeAndDuration(wav,volume);
    }

    // Piper emits PCM WAV; validate chunks and adjust samples without changing pitch.
    internal static double ApplyVolumeAndDuration(string wav,int volume)
    {
        var size=new FileInfo(wav).Length;
        if(size<44||size>32L*1024*1024)throw new InvalidDataException("Invalid voice WAV size");
        byte[] data=File.ReadAllBytes(wav);
        if(Encoding.ASCII.GetString(data,0,4)!="RIFF"||Encoding.ASCII.GetString(data,8,4)!="WAVE")
            throw new InvalidDataException("Unsupported WAV");
        int offset=12,byteRate=0,dataStart=-1,dataLen=0; bool pcm16=false;
        while(offset+8<=data.Length)
        {
            string chunk=Encoding.ASCII.GetString(data,offset,4);
            int n=BitConverter.ToInt32(data,offset+4);
            int start=offset+8;
            if(n<0||n>data.Length-start)throw new InvalidDataException("Invalid WAV chunk");
            if(chunk=="fmt "&&n>=16)
            {
                pcm16=BitConverter.ToUInt16(data,start)==1&&BitConverter.ToUInt16(data,start+14)==16;
                byteRate=BitConverter.ToInt32(data,start+8);
            }
            if(chunk=="data"){dataStart=start;dataLen=n;break;}
            offset=start+n+(n&1);
        }
        if(!pcm16||byteRate<=0||dataStart<0||dataLen<2||dataLen%2!=0)
            throw new InvalidDataException("Unsupported WAV format");
        double gain=Math.Clamp(volume,10,100)/100.0;
        if(gain<1)
        {
            for(int i=dataStart;i<dataStart+dataLen;i+=2)
            {
                short val=(short)Math.Round(BitConverter.ToInt16(data,i)*gain);
                data[i]=(byte)val;data[i+1]=(byte)(val>>8);
            }
            File.WriteAllBytes(wav,data);
        }
        return dataLen/(double)byteRate;
    }
}
