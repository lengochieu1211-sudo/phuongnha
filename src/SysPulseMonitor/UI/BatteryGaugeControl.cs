using System.Drawing.Drawing2D;
using SysPulseMonitor.Services;

namespace SysPulseMonitor.UI;

internal sealed class BatteryGaugeControl : Control
{
    public double? WearPercent { get; set; }
    public double? HealthPercent { get; set; }
    public bool IsVietnamese { get; set; } = true;
    public bool BatteryPresent { get; set; }

    public BatteryGaugeControl()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = ThemePalette.BgCard;
        MinimumSize = new Size(200, 200);
    }

    public void UpdateBattery(bool present, double? wearPct, double? healthPct, bool vi)
    {
        BatteryPresent = present;
        WearPercent = wearPct;
        HealthPercent = healthPct;
        IsVietnamese = vi;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 4 || Height < 4) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? ThemePalette.BgWindow);

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        ThemePalette.DrawGlassCard(g, rect, ThemePalette.IsLiquidGlass ? 18 : 12);

        int size = Math.Min(Width - 48, Height - 64);
        size = Math.Max(80, size);
        int cx = (Width - size) / 2;
        int cy = 22;
        var arcRect = new Rectangle(cx, cy, size, size);

        // Background ring
        using (var trackPen = new Pen(Color.FromArgb(ThemePalette.IsLiquidGlassLight ? 60 : 45, 148, 163, 184), 14f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawArc(trackPen, arcRect, 135f, 270f);
        }

        Color ringColor = FormattingHelper.GetWearLevelColor(WearPercent, ThemePalette.IsLightMode);
        float healthVal = (float)(HealthPercent ?? (BatteryPresent ? 100.0 : 0.0));
        float sweep = Math.Clamp(healthVal / 100f, 0f, 1f) * 270f;

        if (BatteryPresent && sweep > 1f)
        {
            if (ThemePalette.IsLiquidGlass)
            {
                using var glowPen = new Pen(Color.FromArgb(55, ringColor), 20f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawArc(glowPen, arcRect, 135f, sweep);
            }
            using var valPen = new Pen(ringColor, 14f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawArc(valPen, arcRect, 135f, sweep);
        }

        using var bigFont = new Font("Segoe UI", 22f, FontStyle.Bold);
        using var subFont = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        using var smallFont = new Font("Segoe UI", 8.5f, FontStyle.Regular);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

        if (!BatteryPresent)
        {
            using var mutedBrush = new SolidBrush(ThemePalette.TextSecondary);
            g.DrawString(IsVietnamese ? "Không có pin" : "No Battery", subFont, mutedBrush, arcRect, sf);
            return;
        }

        string wearText = WearPercent.HasValue ? $"{WearPercent.Value:0.#}%" : "--";
        string wearLabel = IsVietnamese ? "ĐỘ CHAI PIN" : "WEAR LEVEL";
        string healthLine = IsVietnamese
            ? $"Sức khỏe: {FormattingHelper.FormatPercent(HealthPercent)}"
            : $"Health: {FormattingHelper.FormatPercent(HealthPercent)}";

        using var mainBrush = new SolidBrush(ringColor);
        using var labelBrush = new SolidBrush(ThemePalette.TextSecondary);
        using var healthBrush = new SolidBrush(ThemePalette.TextPrimary);

        g.DrawString(wearLabel, smallFont, labelBrush, new RectangleF(cx, cy + size * 0.25f, size, 18), sf);
        g.DrawString(wearText, bigFont, mainBrush, new RectangleF(cx, cy + size * 0.38f, size, 38), sf);
        g.DrawString(healthLine, subFont, healthBrush, new RectangleF(cx, cy + size * 0.67f, size, 22), sf);

        string assess = FormattingHelper.GetWearAssessment(WearPercent, IsVietnamese);
        g.DrawString(assess, smallFont, mainBrush, new RectangleF(10, Height - 32, Width - 20, 22), sf);
    }
}
