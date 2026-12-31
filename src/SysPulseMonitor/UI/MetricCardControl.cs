using System.Drawing.Drawing2D;

namespace SysPulseMonitor.UI;

internal sealed class MetricCardControl : Control
{
    public string Title { get; set; } = "";
    public string PrimaryValue { get; set; } = "--";
    public string SecondaryText { get; set; } = "";
    public string FooterText { get; set; } = "";
    public float? ProgressPercent { get; set; }
    public Color AccentColor { get; set; } = ThemePalette.AccentCyan;
    public Color ValueColor { get; set; } = ThemePalette.TextPrimary;

    public MetricCardControl()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = ThemePalette.BgCard;
        MinimumSize = new Size(160, 102);
    }

    public void SetData(string title, string primary, string secondary, string footer, float? progressPct, Color accent, Color? valColor = null)
    {
        Title = title;
        PrimaryValue = primary;
        SecondaryText = secondary;
        FooterText = footer;
        ProgressPercent = progressPct;
        AccentColor = accent;
        ValueColor = valColor ?? ThemePalette.TextPrimary;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 4 || Height < 4) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? ThemePalette.BgWindow);

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        ThemePalette.DrawGlassCard(g, rect, ThemePalette.IsLiquidGlass ? 16 : 10, AccentColor);

        // Left vertical rounded accent pill
        using (var stripe = new SolidBrush(AccentColor))
        using (var stripePath = ThemePalette.CreateRoundedRect(new Rectangle(2, 16, 4, Math.Max(16, Height - 32)), 2))
        {
            g.FillPath(stripe, stripePath);
        }

        using var titleFont = new Font("Segoe UI", 8.5f, FontStyle.Bold);
        using var valFont = new Font("Segoe UI", 17f, FontStyle.Bold);
        using var subFont = new Font("Segoe UI", 8.5f, FontStyle.Regular);
        using var titleBrush = new SolidBrush(ThemePalette.TextSecondary);
        using var valBrush = new SolidBrush(ValueColor);
        using var subBrush = new SolidBrush(ThemePalette.TextPrimary);
        using var footBrush = new SolidBrush(ThemePalette.TextMuted);

        g.DrawString(Title.ToUpperInvariant(), titleFont, titleBrush, 14, 10);
        g.DrawString(PrimaryValue, valFont, valBrush, 12, 26);

        if (!string.IsNullOrEmpty(SecondaryText))
        {
            using var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            g.DrawString(SecondaryText, subFont, subBrush, new RectangleF(14, 58, Width - 26, 18), sf);
        }

        if (ProgressPercent.HasValue)
        {
            int barY = Height - 24;
            var barBg = new Rectangle(14, barY, Math.Max(10, Width - 28), 6);
            Color trackCol = ThemePalette.IsLiquidGlassLight ? Color.FromArgb(65, 148, 184, 224) : Color.FromArgb(48, 148, 163, 184);
            using var bgTrack = new SolidBrush(trackCol);
            using var bgPath = ThemePalette.CreateRoundedRect(barBg, 3);
            g.FillPath(bgTrack, bgPath);

            float pct = Math.Clamp(ProgressPercent.Value, 0f, 100f);
            int fillW = (int)Math.Round(barBg.Width * (pct / 100f));
            if (fillW > 2)
            {
                var fillRect = new Rectangle(barBg.X, barBg.Y, fillW, barBg.Height);
                using var fillBrush = new SolidBrush(AccentColor);
                using var fillPath = ThemePalette.CreateRoundedRect(fillRect, 3);
                g.FillPath(fillBrush, fillPath);
                if (ThemePalette.IsLiquidGlass)
                {
                    using var gloss = new SolidBrush(Color.FromArgb(95, 255, 255, 255));
                    g.FillRectangle(gloss, fillRect.X + 2, fillRect.Y + 1, Math.Max(1, fillRect.Width - 4), 2);
                }
            }
        }

        if (!string.IsNullOrEmpty(FooterText))
        {
            using var footFont = new Font("Segoe UI", 7.8f);
            using var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            int y = ProgressPercent.HasValue ? Height - 16 : Height - 20;
            g.DrawString(FooterText, footFont, footBrush, new RectangleF(14, y, Width - 26, 15), sf);
        }
    }
}
