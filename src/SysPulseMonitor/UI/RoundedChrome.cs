using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;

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
    }

    private static readonly ConditionalWeakTable<Control, State> Tracked = new();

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
                    button.Paint += (_, e) => DrawButtonCornerBorder(button, e.Graphics);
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

    private static void DrawButtonCornerBorder(Button button, Graphics graphics)
    {
        if (button.Width < 12 || button.Height < 12) return;
        var original = graphics.SmoothingMode;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        // The native window region clips corners on screen. Paint the same corner
        // surface for off-screen WinForms renders as well, including solid buttons.
        using var outer = ThemePalette.CreateRoundedRect(new Rectangle(0, 0, button.Width, button.Height), Radius(button));
        using var outside = new GraphicsPath(FillMode.Alternate);
        outside.AddRectangle(button.ClientRectangle);
        outside.AddPath(outer, false);
        using var clearBrush = new SolidBrush(ThemePalette.ResolveOpaqueSurface(button.Parent));
        graphics.FillPath(clearBrush, outside);

        if (button.FlatStyle == FlatStyle.Flat && button.FlatAppearance.BorderSize > 0)
        {
            using var path = ThemePalette.CreateRoundedRect(new Rectangle(0, 0, button.Width - 1, button.Height - 1), Radius(button));
            Color color = button.FlatAppearance.BorderColor.IsEmpty ? ThemePalette.BorderSubtle : button.FlatAppearance.BorderColor;
            using var pen = new Pen(color);
            graphics.DrawPath(pen, path);
        }
        graphics.SmoothingMode = original;
    }
}
