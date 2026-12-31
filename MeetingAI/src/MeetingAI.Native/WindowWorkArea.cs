using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Runtime.InteropServices;

namespace MeetingAI.Native;

/// <summary>Fit normal native windows to the available work area, leaving the real Win32 title bar accessible.</summary>
internal static class WindowWorkArea
{
    internal static Rect FitRect(Rect work,double desiredWidth,double desiredHeight,double margin=8)
    {
        if(work.Width<=0||work.Height<=0)throw new ArgumentOutOfRangeException(nameof(work));
        double padding=Math.Max(0,Math.Min(margin,Math.Min(work.Width,work.Height)/10));
        double width=Math.Min(Math.Max(1,desiredWidth),Math.Max(1,work.Width-2*padding));
        double height=Math.Min(Math.Max(1,desiredHeight),Math.Max(1,work.Height-2*padding));
        return new Rect(work.Left+(work.Width-width)/2,work.Top+(work.Height-height)/2,width,height);
    }
    internal static void Configure(Window window)
    {
        // Establish safe primary-monitor DIP bounds before the native HWND first becomes visible.
        var preferredWidth=window.Width;var preferredHeight=window.Height;
        var preferredMinWidth=window.MinWidth;var preferredMinHeight=window.MinHeight;
        if(!double.IsFinite(preferredWidth)||!double.IsFinite(preferredHeight))return;
        window.WindowStartupLocation=WindowStartupLocation.Manual;
        FitLogical(window,SystemParameters.WorkArea,preferredWidth,preferredHeight,preferredMinWidth,preferredMinHeight);
        // Refine against the actual monitor containing the owner/window after DPI and HWND are known.
        window.SourceInitialized+=(_,_)=>FitActual(window,preferredWidth,preferredHeight,preferredMinWidth,preferredMinHeight,true);
        window.Loaded+=(_,_)=>FitActual(window,preferredWidth,preferredHeight,preferredMinWidth,preferredMinHeight,true);
        window.StateChanged+=(_,_)=>{
            if(window.WindowState==WindowState.Normal)
                window.Dispatcher.BeginInvoke(new Action(()=>FitActual(window,window.Width,window.Height,preferredMinWidth,preferredMinHeight,false)));
        };
    }
    private static void FitLogical(Window window,Rect work,double width,double height,double minWidth,double minHeight)
    {
        var fitted=FitRect(work,width,height);
        window.MinWidth=Math.Min(minWidth,fitted.Width);
        window.MinHeight=Math.Min(minHeight,fitted.Height);
        window.Width=fitted.Width;window.Height=fitted.Height;window.Left=fitted.Left;window.Top=fitted.Top;
    }
    private static void FitActual(Window window,double width,double height,double minWidth,double minHeight,bool center)
    {
        if(window.WindowState!=WindowState.Normal||!double.IsFinite(width)||!double.IsFinite(height))return;
        try
        {
            var hwnd=new WindowInteropHelper(window).Handle;if(hwnd==IntPtr.Zero)return;
            var owner=window.Owner!=null?new WindowInteropHelper(window.Owner).Handle:IntPtr.Zero;
            var monitor=System.Windows.Forms.Screen.FromHandle(center&&owner!=IntPtr.Zero?owner:hwnd);
            var work=monitor.WorkingArea;
            var dpi=VisualTreeHelper.GetDpi(window);
            double scaleX=Math.Max(.5,dpi.DpiScaleX),scaleY=Math.Max(.5,dpi.DpiScaleY);
            var fitted=FitRect(new Rect(work.X,work.Y,work.Width,work.Height),width*scaleX,height*scaleY,8*Math.Max(scaleX,scaleY));
            window.MinWidth=Math.Max(0,Math.Min(minWidth,fitted.Width/scaleX));
            window.MinHeight=Math.Max(0,Math.Min(minHeight,fitted.Height/scaleY));
            if(!center&&GetWindowRect(hwnd,out var current)&&current.Left>=work.Left-8&&current.Top>=work.Top-8&&current.Right<=work.Right+8&&current.Bottom<=work.Bottom+8)return;
            // Only move/recenter at startup or when the restored frame is off-screen. Do not fight dragging.
            window.Width=fitted.Width/scaleX;window.Height=fitted.Height/scaleY;
            SetWindowPos(hwnd,IntPtr.Zero,(int)Math.Round(fitted.X),(int)Math.Round(fitted.Y),
                (int)Math.Floor(fitted.Width),(int)Math.Floor(fitted.Height),0x0014); // NOZORDER | NOACTIVATE
        }
        catch(Exception ex){MeetingAI.Core.Services.AppLogger.Error("Fit native window",ex);}
    }
    internal static bool FitsMonitor(Window window)
    {
        IntPtr hwnd=new WindowInteropHelper(window).Handle;if(hwnd==IntPtr.Zero||!GetWindowRect(hwnd,out var rect))return false;
        var w=System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea;
        return rect.Left>=w.Left-8&&rect.Top>=w.Top-8&&rect.Right<=w.Right+8&&rect.Bottom<=w.Bottom+8;
    }
#if MEETINGAI_NATIVE_CI
    internal static bool NativeTitleBarDraggable(Window window)
    {
        IntPtr hwnd=new WindowInteropHelper(window).Handle;
        if(hwnd==IntPtr.Zero||!GetWindowRect(hwnd,out var r))return false;
        double scale=VisualTreeHelper.GetDpi(window).DpiScaleY;
        int x=r.Left+(r.Right-r.Left)/2,y=r.Top+(int)Math.Round(18*scale);
        long packed=(ushort)x|((long)(ushort)y<<16);
        // WM_NCHITTEST: HTCAPTION is the real native drag hit result.
        return SendMessage(hwnd,0x0084,IntPtr.Zero,new IntPtr(packed)).ToInt64()==2;
    }
    internal static bool CaptureFullFrame(Window window,string path)
    {
        IntPtr hwnd=new WindowInteropHelper(window).Handle;
        if(hwnd==IntPtr.Zero||!GetWindowRect(hwnd,out var r)||r.Right<=r.Left||r.Bottom<=r.Top)return false;
        using var image=new System.Drawing.Bitmap(r.Right-r.Left,r.Bottom-r.Top);
        using var graphics=System.Drawing.Graphics.FromImage(image);
        var dc=graphics.GetHdc();bool ok;
        try{ok=PrintWindow(hwnd,dc,2);}
        finally{graphics.ReleaseHdc(dc);}
        if(!ok)return false;
        image.Save(path,System.Drawing.Imaging.ImageFormat.Png);return true;
    }
    [DllImport("user32.dll")]private static extern IntPtr SendMessage(IntPtr hwnd,uint message,IntPtr wParam,IntPtr lParam);
    [DllImport("user32.dll")]private static extern bool PrintWindow(IntPtr hwnd,IntPtr dc,uint flags);
#endif
    [StructLayout(LayoutKind.Sequential)]private struct NativeRect{public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll")]private static extern bool GetWindowRect(IntPtr hwnd,out NativeRect rect);
    [DllImport("user32.dll")]private static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int cx,int cy,uint flags);
}
