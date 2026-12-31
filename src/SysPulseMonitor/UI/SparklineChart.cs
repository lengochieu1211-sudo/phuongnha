using System.Drawing.Drawing2D;

namespace SysPulseMonitor.UI;

internal sealed class SparklineChart : Control
{
    private float[] _values = Array.Empty<float>();
    public string Title { get; set; } = "";
    public string CurrentText { get; set; } = "--";
    public string UnitSuffix { get; set; } = "";
    public float MinScale { get; set; } = 0f;
    public float MaxScale { get; set; } = 100f;
    public Color LineColor { get; set; } = ThemePalette.AccentCyan;

    public SparklineChart()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = ThemePalette.BgCard;
        MinimumSize = new Size(160, 110);
    }

    public void UpdateData(IEnumerable<float> values, string currentText)
    {
        _values = values.ToArray();
        CurrentText = currentText;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 4 || Height < 4) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? ThemePalette.BgWindow);

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        ThemePalette.DrawGlassCard(g, rect, ThemePalette.IsLiquidGlass ? 16 : 10, LineColor);

        // Header
        using (var titleFont = new Font("Segoe UI", 9f, FontStyle.Bold))
        using (var valFont = new Font("Segoe UI", 11f, FontStyle.Bold))
        using (var titleBrush = new SolidBrush(ThemePalette.TextSecondary))
        using (var valBrush = new SolidBrush(LineColor))
        {
            g.DrawString(Title, titleFont, titleBrush, 12, 9);
            var valSize = g.MeasureString(CurrentText, valFont);
            g.DrawString(CurrentText, valFont, valBrush, Width - valSize.Width - 12, 7);
        }

        var plot = new Rectangle(12, 34, Math.Max(20, Width - 24), Math.Max(20, Height - 46));

        // Horizontal grid lines
        int gridAlpha = ThemePalette.IsLightMode ? 75 : 42;
        using (var gridPen = new Pen(Color.FromArgb(gridAlpha, 148, 163, 184), 1f) { DashStyle = DashStyle.Dot })
        {
            for (int i = 0; i <= 3; i++)
            {
                int y = plot.Top + (plot.Height * i / 3);
                g.DrawLine(gridPen, plot.Left, y, plot.Right, y);
            }
        }

        if (_values.Length < 2)
        {
            using var waitFont = new Font("Segoe UI", 8.5f, FontStyle.Italic);
            using var waitBrush = new SolidBrush(ThemePalette.TextMuted);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(CurrentText == "--" ? "--" : "...", waitFont, waitBrush, plot, sf);
            return;
        }

        float range = Math.Max(1f, MaxScale - MinScale);
        var pts = new PointF[_values.Length];
        for (int i = 0; i < _values.Length; i++)
        {
            float x = plot.Left + (plot.Width * i / (float)(_values.Length - 1));
            float norm = Math.Clamp((_values[i] - MinScale) / range, 0f, 1f);
            float y = plot.Bottom - (norm * plot.Height);
            pts[i] = new PointF(x, y);
        }

        // Area fill
        using (var fillPath = new GraphicsPath())
        {
            fillPath.AddLines(pts);
            fillPath.AddLine(pts[^1].X, plot.Bottom, pts[0].X, plot.Bottom);
            fillPath.CloseFigure();
            using var fillBrush = new LinearGradientBrush(
                new Point(0, plot.Top),
                new Point(0, plot.Bottom),
                Color.FromArgb(ThemePalette.IsLiquidGlass ? 92 : 75, LineColor),
                Color.FromArgb(4, LineColor));
            g.FillPath(fillBrush, fillPath);
        }

        // Curve line
        using (var linePen = new Pen(LineColor, 2.1f) { LineJoin = LineJoin.Round })
        {
            g.DrawLines(linePen, pts);
        }

        // Live endpoint dot with soft glass halo
        var last = pts[^1];
        if (ThemePalette.IsLiquidGlass)
        {
            using var halo = new SolidBrush(Color.FromArgb(65, LineColor));
            g.FillEllipse(halo, last.X - 6.5f, last.Y - 6.5f, 13f, 13f);
        }
        using (var dotBrush = new SolidBrush(LineColor))
        {
            g.FillEllipse(dotBrush, last.X - 3.5f, last.Y - 3.5f, 7f, 7f);
        }
    }
}
