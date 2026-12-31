using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace SysPulseMonitor.Services;

/// <summary>The fully embedded R2 voice is a separate, CPU-only offline process.
/// Its own versioned cache never modifies the user's existing R1/Windows voice.</summary>
public sealed class BundledVietnameseVoice
{
    private const string Prefix = "SysPulseMonitor.Resources.VoicePackR2";
    private const int MaxFiles = 30000;
    private const long MaxBytes = 1024L * 1024 * 1024;
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly Lazy<Dictionary<string, (string Hash,long Size)>> Entries = new(ReadManifest);
    public static string DefaultRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SysPulseMonitor-TEST", "Voice-VI-R2");
    public static bool HasEmbeddedPackage => typeof(BundledVietnameseVoice).Assembly.GetManifestResourceInfo(Prefix+".zip") != null;
    public static bool IsCompactUpdate => !HasEmbeddedPackage;
    public string Root { get; }
    public BundledVietnameseVoice(string? root = null) => Root = Path.GetFullPath(root ?? DefaultRoot);
    public bool FilesPresent => File.Exists(Path.Combine(Root, "runtime", "python.exe"))
        && File.Exists(Path.Combine(Root, "models", "vi_VN-vais1000-medium.onnx"))
        && File.Exists(Path.Combine(Root, "models", "vi_VN-vais1000-medium.onnx.json"));

    private static Stream Resource(string suffix) =>
        typeof(BundledVietnameseVoice).Assembly.GetManifestResourceStream(Prefix + suffix)
        ?? throw new InvalidDataException("Embedded Voice R2 resource absent: " + suffix);

    private static Dictionary<string,(string,long)> ReadManifest()
    {
        using var stream = Resource("Manifest.txt");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var files = new Dictionary<string,(string,long)>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        while (reader.ReadLine() is string line)
        {
            var fields = line.Split('\t');
            if (fields.Length != 3 || fields[0].Length != 64 || !fields[0].All(Uri.IsHexDigit)
                || !long.TryParse(fields[1], out long size) || size < 0 || size > MaxBytes
                || !files.TryAdd(fields[2], (fields[0],size)) || files.Count > MaxFiles)
                throw new InvalidDataException("Invalid Voice R2 manifest");
            total += size;
            if (total > MaxBytes) throw new InvalidDataException("Voice bundle is too large");
            _ = SafePath(DefaultRoot, fields[2]); // validate each logical name
        }
        if (!files.ContainsKey("runtime/python.exe") || !files.ContainsKey("runtime/voice-r2-run.py") ||
            !files.ContainsKey("models/vi_VN-vais1000-medium.onnx") || !files.ContainsKey("THIRD_PARTY_NOTICES.txt"))
            throw new InvalidDataException("Voice R2 manifest incomplete");
        return files;
    }

    private static string SafePath(string root, string rel)
    {
        if (string.IsNullOrWhiteSpace(rel) || rel.Contains(':') || rel.Contains('\\') || Path.IsPathRooted(rel)
            || rel.Split('/').Any(p => p is "" or "." or ".."))
            throw new InvalidDataException("Invalid Voice R2 path");
        string prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string path = Path.GetFullPath(Path.Combine(prefix, rel.Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Voice R2 path outside destination");
        return path;
    }

    private static void CheckPlainPath(string root, string path)
    {
        string basePath = Path.GetFullPath(root);
        for (string? current = path; current != null; current = Path.GetDirectoryName(current))
        {
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Voice R2 path is a link");
            if (string.Equals(current, basePath, StringComparison.OrdinalIgnoreCase)) return;
        }
        throw new InvalidDataException("Voice R2 path has invalid parent");
    }

    public static bool VerifyCompactManifest()
    {
        if (HasEmbeddedPackage) return false;
        try
        {
            _=Entries.Value;
            using var reader=new StreamReader(Resource(".sha256"),Encoding.ASCII);
            string pin=reader.ReadToEnd().Trim();
            return pin.Length==64 && pin.All(Uri.IsHexDigit);
        }
        catch { return false; }
    }

    public static bool VerifyEmbedded()
    {
        try
        {
            _ = Entries.Value;
            using var expectedReader = new StreamReader(Resource(".sha256"), Encoding.ASCII);
            string expected = expectedReader.ReadToEnd().Trim();
            using var package = Resource(".zip");
            return expected.Length == 64 && package.Length > 0 && package.Length <= MaxBytes &&
                Convert.ToHexString(SHA256.HashData(package)).Equals(expected, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    public async Task VerifyAsync(CancellationToken ct = default)
    {
        if (!FilesPresent) throw new FileNotFoundException("Gói giọng Việt R2 chưa được chuẩn bị.");
        CheckPlainPath(Root, Root);
        var expected = Entries.Value;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dirs = new Stack<string>(); dirs.Push(Root);
        int count = 0;
        while (dirs.Count > 0)
        {
            foreach (string path in Directory.EnumerateFileSystemEntries(dirs.Pop()))
            {
                ct.ThrowIfCancellationRequested();
                if (++count > MaxFiles*2) throw new InvalidDataException("Too many Voice R2 entries");
                var attrs = File.GetAttributes(path);
                if ((attrs & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Unexpected Voice R2 link");
                if ((attrs & FileAttributes.Directory) != 0) { dirs.Push(path); continue; }
                string rel = Path.GetRelativePath(Root,path).Replace('\\','/');
                if (!expected.TryGetValue(rel,out var pin) || !seen.Add(rel))
                    throw new InvalidDataException("Unexpected Voice R2 file: " + rel);
                await VerifyFile(Root,rel,pin,ct).ConfigureAwait(false);
            }
        }
        if (seen.Count != expected.Count) throw new InvalidDataException("Missing Voice R2 files");
    }

    private static async Task VerifyFile(string root,string rel,(string Hash,long Size) pin,CancellationToken ct)
    {
        string path = SafePath(root, rel);
        CheckPlainPath(root,path);
        await using var file = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true);
        if (file.Length != pin.Size ||
            !Convert.ToHexString(await SHA256.HashDataAsync(file,ct).ConfigureAwait(false)).Equals(pin.Hash,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Voice R2 file integrity failed: " + rel);
    }

    public async Task InstallAsync(IProgress<string>? progress = null,CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct).ConfigureAwait(false);
        string? stage = null;
        try
        {
            if (Directory.Exists(Root))
            {
                await VerifyAsync(ct).ConfigureAwait(false);
                progress?.Report("Verified existing Voice R2; no overwrite");
                return;
            }
            if (!HasEmbeddedPackage) throw new FileNotFoundException("Bản cập nhật gọn không kèm gói R2. Dùng bộ cài đầy đủ cùng phiên bản hoặc mới hơn; không tự tải mạng. / Compact update has no R2 package; use a full same-or-newer Setup.");
            progress?.Report("Đang xác minh bộ giọng Việt tích hợp / Verifying bundled Vietnamese voice");
            if (!VerifyEmbedded()) throw new InvalidDataException("Embedded Voice R2 package hash mismatch");
            string parent = Path.GetDirectoryName(Root) ?? throw new InvalidDataException("Invalid Voice R2 root");
            Directory.CreateDirectory(parent);
            stage = Path.Combine(parent, "Voice-R2-stage-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var package = Resource(".zip"))
            using (var archive = new ZipArchive(package,ZipArchiveMode.Read))
            {
                foreach (var item in archive.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    string relative = item.FullName;
                    if (!Entries.Value.TryGetValue(relative,out var pin) || !seen.Add(relative) || pin.Size != item.Length
                        || ((item.ExternalAttributes >> 16) & 0xF000) == 0xA000)
                        throw new InvalidDataException("Unexpected Voice R2 archive entry");
                    string output = SafePath(stage,relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                    await using (var src = item.Open())
                    await using (var dst = new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
                        await src.CopyToAsync(dst,ct).ConfigureAwait(false);
                    await VerifyFile(stage,relative,pin,ct).ConfigureAwait(false);
                }
            }
            if (seen.Count != Entries.Value.Count) throw new InvalidDataException("Missing archive entries");
            await new BundledVietnameseVoice(stage).VerifyAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (Directory.Exists(Root)) throw new IOException("Voice destination already exists; no overwrite");
            Directory.Move(stage,Root);
            stage = null;
            progress?.Report("Voice R2 offline ready");
        }
        finally
        {
            if (stage != null) { try { Directory.Delete(stage,true); } catch { } }
            Gate.Release();
        }
    }

    private ProcessStartInfo StartInfo()
    {
        var info = new ProcessStartInfo(SafePath(Root,"runtime/python.exe"))
        {
            WorkingDirectory = SafePath(Root,"runtime"), UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardError = true, RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(false)
        };
        info.ArgumentList.Add("-I");info.ArgumentList.Add("-S");info.ArgumentList.Add("-B");
        info.ArgumentList.Add(SafePath(Root,"runtime/voice-r2-run.py"));
        return info;
    }

    private static async Task RunAsync(ProcessStartInfo info,string input,CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(120));
        var token = deadline.Token;
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(info) ?? throw new IOException("Unable to start offline speech");
        using var cancellation = token.Register(() => { try { if (!process.HasExited) process.Kill(entireProcessTree:true); } catch { } });
        var stdout = process.StandardOutput.ReadToEndAsync(token);
        var stderr = process.StandardError.ReadToEndAsync(token);
        try
        {
            await process.StandardInput.WriteAsync(input.AsMemory(), token).ConfigureAwait(false);
            process.StandardInput.Close();
            await process.WaitForExitAsync(token).ConfigureAwait(false);
            await Task.WhenAll(stdout,stderr).ConfigureAwait(false);
            if (process.ExitCode != 0)
            {
                var detail = (await stderr.ConfigureAwait(false)).Trim();
                if (detail.Length > 300) detail = detail[..300];
                throw new IOException("Offline speech engine exit code " + process.ExitCode + ": " + detail);
            }
        }
        finally
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree:true); } catch { }
        }
    }

    public async Task<double> SynthesizeAsync(string text,string wav,int rate,int volume,CancellationToken ct=default)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 6000) throw new ArgumentException("Invalid speech text");
        if (!FilesPresent) await InstallAsync(null,ct).ConfigureAwait(false);
        await VerifyAsync(ct).ConfigureAwait(false);
        if (File.Exists(wav)) throw new IOException("Speech output must be new");
        var info = StartInfo();
        info.ArgumentList.Add(Path.GetFullPath(wav));
        info.ArgumentList.Add((1.0/Math.Clamp(1+rate*0.12,0.55,1.8)).ToString("0.00",CultureInfo.InvariantCulture));
        await RunAsync(info,text.Replace('\r',' ').Replace('\n',' '),ct).ConfigureAwait(false);
        return LocalVietnameseVoice.ApplyVolumeAndDuration(wav,volume);
    }

    public async Task VerifyOfflineGuardAsync(CancellationToken ct = default)
    {
        await VerifyAsync(ct).ConfigureAwait(false);
        var info = StartInfo(); info.ArgumentList.Add("--offline-probe");
        await RunAsync(info,"",ct).ConfigureAwait(false);
    }

    // Explicit TEST packaging check: no user settings, existing voice packs, hardware, or audio playback.
    internal static async Task<bool> VerifyPackagedInferenceAsync()
    {
        string root = Path.Combine(Path.GetTempPath(),"SysPulseVoiceR2Smoke-"+Guid.NewGuid().ToString("N"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        try
        {
            Directory.CreateDirectory(root);
            string pack=HasEmbeddedPackage ? Path.Combine(root,"pack") : DefaultRoot;
            if (!HasEmbeddedPackage && !VerifyCompactManifest()) return false;
            using var service=new JarvisVoiceService(pack);
            await service.PrepareBundledVoice().WaitAsync(timeout.Token).ConfigureAwait(false);
            if (service.BundledVoicePreparationState!="ready" || !service.BundledVoiceFilesPresent || service.IsSpeaking || service.IsListening)
                return false;
            var voice = new BundledVietnameseVoice(pack);
            await voice.VerifyOfflineGuardAsync(timeout.Token).ConfigureAwait(false);
            double seconds = await voice.SynthesizeAsync("Xin chào, đây là giọng tiếng Việt cục bộ.",Path.Combine(root,"check.wav"),0,85,timeout.Token).ConfigureAwait(false);
            return seconds > 0.5 && seconds < 45;
        }
        catch { return false; }
        finally { try { Directory.Delete(root,true); } catch { } }
    }
}
