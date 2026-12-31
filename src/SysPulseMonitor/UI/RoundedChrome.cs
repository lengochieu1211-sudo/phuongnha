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

    internal static bool IsFullButtonPainted(Control control) => control is Button b && b.FlatStyle == FlatStyle.Flat && b.Image == null && Tracked.TryGetValue(control, out _);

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
        if (IsFullButtonPainted(control))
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
            if (_control.IsDisposed || Handle == IntPtr.Zero || _control.Width < 12 || _control.Height < 12) return;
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

    // Paint the entire surface, not just the native rectangular border.
    // WinForms still owns focus, keyboard/click handling and UI Automation roles.
    private static void DrawButtonCornerBorder(Button button, Graphics graphics, State state)
    {
        if (button.Width < 12 || button.Height < 12 || button.FlatStyle != FlatStyle.Flat || button.Image != null) return;
        var saved=graphics.Save();
        try
        {
            graphics.SmoothingMode=SmoothingMode.None;
            using(var background=new SolidBrush(ThemePalette.ResolveOpaqueSurface(button.Parent)))
                graphics.FillRectangle(background,button.ClientRectangle);
            graphics.SmoothingMode=SmoothingMode.AntiAlias;
            int radius=Radius(button);
            using var curve=ThemePalette.CreateRoundedRect(new Rectangle(0,0,button.Width-1,button.Height-1),radius);
            Color fill=button.BackColor;
            if(button.Enabled && state.Pressed && button.FlatAppearance.MouseDownBackColor.A==255)fill=button.FlatAppearance.MouseDownBackColor;
            else if(button.Enabled && state.Hovered && button.FlatAppearance.MouseOverBackColor.A==255)fill=button.FlatAppearance.MouseOverBackColor;
            if(!button.Enabled)fill=ThemePalette.BgCard;
            using(var fillBrush=new SolidBrush(fill))graphics.FillPath(fillBrush,curve);
            if(button.FlatAppearance.BorderSize>0)
            {
                Color border=button.FlatAppearance.BorderColor.IsEmpty?ThemePalette.BorderSubtle:button.FlatAppearance.BorderColor;
                using var pen=new Pen(border);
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
            TextRenderer.DrawText(graphics,button.Text,button.Font,textRect,button.Enabled?button.ForeColor:ThemePalette.TextMuted,flags);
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
