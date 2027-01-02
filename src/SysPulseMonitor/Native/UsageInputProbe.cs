using System.Runtime.InteropServices;
using System.Text;
namespace SysPulseMonitor.Native;
internal static class UsageInputProbe
{
    [StructLayout(LayoutKind.Sequential)] private struct LastInput { public uint Size,Tick; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput info);
    [DllImport("user32.dll",SetLastError=true)] private static extern IntPtr OpenInputDesktop(uint flags,bool inherit,uint access);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool GetUserObjectInformation(IntPtr h,int index,StringBuilder value,uint size,out uint needed);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr h);
    internal static double? ReadIdleSeconds()
    {
        IntPtr desktop=IntPtr.Zero;
        try
        {
            desktop=OpenInputDesktop(0,false,1);
            if(desktop==IntPtr.Zero)return null;
            var name=new StringBuilder(256);
            if(!GetUserObjectInformation(desktop,2,name,512,out _)||!name.ToString().Equals("Default",StringComparison.OrdinalIgnoreCase))return null;
            var info=new LastInput{Size=(uint)Marshal.SizeOf<LastInput>()};
            if(!GetLastInputInfo(ref info))return null;
            uint elapsed=unchecked((uint)Environment.TickCount64-info.Tick);
            // A nonmonotonic future tick (documented by Windows) is not a valid idle measurement.
            return elapsed>int.MaxValue?null:elapsed/1000d;
        }
        catch{return null;}
        finally{if(desktop!=IntPtr.Zero)CloseDesktop(desktop);}
    }
}
