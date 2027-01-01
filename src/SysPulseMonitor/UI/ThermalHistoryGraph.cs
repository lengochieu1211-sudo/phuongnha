using System.Drawing.Drawing2D;
using SysPulseMonitor.Models;
using SysPulseMonitor.Services;

namespace SysPulseMonitor.UI;

internal sealed class ThermalHistoryGraph : Control
{
    private ThermalObservation? _trend;
    private int _minutes=15;
    private bool _vi=true,_fahrenheit;
    private DateTime _now;
    internal int LastRenderPointCount {get;private set;}
    internal int LastConnectedSegments {get;private set;}
    public ThermalHistoryGraph(){DoubleBuffered=true;Height=145;Tag="window";SetStyle(ControlStyles.ResizeRedraw,true);}
    internal void SetData(ThermalObservation? trend,int minutes,bool vi,bool fahrenheit,DateTime now)
    {
        bool unchanged=ReferenceEquals(_trend?.MinutePoints,trend?.MinutePoints)&&_minutes==minutes&&_vi==vi&&_fahrenheit==fahrenheit&&_now.Ticks/TimeSpan.TicksPerMinute==now.Ticks/TimeSpan.TicksPerMinute;
        _trend=trend;_minutes=minutes;_vi=vi;_fahrenheit=fahrenheit;_now=now;if(unchanged)return;
        AccessibleName=vi?"Biểu đồ nhiệt độ theo thời gian":"Temperature history chart";Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);var g=e.Graphics;g.Clear(ThemePalette.BgWindow);g.SmoothingMode=SmoothingMode.AntiAlias;
        var plot=new Rectangle(44,12,Math.Max(1,Width-56),Math.Max(1,Height-38));
        var end=new DateTime(_now.Ticks-_now.Ticks%TimeSpan.TicksPerMinute,DateTimeKind.Utc).AddMinutes(1);
        var start=end.AddMinutes(-_minutes);
        var points=_trend?.MinutePoints.Where(p=>p.AtUtc>=start&&p.AtUtc<end&&p.Samples>0).ToArray()??Array.Empty<ThermalMinutePoint>();
        LastRenderPointCount=points.Length;LastConnectedSegments=0;
        using var text=new SolidBrush(ThemePalette.TextSecondary);
        using var grid=new Pen(ThemePalette.BorderSubtle);
        using var line=new Pen(ThemePalette.AccentCyan,1.6f);
        using var extent=new Pen(Color.FromArgb(125,ThemePalette.AccentCyan),1f);
        using var amber=new Pen(ThemePalette.AccentAmber,1f){DashStyle=DashStyle.Dash};
        using var red=new Pen(ThemePalette.AccentRose,1f){DashStyle=DashStyle.Dash};
        using var dot=new SolidBrush(ThemePalette.AccentCyan);
        using var font=new Font("Segoe UI",8f);
        if(plot.Width<=1||plot.Height<=1)return;
        float low=points.Length==0?30:Math.Min(30,points.Min(p=>p.MinC)-5);
        float high=Math.Max(100,points.Length==0?100:points.Max(p=>p.MaxC)+5);
        if(_trend?.CriticalThresholdC is float crit&&float.IsFinite(crit))high=Math.Max(high,crit+5);
        float Y(float t)=>plot.Bottom-Math.Clamp((t-low)/(high-low),0,1)*plot.Height;
        float X(DateTime at)=>plot.Left+(float)Math.Clamp((at.AddSeconds(30)-start).TotalMinutes/_minutes,0,1)*plot.Width;
        for(int i=0;i<=3;i++)
        {
            float t=low+(high-low)*i/3f;float y=Y(t);
            g.DrawLine(grid,plot.Left,y,plot.Right,y);
            g.DrawString(FormattingHelper.FormatTempShort(t,_fahrenheit),font,text,1,y-7);
        }
        void Threshold(float temperature,Pen pen)
        {if(temperature>low&&temperature<high&&float.IsFinite(temperature))g.DrawLine(pen,plot.Left,Y(temperature),plot.Right,Y(temperature));}
        if(_trend!=null){Threshold(_trend.WarningThresholdC,amber);Threshold(_trend.CriticalThresholdC,red);}
        ThermalMinutePoint? previous=null;
        foreach(var p in points)
        {
            float x=X(p.AtUtc),y=Y(p.MeanC);
            g.DrawLine(extent,x,Y(p.MinC),x,Y(p.MaxC));
            // A missing minute, detected gap, or poorly observed bucket breaks the line, even if temperatures coincide.
            if(previous!=null&&ThermalAdviser.CanConnect(previous,p))
            {g.DrawLine(line,X(previous.AtUtc),Y(previous.MeanC),x,y);LastConnectedSegments++;}
            g.FillEllipse(dot,x-1.8f,y-1.8f,3.6f,3.6f);previous=p;
        }
        if(points.Length==0)g.DrawString(_vi?"Chưa có mẫu đo hợp lệ":"No valid observations",font,text,plot.Left+8,plot.Top+6);
        string left=start.ToLocalTime().ToString(_minutes>=1440?"dd/MM HH:mm":"HH:mm"),right=end.ToLocalTime().ToString(_minutes>=1440?"dd/MM HH:mm":"HH:mm");
        g.DrawString(left,font,text,plot.Left,plot.Bottom+3);
        g.DrawString(right,font,text,plot.Right-g.MeasureString(right,font).Width,plot.Bottom+3);
    }
}
