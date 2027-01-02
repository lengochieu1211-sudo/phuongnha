using System.Runtime.CompilerServices;

namespace SysPulseMonitor.UI;

// Shared spacing for wrapped native toolbar/action rows. Keeps grouping compact, with a real
// 8 logical px horizontal gap and 6 px between rows; no new decorative surface or event actions.
internal static class ActionRowLayout
{
    private sealed class State { public bool Updating; public Control? HeightOwner; public int Height; public bool AlignInputs; }
    private static readonly ConditionalWeakTable<FlowLayoutPanel,State> States=new();
    internal static bool IsManaged(FlowLayoutPanel row)=>States.TryGetValue(row,out _);
    private static int Px(int logical,int dpi)=>Math.Max(1,(int)Math.Round(logical*dpi/96d));
    internal static void Apply(FlowLayoutPanel row,int logicalHeight=30,bool alignInputs=true,Control? heightOwner=null)
    {
        var state=States.GetValue(row,r=>
        {
            var st=new State();
            r.DpiChangedAfterParent+=(_,_)=>{Space(r,st.Height,st.AlignInputs,r.DeviceDpi);UpdateHeight(r,st);};
            r.Layout+=(_,_)=>UpdateHeight(r,st);
            return st;
        });
        state.Height=logicalHeight;state.AlignInputs=alignInputs;state.HeightOwner=heightOwner;
        Space(row,logicalHeight,alignInputs,row.DeviceDpi);UpdateHeight(row,state);
    }
    internal static void RefreshTree(Control root)
    {
        if(root is FlowLayoutPanel row&&States.TryGetValue(row,out var state))
        {Space(row,state.Height,state.AlignInputs,row.DeviceDpi);UpdateHeight(row,state);}
        foreach(Control child in root.Controls)RefreshTree(child);
    }
    // dpi argument also allows deterministic native scaled-control geometry fixtures without claiming
    // the Windows runner physically changed its display DPI.
    internal static void Space(FlowLayoutPanel row,int logicalHeight,bool alignInputs,int dpi)
    {
        int height=Px(logicalHeight,dpi),right=Px(8,dpi),top=Px(3,dpi),bottom=Px(3,dpi);
        row.SuspendLayout();
        foreach(Control c in row.Controls)
        {
            if(c is Button b)
            {
                int minWidth=TextRenderer.MeasureText(b.Text,b.Font).Width+Px(14,dpi)+VectorIcons.ExtraWidth(b);
                if(b.AutoSize)b.MinimumSize=new Size(Math.Max(b.MinimumSize.Width,minWidth),height);
                else if(b.Width<minWidth)b.Width=minWidth;
                if(b.Height!=height)b.Height=height;
                b.Margin=new Padding(0,top,right,bottom);
            }
            else if(alignInputs && (c is TextBoxBase or ComboBox or NumericUpDown or DateTimePicker))
            {
                int extra=Math.Max(0,height-c.Height);
                c.Margin=new Padding(0,top+extra/2,right,bottom+extra-extra/2);
            }
        }
        row.ResumeLayout(true);
    }
    internal static int RequiredHeight(FlowLayoutPanel row,int availableWidth)
    {
        int available=Math.Max(1,availableWidth-row.Padding.Horizontal),used=0,line=0,total=row.Padding.Vertical;
        foreach(Control c in row.Controls)
        {
            if(row.Visible&&!c.Visible)continue;
            int width=c.Width+c.Margin.Horizontal,height=c.Height+c.Margin.Vertical;
            if(row.WrapContents&&used>0&&used+width>available){total+=line;used=0;line=0;}
            used+=width;line=Math.Max(line,height);
        }
        return Math.Max(1,total+line);
    }
    private static void UpdateHeight(FlowLayoutPanel row,State state)
    {
        if(state.Updating||state.HeightOwner==null||row.IsDisposed||row.ClientSize.Width<20)return;
        var owner=state.HeightOwner;
        int required=RequiredHeight(row,row.ClientSize.Width)+owner.Padding.Vertical;
        if(owner.Height==required)return;
        state.Updating=true;
        try{owner.Height=required;}finally{state.Updating=false;}
    }
}
