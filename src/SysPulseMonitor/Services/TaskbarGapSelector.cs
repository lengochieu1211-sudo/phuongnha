using System.Drawing;
namespace SysPulseMonitor.Services;
public static class TaskbarGapSelector
{
    // All coordinates are physical screen pixels, not monitor-relative.
    public static Rectangle? Find(Rectangle bar, IReadOnlyList<Rectangle> occupied, int width, int height, int desiredX, int gap=6)
    {
        if (bar.Width < width+gap*2 || bar.Height < height || width <= 0 || height <= 0 || occupied.Count==0) return null;
        int cursor=bar.Left+gap, end=bar.Right-gap;
        Rectangle? best=null; long distance=long.MaxValue;
        void Consider(int left,int right)
        {
            if (right-left<width) return;
            int x=Math.Clamp(desiredX,left,right-width);
            long d=Math.Abs((long)x-desiredX);
            if(d<distance){distance=d;best=new Rectangle(x,bar.Top+(bar.Height-height)/2,width,height);}
        }
        foreach(var b in occupied.Where(r=>r.IntersectsWith(bar)).OrderBy(r=>r.Left))
        {
            int a=Math.Max(bar.Left,b.Left-gap),z=Math.Min(bar.Right,b.Right+gap);
            if(z<=cursor)continue;
            if(a>cursor)Consider(cursor,Math.Min(a,end));
            cursor=Math.Max(cursor,z);
            if(cursor>=end)break;
        }
        Consider(cursor,end);return best;
    }
}
