using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SysPulseMonitor.UI;

/// <summary>
/// Shared subtle rounded geometry. Preserve native WinForms keyboard input,
/// dropdown lists, focus, spin buttons and accessibility; only clip the outer
/// control window. Table cells, checkboxes and native popup menus stay native.
/// </summary>
internal static class RoundedChrome
{
    private sealed class State
    {
        public Size LastSize;
        public int LastDpi;
        public bool Applied;
        public bool Hovered, Pressed;
        public InputChromeWindow? NativeBorder;
    }

    private static readonly ConditionalWeakTable<Control, State> Tracked = new();

    private static bool OwnsButton(Button b)=>b.FlatStyle==FlatStyle.Flat&&(b.Image==null||VectorIcons.Kind(b)!=null);
    internal static bool IsFullButtonPainted(Control control) => !SystemInformation.HighContrast && control is Button b && OwnsButton(b) && Tracked.TryGetValue(control, out _);
    internal static void RefreshButton(Button button)
    {
        if(Tracked.TryGetValue(button,out var state))Apply(button,state);
        button.Invalidate();
    }

    internal static bool IsInteractive(Control control) =>
        control is Button or TextBoxBase or ComboBox or NumericUpDown or DateTimePicker;

    internal static void AttachTree(Control control)
    {
        if (control.IsDisposed || control is DataGridView) return;
        if (!Tracked.TryGetValue(control, out var state))
        {
            state = Tracked.GetValue(control, _ => new State());
            if (IsInteractive(control))
            {
                control.SizeChanged += (_, _) => Apply(control, state);
                control.HandleCreated += (_, _) => Apply(control, state);
                control.DpiChangedAfterParent += (_, _) => Apply(control, state);
                if (control is Button button)
                {
                    button.Paint += (_, e) => DrawButtonCornerBorder(button, e.Graphics, state);
                    button.MouseEnter += (_, _) => { state.Hovered=true; button.Invalidate(); };
                    button.MouseLeave += (_, _) => { state.Hovered=false; state.Pressed=false; button.Invalidate(); };
                    button.MouseDown += (_, e) => { if(e.Button==MouseButtons.Left){state.Pressed=true;button.Invalidate();} };
                    button.MouseUp += (_, _) => { state.Pressed=false; button.Invalidate(); };
                    button.MouseCaptureChanged += (_, _) => { if(!button.Capture){state.Pressed=false;button.Invalidate();} };
                    button.KeyDown += (_, e) => { if(e.KeyCode==Keys.Space){state.Pressed=true;button.Invalidate();} };
                    button.KeyUp += (_, _) => { state.Pressed=false;button.Invalidate(); };
                    button.LostFocus += (_, _) => { state.Pressed=false;button.Invalidate(); };
                    button.GotFocus += (_, _) => button.Invalidate();
                }
                else
                {
                    state.NativeBorder = new InputChromeWindow(control);
                    control.HandleCreated += (_, _) => state.NativeBorder.Attach();
                    control.HandleDestroyed += (_, _) => state.NativeBorder.Detach();
                    control.GotFocus += (_, _) => control.Invalidate();
                    control.LostFocus += (_, _) => control.Invalidate();
                    if (control.IsHandleCreated) state.NativeBorder.Attach();
                }
            }
            else
            {
                control.ControlAdded += (_, e) =>
                {
                    if (e.Control != null) AttachTree(e.Control);
                };
            }
        }

        if (IsInteractive(control))
        {
            Apply(control, state);
            // ComboBox/NumericUpDown own an edit/spin control; do not round it twice.
            return;
        }

        foreach (Control child in control.Controls) AttachTree(child);
    }

    private static int Radius(Control control)
    {
        int logical = control is Button ? 6 : 5;
        return Math.Max(2, Math.Min((int)Math.Round(logical * control.DeviceDpi / 96.0),
            Math.Min(control.Width, control.Height) / 3));
    }

    private static void Apply(Control control, State state)
    {
        if (control.IsDisposed || control.Width < 12 || control.Height < 12) return;
        // A clipped HWND cannot paint its corner pixels when DrawToBitmap calls WM_PRINT.
        // Flat buttons paint their entire parent-colored surface instead; native inputs retain the region.
        if (SystemInformation.HighContrast || IsFullButtonPainted(control))
        {
            var previous=control.Region;
            if(previous!=null){control.Region=null;previous.Dispose();}
            state.Applied=true;state.LastSize=control.Size;state.LastDpi=control.DeviceDpi;
            return;
        }
        if (state.Applied && state.LastSize == control.Size && state.LastDpi == control.DeviceDpi
            && control.Region != null) return;

        using var path = ThemePalette.CreateRoundedRect(new Rectangle(0, 0, control.Width, control.Height), Radius(control));
        var old = control.Region;
        control.Region = new Region(path);
        old?.Dispose();
        state.LastSize = control.Size;
        state.LastDpi = control.DeviceDpi;
        state.Applied = true;
    }

    // Paint the native border itself, not merely the clipped window region.
    private sealed class InputChromeWindow : NativeWindow
    {
        private readonly Control _control;
        public InputChromeWindow(Control control) => _control = control;
        public void Attach() { if (Handle == IntPtr.Zero && _control.IsHandleCreated) AssignHandle(_control.Handle); }
        public void Detach() { if (Handle != IntPtr.Zero) ReleaseHandle(); }
        [DllImport("user32.dll")] private static extern IntPtr GetWindowDC(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (SystemInformation.HighContrast || _control.IsDisposed || Handle == IntPtr.Zero || _control.Width < 12 || _control.Height < 12) return;
            if (m.Msg != 0x000F && m.Msg != 0x0085 && m.Msg != 0x0317) return;
            bool print = m.Msg == 0x0317;
            IntPtr dc = print ? m.WParam : GetWindowDC(Handle);
            if (dc == IntPtr.Zero) return;
            try
            {
                using var g = Graphics.FromHdc(dc);
                var r = new Rectangle(0,0,_control.Width-1,_control.Height-1);
                using var curve = ThemePalette.CreateRoundedRect(r, Radius(_control));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using var outside = new GraphicsPath(FillMode.Alternate);
                outside.AddRectangle(new Rectangle(0,0,_control.Width,_control.Height));
                outside.AddPath(curve,false);
                using var brush = new SolidBrush(ThemePalette.ResolveOpaqueSurface(_control.Parent));
                g.FillPath(brush,outside);
                using var pen = new Pen(_control.ContainsFocus ? ThemePalette.AccentCyan : ThemePalette.BorderSubtle);
                g.DrawPath(pen,curve);
            }
            catch (Exception) { /* native control remains usable if custom paint fails */ }
            finally { if (!print) ReleaseDC(Handle,dc); }
        }
    }

    private static GraphicsPath RoundedPath(RectangleF b,float radius)
    {
        var path=new GraphicsPath();float d=Math.Min(radius*2,Math.Min(b.Width,b.Height));
        if(d<=0)return path;
        path.AddArc(b.X,b.Y,d,d,180,90);path.AddArc(b.Right-d,b.Y,d,d,270,90);
        path.AddArc(b.Right-d,b.Bottom-d,d,d,0,90);path.AddArc(b.X,b.Bottom-d,d,d,90,90);
        path.CloseFigure();return path;
    }

    // Paint the entire surface, not just the native rectangular border.
    // WinForms still owns focus, keyboard/click handling and UI Automation roles.
    private static void DrawButtonCornerBorder(Button button, Graphics graphics, State state)
    {
        if (SystemInformation.HighContrast || button.Width < 12 || button.Height < 12 || !OwnsButton(button)) return;
        var saved=graphics.Save();
        try
        {
            graphics.SmoothingMode=SmoothingMode.None;
            using(var background=new SolidBrush(ThemePalette.ResolveOpaqueSurface(button.Parent)))
                graphics.FillRectangle(background,button.ClientRectangle);
            graphics.SmoothingMode=SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode=PixelOffsetMode.HighQuality;
            int radius=Radius(button);
            float stroke=Math.Max(1f,button.DeviceDpi/96f);
            // Keep the full antialiased outline inside the client rectangle rather than clipping half the pen.
            float inset=stroke/2f+.25f;
            using var curve=RoundedPath(new RectangleF(inset,inset,button.Width-2*inset,button.Height-2*inset),radius);
            Color fill=button.BackColor;
            if(button.Enabled && state.Pressed && button.FlatAppearance.MouseDownBackColor.A==255)fill=button.FlatAppearance.MouseDownBackColor;
            else if(button.Enabled && state.Hovered && button.FlatAppearance.MouseOverBackColor.A==255)fill=button.FlatAppearance.MouseOverBackColor;
            if(!button.Enabled)fill=ThemePalette.BgCard;
            using(var fillBrush=new SolidBrush(fill))graphics.FillPath(fillBrush,curve);
            if(button.FlatAppearance.BorderSize>0)
            {
                Color border=button.FlatAppearance.BorderColor.IsEmpty?ThemePalette.BorderSubtle:button.FlatAppearance.BorderColor;
                using var pen=new Pen(border,stroke);
                graphics.DrawPath(pen,curve);
            }
            var textRect=Rectangle.FromLTRB(button.Padding.Left+3,button.Padding.Top+1,
                Math.Max(button.Padding.Left+4,button.Width-button.Padding.Right-3),
                Math.Max(button.Padding.Top+2,button.Height-button.Padding.Bottom-1));
            var flags=TextFormatFlags.NoPrefix|TextFormatFlags.PreserveGraphicsClipping|TextFormatFlags.EndEllipsis;
            flags|=button.Text.Contains('\n')?TextFormatFlags.WordBreak:TextFormatFlags.SingleLine;
            flags|=button.TextAlign is ContentAlignment.TopLeft or ContentAlignment.MiddleLeft or ContentAlignment.BottomLeft?TextFormatFlags.Left:
                button.TextAlign is ContentAlignment.TopRight or ContentAlignment.MiddleRight or ContentAlignment.BottomRight?TextFormatFlags.Right:TextFormatFlags.HorizontalCenter;
            flags|=button.TextAlign is ContentAlignment.TopLeft or ContentAlignment.TopCenter or ContentAlignment.TopRight?TextFormatFlags.Top:
                button.TextAlign is ContentAlignment.BottomLeft or ContentAlignment.BottomCenter or ContentAlignment.BottomRight?TextFormatFlags.Bottom:TextFormatFlags.VerticalCenter;
            if(button.Image!=null&&VectorIcons.Kind(button)!=null)
            {
                // Image-bearing buttons must use the same complete rounded surface.
                // Preserve the existing centered layout and separate glyph from caption by four logical pixels.
                int gap=string.IsNullOrEmpty(button.Text)?0:Math.Max(1,(int)Math.Round(4*button.DeviceDpi/96.0));
                int iw=Math.Min(button.Image.Width,textRect.Width),ih=Math.Min(button.Image.Height,textRect.Height);
                int tw=string.IsNullOrEmpty(button.Text)?0:Math.Min(Math.Max(0,textRect.Width-iw-gap),
                    TextRenderer.MeasureText(graphics,button.Text,button.Font,Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix).Width+2);
                int groupWidth=iw+gap+tw;
                int x=textRect.Left+Math.Max(0,(textRect.Width-groupWidth)/2);
                int y=textRect.Top+Math.Max(0,(textRect.Height-ih)/2);
                if(iw>0&&ih>0){if(iw==button.Image.Width&&ih==button.Image.Height)graphics.DrawImageUnscaled(button.Image,x,y);else graphics.DrawImage(button.Image,new Rectangle(x,y,iw,ih));}
                if(tw>0)TextRenderer.DrawText(graphics,button.Text,button.Font,new Rectangle(x+iw+gap,textRect.Top,tw,textRect.Height),button.Enabled?button.ForeColor:ThemePalette.TextMuted,
                    TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.PreserveGraphicsClipping|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.Left);
            }
            else TextRenderer.DrawText(graphics,button.Text,button.Font,textRect,button.Enabled?button.ForeColor:ThemePalette.TextMuted,flags);
            if(button.Focused && button.Enabled)
            {
                using var focusPath=ThemePalette.CreateRoundedRect(new Rectangle(2,2,button.Width-5,button.Height-5),Math.Max(2,radius-2));
                using var focus=new Pen(ThemePalette.BorderAccent){DashStyle=DashStyle.Dot};
                graphics.DrawPath(focus,focusPath);
            }
        }
        finally{graphics.Restore(saved);}
    }
}
