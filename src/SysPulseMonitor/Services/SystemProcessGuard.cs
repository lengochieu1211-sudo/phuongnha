using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
namespace SysPulseMonitor.Services;
internal static class SystemProcessGuard
{
    [DllImport("kernel32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsProcessCritical(IntPtr process,[MarshalAs(UnmanagedType.Bool)] out bool critical);
    [DllImport("advapi32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr process,uint access,out SafeAccessTokenHandle token);
    internal static bool CanCloseUserWindow(Process p)
    {
        try{
            if(p.Id<=4||p.Id==Environment.ProcessId||p.MainWindowHandle==IntPtr.Zero)return false;
            string? path=p.MainModule?.FileName;
            if(string.IsNullOrWhiteSpace(path)||Path.GetFullPath(path).StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))return false;
            if(!IsProcessCritical(p.Handle,out var critical)||critical||!OpenProcessToken(p.Handle,0x0008,out var token))return false;
            using(token) using(var owner=new WindowsIdentity(token.DangerousGetHandle())) using(var current=WindowsIdentity.GetCurrent())return owner.User!=null&&current.User!=null&&owner.User.Equals(current.User);
        }catch{return false;}
    }
}
