using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SysPulseMonitor.Services;

// Separate from exportable settings. Current Windows user only. No plaintext files.
internal static class CloudAiCredentialStore
{
    internal sealed record Saved(string Key,string Model);
    private static string FilePath(CloudAiProvider p,string? root=null)
    {
        if(!Enum.IsDefined(p))throw new ArgumentOutOfRangeException(nameof(p));
        return Path.Combine(root??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SysPulseMonitor-TEST","AI"),p.ToString()+".dpapi");
    }
    private static byte[] Entropy(CloudAiProvider p)=>Encoding.UTF8.GetBytes("SysPulseMonitor-TEST AI "+p);
    internal static Saved? Load(CloudAiProvider p,string? root=null)
    {
        var path=FilePath(p,root);
        if(!File.Exists(path))return null;
        if(new FileInfo(path).Length>65536)throw new IOException("Credential file exceeds limit.");
        var bytes=ProtectedData.Unprotect(File.ReadAllBytes(path),Entropy(p),DataProtectionScope.CurrentUser);
        try{return JsonSerializer.Deserialize<Saved>(bytes)??throw new IOException("Invalid saved credential.");}
        finally{CryptographicOperations.ZeroMemory(bytes);}
    }
    internal static void Save(CloudAiProvider p,Saved saved,string? root=null)
    {
        if(string.IsNullOrWhiteSpace(saved.Key)||saved.Key.Length>4096||saved.Model.Length>256||saved.Key.Any(c=>c<33||c>126))throw new ArgumentException("Invalid API key/model.");
        var path=FilePath(p,root);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bytes=JsonSerializer.SerializeToUtf8Bytes(saved);
        var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllBytes(tmp,ProtectedData.Protect(bytes,Entropy(p),DataProtectionScope.CurrentUser));File.Move(tmp,path,true);}
        finally{CryptographicOperations.ZeroMemory(bytes);if(File.Exists(tmp))File.Delete(tmp);}
    }
    internal static void Delete(CloudAiProvider p,string? root=null)=>File.Delete(FilePath(p,root));
}
