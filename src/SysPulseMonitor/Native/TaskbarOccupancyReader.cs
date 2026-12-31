using System.Drawing;
using System.Windows.Automation;
namespace SysPulseMonitor.Native;
internal static class TaskbarOccupancyReader
{
    // Query only taskbar control bounds. No names, process data, or click/automation actions.
    // A missing/partial provider fails closed, so no unverified gap is used.
    internal static Rectangle[]? Read(Rectangle bar)
    {
        try
        {
            IntPtr hwnd=IntPtr.Zero;
            Win32Api.EnumWindows((h,_)=>{
                var name=new System.Text.StringBuilder(128);
                Win32Api.GetClassName(h,name,name.Capacity);
                if((name.ToString()=="Shell_TrayWnd"||name.ToString()=="Shell_SecondaryTrayWnd") &&
                    Win32Api.GetWindowRect(h,out var r) && r.ToRectangle()==bar){hwnd=h;return false;}
                return true;
            },IntPtr.Zero);
            if(hwnd==IntPtr.Zero)return null;
            var root=AutomationElement.FromHandle(hwnd);
            if(root==null)return null;
            var condition=new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.MenuItem),
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.ListItem),
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.TabItem),
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Edit),
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.CheckBox),
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Hyperlink),
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.SplitButton),
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Custom));
            var request=new CacheRequest();
            request.Add(AutomationElement.BoundingRectangleProperty);
            request.Add(AutomationElement.IsOffscreenProperty);
            request.Add(AutomationElement.ControlTypeProperty);
            using(request.Activate())
            {
                var found=root.FindAll(TreeScope.Descendants,condition);
                if(found.Count<3 || found.Count>500)return null;
                var list=new List<Rectangle>();int buttons=0;
                foreach(AutomationElement element in found)
                {
                    if(element.Cached.IsOffscreen)continue;
                    var b=element.Cached.BoundingRectangle;
                    if(b.IsEmpty || !double.IsFinite(b.X)||!double.IsFinite(b.Y)||!double.IsFinite(b.Width)||!double.IsFinite(b.Height)||b.Width<=0||b.Height<=0)continue;
                    if(b.X < int.MinValue || b.Y < int.MinValue || b.Right > int.MaxValue || b.Bottom > int.MaxValue)continue;
                    var rect=Rectangle.Intersect(bar,Rectangle.FromLTRB((int)Math.Floor(b.Left),(int)Math.Floor(b.Top),(int)Math.Ceiling(b.Right),(int)Math.Ceiling(b.Bottom)));
                    if(rect.Width<=0||rect.Height<=0)continue;
                    if(element.Cached.ControlType==ControlType.Button)buttons++;
                    list.Add(rect);
                }
                // No real taskbar-button geometry means there is no verified layout.
                return buttons>=3 && list.Count>=3?list.ToArray():null;
            }
        }
        catch{return null;}
    }
}
