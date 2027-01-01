using System.Drawing.Drawing2D;
using System.Reflection;
using SysPulseMonitor.Models;
using SysPulseMonitor.Services;

namespace SysPulseMonitor.UI;

internal static class ThemePalette
{
    public static AppThemeMode CurrentMode { get; private set; } = AppThemeMode.Dark;
    public static bool IsLightMode { get; private set; }
    public static bool IsLiquidGlass { get; private set; }
    public static bool IsLiquidGlassLight => CurrentMode == AppThemeMode.LiquidGlass;
    public static bool IsLiquidGlassDark => CurrentMode == AppThemeMode.LiquidGlassDark;

    public static Color BgWindow { get; private set; } = Color.FromArgb(10, 15, 28);
    public static Color BgSidebar { get; private set; } = Color.FromArgb(13, 21, 38);
    public static Color BgHeader { get; private set; } = Color.FromArgb(13, 21, 38);
    public static Color BgCard { get; private set; } = Color.FromArgb(18, 28, 48);
    public static Color BgCardHover { get; private set; } = Color.FromArgb(26, 39, 64);
    public static Color BgAltRow { get; private set; } = Color.FromArgb(15, 24, 42);
    public static Color BgInput { get; private set; } = Color.FromArgb(12, 19, 34);
    public static Color BgButton { get; private set; } = Color.FromArgb(28, 43, 72);
    public static Color BgButtonHover { get; private set; } = Color.FromArgb(39, 59, 96);
    public static Color BorderSubtle { get; private set; } = Color.FromArgb(34, 48, 74);
    public static Color BorderAccent { get; private set; } = Color.FromArgb(56, 189, 248);

    public static Color TextPrimary { get; private set; } = Color.FromArgb(241, 245, 249);
    public static Color TextSecondary { get; private set; } = Color.FromArgb(148, 163, 184);
    public static Color TextMuted { get; private set; } = Color.FromArgb(100, 116, 139);

    public static Color AccentCyan { get; private set; } = Color.FromArgb(56, 189, 248);
    public static Color AccentEmerald { get; private set; } = Color.FromArgb(45, 212, 191);
    public static Color AccentPurple { get; private set; } = Color.FromArgb(167, 139, 250);
    public static Color AccentAmber { get; private set; } = Color.FromArgb(251, 191, 36);
    public static Color AccentRose { get; private set; } = Color.FromArgb(248, 113, 113);

    public static Color AccentPrimaryBg { get; private set; } = Color.FromArgb(14, 116, 144);
    public static Color AccentPrimaryHover { get; private set; } = Color.FromArgb(21, 94, 117);
    public static Color AccentSuccessBg { get; private set; } = Color.FromArgb(15, 118, 110);
    public static Color AccentDangerBg { get; private set; } = Color.FromArgb(185, 28, 28);

    private static Icon? _cachedIcon;
    private static Image? _cachedLogo;

    public static void ApplyTheme(AppThemeMode mode)
    {
        CurrentMode = mode;
        IsLiquidGlass = mode is AppThemeMode.LiquidGlass or AppThemeMode.LiquidGlassDark;

        if (mode == AppThemeMode.LiquidGlass)
        {
            // iPhone iOS 26 Bright Frosted Liquid Glass
            IsLightMode = true;
            BgWindow = Color.FromArgb(224, 238, 252);      // Airy glacier sky backdrop
            BgSidebar = Color.FromArgb(236, 245, 255);     // Frosted crystal sidebar
            BgHeader = Color.FromArgb(240, 248, 255);      // Luminous glass header
            BgCard = Color.FromArgb(247, 251, 255);        // Translucent frosted card
            BgCardHover = Color.FromArgb(216, 235, 254);   // Refractive azure hover pill
            BgAltRow = Color.FromArgb(238, 246, 255);
            BgInput = Color.FromArgb(252, 254, 255);
            BgButton = Color.FromArgb(232, 243, 255);      // Frosted crystal button pill
            BgButtonHover = Color.FromArgb(210, 232, 255);
            BorderSubtle = Color.FromArgb(174, 208, 242);  // Crystalline ice rim
            BorderAccent = Color.FromArgb(14, 165, 233);

            TextPrimary = Color.FromArgb(12, 24, 44);      // Deep ink slate (high legibility)
            TextSecondary = Color.FromArgb(56, 78, 108);
            TextMuted = Color.FromArgb(94, 114, 142);

            AccentCyan = Color.FromArgb(2, 132, 199);      // Apple Liquid Azure
            AccentEmerald = Color.FromArgb(5, 150, 105);
            AccentPurple = Color.FromArgb(124, 58, 237);
            AccentAmber = Color.FromArgb(217, 119, 6);
            AccentRose = Color.FromArgb(225, 29, 72);

            AccentPrimaryBg = Color.FromArgb(3, 105, 161);
            AccentPrimaryHover = Color.FromArgb(7, 89, 133);
            AccentSuccessBg = Color.FromArgb(4, 120, 87);
            AccentDangerBg = Color.FromArgb(225, 29, 72);
            return;
        }

        if (mode == AppThemeMode.LiquidGlassDark)
        {
            // iPhone Midnight Obsidian Liquid Glass
            IsLightMode = false;
            BgWindow = Color.FromArgb(9, 15, 32);          // Deep aurora sapphire canvas
            BgSidebar = Color.FromArgb(15, 25, 49);
            BgHeader = Color.FromArgb(15, 26, 52);
            BgCard = Color.FromArgb(20, 35, 65);
            BgCardHover = Color.FromArgb(32, 56, 98);
            BgAltRow = Color.FromArgb(16, 29, 55);
            BgInput = Color.FromArgb(14, 24, 46);
            BgButton = Color.FromArgb(27, 49, 90);
            BgButtonHover = Color.FromArgb(39, 70, 126);
            BorderSubtle = Color.FromArgb(72, 126, 186);   // Luminous crystal edge
            BorderAccent = Color.FromArgb(103, 232, 249);

            TextPrimary = Color.FromArgb(244, 249, 255);
            TextSecondary = Color.FromArgb(168, 194, 226);
            TextMuted = Color.FromArgb(122, 148, 180);

            AccentCyan = Color.FromArgb(56, 189, 248);
            AccentEmerald = Color.FromArgb(52, 211, 153);
            AccentPurple = Color.FromArgb(192, 132, 252);
            AccentAmber = Color.FromArgb(251, 191, 36);
            AccentRose = Color.FromArgb(251, 113, 133);

            AccentPrimaryBg = Color.FromArgb(3, 105, 161);
            AccentPrimaryHover = Color.FromArgb(7, 89, 133);
            AccentSuccessBg = Color.FromArgb(15, 118, 110);
            AccentDangerBg = Color.FromArgb(190, 18, 60);
            return;
        }

        bool light = mode switch
        {
            AppThemeMode.Light => true,
            AppThemeMode.SystemAuto => SettingsService.IsWindowsLightAppTheme(),
            _ => false
        };

        IsLightMode = light;
        if (light)
        {
            BgWindow = Color.FromArgb(241, 245, 249);      // #F1F5F9
            BgSidebar = Color.FromArgb(255, 255, 255);     // #FFFFFF
            BgHeader = Color.FromArgb(255, 255, 255);      // #FFFFFF
            BgCard = Color.FromArgb(255, 255, 255);        // #FFFFFF
            BgCardHover = Color.FromArgb(226, 232, 240);   // #E2E8F0
            BgAltRow = Color.FromArgb(248, 250, 252);      // #F8FAFC
            BgInput = Color.FromArgb(248, 250, 252);       // #F8FAFC
            BgButton = Color.FromArgb(238, 242, 247);      // #EEF2F7 crisp light button
            BgButtonHover = Color.FromArgb(222, 230, 240); // #DEE6F0
            BorderSubtle = Color.FromArgb(203, 213, 225);  // #CBD5E1
            BorderAccent = Color.FromArgb(2, 132, 199);    // #0284C7

            TextPrimary = Color.FromArgb(15, 23, 42);      // #0F172A
            TextSecondary = Color.FromArgb(71, 85, 105);   // #475569
            TextMuted = Color.FromArgb(100, 116, 139);     // #64748B

            AccentCyan = Color.FromArgb(2, 132, 199);      // #0284C7
            AccentEmerald = Color.FromArgb(5, 150, 105);   // #059669
            AccentPurple = Color.FromArgb(124, 58, 237);   // #7C3AED
            AccentAmber = Color.FromArgb(217, 119, 6);     // #D97706
            AccentRose = Color.FromArgb(220, 38, 38);      // #DC2626

            AccentPrimaryBg = Color.FromArgb(3, 105, 161); // Bright crisp blue in Light mode
            AccentPrimaryHover = Color.FromArgb(7, 89, 133);
            AccentSuccessBg = Color.FromArgb(4, 120, 87);
            AccentDangerBg = Color.FromArgb(220, 38, 38);
        }
        else
        {
            BgWindow = Color.FromArgb(10, 15, 28);
            BgSidebar = Color.FromArgb(13, 21, 38);
            BgHeader = Color.FromArgb(13, 21, 38);
            BgCard = Color.FromArgb(18, 28, 48);
            BgCardHover = Color.FromArgb(26, 39, 64);
            BgAltRow = Color.FromArgb(15, 24, 42);
            BgInput = Color.FromArgb(12, 19, 34);
            BgButton = Color.FromArgb(28, 43, 72);
            BgButtonHover = Color.FromArgb(39, 59, 96);
            BorderSubtle = Color.FromArgb(34, 48, 74);
            BorderAccent = Color.FromArgb(56, 189, 248);

            TextPrimary = Color.FromArgb(241, 245, 249);
            TextSecondary = Color.FromArgb(148, 163, 184);
            TextMuted = Color.FromArgb(100, 116, 139);

            AccentCyan = Color.FromArgb(56, 189, 248);
            AccentEmerald = Color.FromArgb(45, 212, 191);
            AccentPurple = Color.FromArgb(167, 139, 250);
            AccentAmber = Color.FromArgb(251, 191, 36);
            AccentRose = Color.FromArgb(248, 113, 113);

            AccentPrimaryBg = Color.FromArgb(14, 116, 144);
            AccentPrimaryHover = Color.FromArgb(21, 94, 117);
            AccentSuccessBg = Color.FromArgb(15, 118, 110);
            AccentDangerBg = Color.FromArgb(185, 28, 28);
        }
    }

    public static Icon LoadAppIcon()
    {
        if (_cachedIcon != null) return _cachedIcon;
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SysPulseMonitor.Resources.app.ico");
            if (stream != null)
            {
                _cachedIcon = new Icon(stream);
                return _cachedIcon;
            }
        }
        catch { }
        return SystemIcons.Application;
    }

    public static Image? LoadLogoImage()
    {
        if (_cachedLogo != null) return _cachedLogo;
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SysPulseMonitor.Resources.logo.png");
            if (stream != null)
            {
                using var temp = Image.FromStream(stream);
                _cachedLogo = new Bitmap(temp);
                return _cachedLogo;
            }
        }
        catch { }
        return null;
    }

    public static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        if (bounds.Width <= 1 || bounds.Height <= 1 || radius <= 0)
        {
            if (bounds.Width > 0 && bounds.Height > 0)
                path.AddRectangle(bounds);
            return path;
        }
        int d = Math.Clamp(radius * 2, 1, Math.Min(bounds.Width, bounds.Height));
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void DrawNavIcon(Graphics g, int iconIndex, Rectangle r, Color color)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(color, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var brush = new SolidBrush(color);

        int x = r.X, y = r.Y, w = r.Width, h = r.Height;
        switch (iconIndex)
        {
            case 0: // Overview
                g.DrawRectangle(pen, x + 1, y + 1, 5, 5);
                g.DrawRectangle(pen, x + 9, y + 1, 5, 5);
                g.DrawRectangle(pen, x + 1, y + 9, 5, 5);
                g.DrawRectangle(pen, x + 9, y + 9, 5, 5);
                break;
            case 1: // CPU
                g.DrawRectangle(pen, x + 3, y + 3, w - 6, h - 6);
                g.DrawRectangle(pen, x + 6, y + 6, w - 12, h - 12);
                g.DrawLine(pen, x + 5, y, x + 5, y + 3);
                g.DrawLine(pen, x + 10, y, x + 10, y + 3);
                g.DrawLine(pen, x + 5, y + h - 3, x + 5, y + h);
                g.DrawLine(pen, x + 10, y + h - 3, x + 10, y + h);
                g.DrawLine(pen, x, y + 5, x + 3, y + 5);
                g.DrawLine(pen, x, y + 10, x + 3, y + 10);
                g.DrawLine(pen, x + w - 3, y + 5, x + w, y + 5);
                g.DrawLine(pen, x + w - 3, y + 10, x + w, y + 10);
                break;
            case 2: // Mainboard & RAM
                g.DrawRectangle(pen, x + 1, y + 4, w - 2, h - 8);
                g.DrawLine(pen, x + 5, y + 7, x + 5, y + h - 7);
                g.DrawLine(pen, x + 8, y + 7, x + 8, y + h - 7);
                g.DrawLine(pen, x + 11, y + 7, x + 11, y + h - 7);
                g.DrawLine(pen, x + 4, y + h - 4, x + 4, y + h - 1);
                g.DrawLine(pen, x + 11, y + h - 4, x + 11, y + h - 1);
                break;
            case 3: // GPU & Storage
                g.DrawRectangle(pen, x + 1, y + 2, w - 2, h - 4);
                g.DrawLine(pen, x + 1, y + h - 6, x + w - 1, y + h - 6);
                g.FillEllipse(brush, x + w - 5, y + h - 4, 2.5f, 2.5f);
                break;
            case 4: // Battery & Wear
                g.DrawRectangle(pen, x + 1, y + 4, w - 4, h - 8);
                g.FillRectangle(brush, x + w - 3, y + 6, 2, h - 12);
                g.FillRectangle(brush, x + 3, y + 6, 5, h - 12);
                break;
            case 5: // All Sensors
                g.DrawLines(pen, new[]
                {
                    new PointF(x + 1, y + h * 0.55f),
                    new PointF(x + w * 0.30f, y + h * 0.55f),
                    new PointF(x + w * 0.45f, y + 2),
                    new PointF(x + w * 0.62f, y + h - 2),
                    new PointF(x + w * 0.76f, y + h * 0.50f),
                    new PointF(x + w - 1, y + h * 0.50f)
                });
                break;
            case 6: // PC & Laptop Diagnostics (Shield + Check)
                g.DrawPolygon(pen, new[]
                {
                    new PointF(x + w / 2f, y + 1),
                    new PointF(x + w - 2, y + 4),
                    new PointF(x + w - 2, y + h * 0.58f),
                    new PointF(x + w / 2f, y + h - 1),
                    new PointF(x + 2, y + h * 0.58f),
                    new PointF(x + 2, y + 4)
                });
                g.DrawLines(pen, new[]
                {
                    new PointF(x + 5, y + h * 0.52f),
                    new PointF(x + w * 0.45f, y + h * 0.68f),
                    new PointF(x + w - 4.5f, y + h * 0.36f)
                });
                break;
            case 7: // App Manager / Software Installer (Package + Down Arrow)
                g.DrawRectangle(pen, x + 2, y + 2, w - 4, h - 4);
                g.DrawLine(pen, x + w / 2f, y + 4.5f, x + w / 2f, y + h - 5);
                g.DrawLines(pen, new[]
                {
                    new PointF(x + 5, y + h - 7.5f),
                    new PointF(x + w / 2f, y + h - 4.5f),
                    new PointF(x + w - 5, y + h - 7.5f)
                });
                break;
            case 8: // Lunar Calendar & Reminders
                g.DrawRectangle(pen, x + 1, y + 3, w - 2, h - 4);
                g.DrawLine(pen, x + 1, y + 7, x + w - 1, y + 7);
                g.DrawLine(pen, x + 5, y + 1, x + 5, y + 4);
                g.DrawLine(pen, x + w - 5, y + 1, x + w - 5, y + 4);
                g.FillEllipse(brush, x + w / 2f - 2f, y + 9.5f, 4f, 4f);
                break;
            case 9: // Settings
                g.DrawLine(pen, x + 1, y + 4, x + w - 1, y + 4);
                g.FillEllipse(brush, x + 4, y + 2, 4, 4);
                g.DrawLine(pen, x + 1, y + 8, x + w - 1, y + 8);
                g.FillEllipse(brush, x + 9, y + 6, 4, 4);
                g.DrawLine(pen, x + 1, y + 12, x + w - 1, y + 12);
                g.FillEllipse(brush, x + 5, y + 10, 4, 4);
                break;
        }
    }

    public static void StyleDataGridView(DataGridView dgv)
    {
        dgv.BackgroundColor = BgCard;
        dgv.BorderStyle = BorderStyle.None;
        dgv.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        dgv.GridColor = BorderSubtle;
        dgv.EnableHeadersVisualStyles = false;
        dgv.AllowUserToAddRows = false;
        dgv.AllowUserToDeleteRows = false;
        dgv.AllowUserToResizeRows = false;
        dgv.ReadOnly = true;
        dgv.RowHeadersVisible = false;
        dgv.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        dgv.MultiSelect = false;
        dgv.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        dgv.RowTemplate.Height = 29;

        dgv.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        dgv.ColumnHeadersHeight = 32;
        dgv.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = BgSidebar,
            ForeColor = TextSecondary,
            Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
            Padding = new Padding(10, 0, 10, 0),
            Alignment = DataGridViewContentAlignment.MiddleLeft
        };

        dgv.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = BgCard,
            ForeColor = TextPrimary,
            SelectionBackColor = BgCardHover,
            SelectionForeColor = TextPrimary,
            Font = new Font("Segoe UI", 9f, FontStyle.Regular),
            Padding = new Padding(10, 0, 10, 0)
        };

        dgv.AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = BgAltRow,
            ForeColor = TextPrimary,
            SelectionBackColor = BgCardHover,
            SelectionForeColor = TextPrimary,
            Font = new Font("Segoe UI", 9f, FontStyle.Regular),
            Padding = new Padding(10, 0, 10, 0)
        };

        typeof(DataGridView).InvokeMember(
            "DoubleBuffered",
            BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.SetProperty,
            null,
            dgv,
            new object[] { true });
    }

    private static readonly Dictionary<(Size Size, AppThemeMode Mode), Bitmap> BackdropCache = new();
    private static readonly Queue<(Size Size, AppThemeMode Mode)> BackdropOrder = new();
    private const int MaxBackdropCache = 4;
    internal static int BackdropBuildCount { get; private set; }

    internal static Color ResolveOpaqueSurface(Control? control)
    {
        for (var current = control; current != null; current = current.Parent)
            if (current.BackColor.A == 255) return current.BackColor;
        return BgWindow;
    }
    private static readonly Font FontNavRegular = new("Segoe UI", 9.2f, FontStyle.Regular);
    private static readonly Font FontNavBold = new("Segoe UI", 9.2f, FontStyle.Bold);

    /// <summary>
    /// Ultra-fast in-place DataGridView color update (zero Font/CellStyle allocations, zero reflection).
    /// </summary>
    public static void RefreshDataGridViewColors(DataGridView dgv)
    {
        dgv.BackgroundColor = BgCard;
        dgv.GridColor = BorderSubtle;

        dgv.EnableHeadersVisualStyles = false;
        var hdr = dgv.ColumnHeadersDefaultCellStyle;
        hdr.BackColor = BgSidebar;
        hdr.ForeColor = TextSecondary;
        hdr.SelectionBackColor = BgSidebar;
        hdr.SelectionForeColor = TextSecondary;
        dgv.RowHeadersDefaultCellStyle.BackColor = BgSidebar;
        dgv.RowHeadersDefaultCellStyle.ForeColor = TextSecondary;
        dgv.RowHeadersDefaultCellStyle.SelectionBackColor = BgCardHover;
        dgv.RowHeadersDefaultCellStyle.SelectionForeColor = TextPrimary;

        var cell = dgv.DefaultCellStyle;
        cell.BackColor = BgCard;
        cell.ForeColor = TextPrimary;
        cell.SelectionBackColor = BgCardHover;
        cell.SelectionForeColor = TextPrimary;

        static void ClearColors(DataGridViewCellStyle style)
        {
            style.BackColor=Color.Empty; style.ForeColor=Color.Empty;
            style.SelectionBackColor=Color.Empty; style.SelectionForeColor=Color.Empty;
        }
        // WinForms resolves row/cell styles above grid defaults; clear inherited theme snapshots.
        var normal=dgv.RowsDefaultCellStyle;
        normal.BackColor=BgCard; normal.ForeColor=TextPrimary;
        normal.SelectionBackColor=BgCardHover; normal.SelectionForeColor=TextPrimary;
        ClearColors(dgv.RowTemplate.DefaultCellStyle);
        foreach(DataGridViewColumn col in dgv.Columns)
            if(col.HasDefaultCellStyle)ClearColors(col.DefaultCellStyle);
        foreach(DataGridViewRow row in dgv.Rows)
        {
            if(row.HasDefaultCellStyle)ClearColors(row.DefaultCellStyle);
            foreach(DataGridViewCell c in row.Cells)if(c.HasStyle)ClearColors(c.Style);
        }
        var alt = dgv.AlternatingRowsDefaultCellStyle;
        alt.BackColor = BgAltRow;
        alt.ForeColor = TextPrimary;
        alt.SelectionBackColor = BgCardHover;
        alt.SelectionForeColor = TextPrimary;
    }

    public static void StyleNeutralButton(Button btn, bool accentText = false)
    {
        btn.FlatStyle = FlatStyle.Flat;
        btn.Tag = accentText ? "btn-preset" : "btn-neutral";
        btn.BackColor = BgButton;
        btn.ForeColor = accentText ? AccentCyan : TextPrimary;
        btn.FlatAppearance.BorderSize = 1;
        btn.FlatAppearance.BorderColor = BorderSubtle;
        btn.FlatAppearance.MouseOverBackColor = BgButtonHover;
        btn.FlatAppearance.MouseDownBackColor = BgCardHover;
    }

    public static void StylePrimaryButton(Button btn)
    {
        btn.FlatStyle = FlatStyle.Flat;
        btn.Tag = "btn-primary";
        btn.BackColor = AccentPrimaryBg;
        btn.ForeColor = Color.White;
        btn.FlatAppearance.BorderSize = 0;
        btn.FlatAppearance.BorderColor = AccentCyan;
        btn.FlatAppearance.MouseOverBackColor = AccentPrimaryHover;
        btn.FlatAppearance.MouseDownBackColor = ControlPaint.Dark(AccentPrimaryBg);
    }

    public static void StyleDangerButton(Button btn)
    {
        btn.FlatStyle = FlatStyle.Flat;
        btn.Tag = "btn-danger";
        btn.BackColor = AccentDangerBg;
        btn.ForeColor = Color.White;
        btn.FlatAppearance.BorderSize = 0;
        btn.FlatAppearance.BorderColor = AccentRose;
        btn.FlatAppearance.MouseOverBackColor = ControlPaint.Dark(AccentDangerBg);
        btn.FlatAppearance.MouseDownBackColor = AccentDangerBg;
    }

    // One owner-draw handler across all native dropdowns, including settings and
    // editable model lists. The native keyboard, editable text and UIA stay intact.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ComboBox,object> StyledCombos=new();
    internal static void StyleComboBox(ComboBox combo)
    {
        combo.BackColor=BgInput;
        combo.ForeColor=TextPrimary;
        if(combo.FlatStyle!=FlatStyle.Flat)combo.FlatStyle=FlatStyle.Flat;
        if(!StyledCombos.TryGetValue(combo,out _))
        {
            StyledCombos.Add(combo,new object());
            combo.DrawMode=DrawMode.OwnerDrawFixed;
            combo.DrawItem+=(_,e)=>
            {
                bool selected=(e.State&DrawItemState.Selected)!=0&&(e.State&DrawItemState.ComboBoxEdit)==0;
                using var brush=new SolidBrush(selected?BgCardHover:BgInput);
                e.Graphics.FillRectangle(brush,e.Bounds);
                string value=(e.Index>=0&&e.Index<combo.Items.Count?combo.GetItemText(combo.Items[e.Index]):combo.Text)??"";
                var textBounds=Rectangle.Inflate(e.Bounds,-2,0);
                TextRenderer.DrawText(e.Graphics,value,combo.Font,textBounds,combo.Enabled?TextPrimary:TextMuted,
                    TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis);
                if(selected&&(e.State&DrawItemState.Focus)!=0)e.DrawFocusRectangle();
            };
        }
    }

    /// <summary>
    /// Recursively re-applies current ThemePalette colors in place without destroying controls.
    /// Pass invalidate=false when wrapped inside Win32Api.BeginRedrawFreeze / EndRedrawFreeze.
    /// </summary>
    public static void RefreshControlTree(Control root, bool invalidate = false)
    {
        if (root is DataGridView dgv)
        {
            RefreshDataGridViewColors(dgv);
            if (invalidate) dgv.Invalidate();
            return;
        }

        if (root is MetricCardControl or SparklineChart or BatteryGaugeControl or CalendarGridControl)
        {
            root.BackColor = BgCard;
        }
        else if (root is TextBox tb)
        {
            tb.BackColor = BgInput;
            tb.ForeColor = (tb.Tag is string ttag && ttag == "log") ? TextSecondary : TextPrimary;
        }
        else if (root is ComboBox cb)
        {
            StyleComboBox(cb);
        }
        else if (root is NumericUpDown nud)
        {
            nud.BackColor = BgInput;
            nud.ForeColor = TextPrimary;
        }
        else if (root is CheckBox chk)
        {
            chk.ForeColor = TextPrimary;
        }
        else if (root is Panel or Form)
        {
            if (root.Tag is string tag)
            {
                if (tag == "card") root.BackColor = BgCard;
                else if (tag == "altrow") root.BackColor = BgAltRow;
                else if (tag == "header") root.BackColor = BgHeader;
                else if (tag == "sidebar" || tag == "statusbar") root.BackColor = BgSidebar;
                else if (tag == "window") root.BackColor = BgWindow;
                else if (tag == "user-bubble") root.BackColor = AccentPrimaryBg;
            }
            else if (root is Panel && root.BackColor.A == 255)
                root.BackColor = ResolveOpaqueSurface(root.Parent);
            root.ForeColor = TextPrimary;
        }
        else if (root is Button btn)
        {
            string? btag = btn.Tag as string;
            if (btag == "btn-primary")
            {
                btn.BackColor = AccentPrimaryBg;
                btn.ForeColor = Color.White;
                btn.FlatAppearance.BorderColor = AccentCyan;
                btn.FlatAppearance.MouseOverBackColor = AccentPrimaryHover;
                btn.FlatAppearance.MouseDownBackColor = ControlPaint.Dark(AccentPrimaryBg);
            }
            else if (btag == "btn-danger")
            {
                btn.BackColor = AccentDangerBg;
                btn.ForeColor = Color.White;
                btn.FlatAppearance.BorderColor = AccentRose;
                btn.FlatAppearance.MouseOverBackColor = ControlPaint.Dark(AccentDangerBg);
                btn.FlatAppearance.MouseDownBackColor = AccentDangerBg;
            }
            else if (btag == "btn-preset")
            {
                btn.BackColor = BgButton;
                btn.ForeColor = AccentCyan;
                btn.FlatAppearance.BorderColor = BorderSubtle;
                btn.FlatAppearance.MouseOverBackColor = BgButtonHover;
                btn.FlatAppearance.MouseDownBackColor = BgCardHover;
            }
            else if (btag == "btn-neutral")
            {
                btn.BackColor = BgButton;
                btn.ForeColor = TextPrimary;
                btn.FlatAppearance.BorderColor = BorderSubtle;
                btn.FlatAppearance.MouseOverBackColor = BgButtonHover;
                btn.FlatAppearance.MouseDownBackColor = BgCardHover;
            }
            else if (btag == "btn-surface")
            {
                btn.BackColor = BgCard;
                btn.ForeColor = TextPrimary;
                btn.FlatAppearance.BorderColor = BorderSubtle;
                btn.FlatAppearance.MouseOverBackColor = BgButtonHover;
                btn.FlatAppearance.MouseDownBackColor = BgCardHover;
            }
        }
        else if (root is Label lbl)
        {
            lbl.UseMnemonic = false;
            string? ltag = lbl.Tag as string;
            if (ltag == "on-accent") lbl.ForeColor = Color.White;
            else if (ltag == "accent") lbl.ForeColor = AccentCyan;
            else if (ltag == "primary") lbl.ForeColor = TextPrimary;
            else if (ltag == "secondary") lbl.ForeColor = TextSecondary;
            else if (ltag == "muted") lbl.ForeColor = TextMuted;
            else if (ltag == "amber") lbl.ForeColor = AccentAmber;
            else if (ltag == "emerald") lbl.ForeColor = AccentEmerald;
            else if (ltag == "rose") lbl.ForeColor = AccentRose;
            else if (ltag == "badge-box") lbl.BackColor = BgButton;
            else if (ltag == null) lbl.ForeColor = TextPrimary;
        }

        if (invalidate) root.Invalidate();
        foreach (Control child in root.Controls)
            RefreshControlTree(child, invalidate);
    }

    public static void EnableDoubleBuffering(Control control)
    {
        try
        {
            typeof(Control).InvokeMember(
                "DoubleBuffered",
                BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.SetProperty,
                null,
                control,
                new object[] { true });
        }
        catch { }
    }

    /// <summary>
    /// Paints an iPhone iOS 26-inspired iridescent ambient light mesh behind Liquid Glass cards.
    /// Uses a cached Format32bppPArgb Bitmap keyed by (size, theme) so repaints blit in &lt;0.5ms.
    /// </summary>
    public static void DrawLiquidBackdrop(Graphics g, Rectangle bounds)
    {
        if (bounds.Width <= 4 || bounds.Height <= 4) return;
        if (!IsLiquidGlass)
        {
            using var solid = new SolidBrush(BgWindow);
            g.FillRectangle(solid, bounds);
            return;
        }

        var neededSize = new Size(bounds.Width, bounds.Height);
        var key = (neededSize, CurrentMode);
        if (!BackdropCache.TryGetValue(key, out var cached))
        {
            while (BackdropCache.Count >= MaxBackdropCache && BackdropOrder.TryDequeue(out var evict))
                if (BackdropCache.Remove(evict, out var old)) old.Dispose();
            BackdropBuildCount++;
            var bmp = new Bitmap(bounds.Width, bounds.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var bg = Graphics.FromImage(bmp))
            {
                bg.SmoothingMode = SmoothingMode.AntiAlias;
                var full = new Rectangle(0, 0, bounds.Width, bounds.Height);
                Color cTop = IsLiquidGlassLight ? Color.FromArgb(214, 234, 255) : Color.FromArgb(7, 13, 30);
                Color cBot = IsLiquidGlassLight ? Color.FromArgb(236, 230, 255) : Color.FromArgb(14, 22, 48);
                using (var baseGrad = new LinearGradientBrush(full, cTop, cBot, 35f))
                {
                    bg.FillRectangle(baseGrad, full);
                }

                // 3 soft luminous bokeh orbs for authentic Liquid Glass light refraction
                DrawBokehOrb(bg,
                    new RectangleF(-bounds.Width * 0.12f, -bounds.Height * 0.18f, bounds.Width * 0.65f, bounds.Height * 0.72f),
                    IsLiquidGlassLight ? Color.FromArgb(115, 147, 215, 255) : Color.FromArgb(65, 14, 165, 233));

                DrawBokehOrb(bg,
                    new RectangleF(bounds.Width * 0.48f, -bounds.Height * 0.10f, bounds.Width * 0.62f, bounds.Height * 0.66f),
                    IsLiquidGlassLight ? Color.FromArgb(95, 196, 181, 253) : Color.FromArgb(55, 139, 92, 246));

                DrawBokehOrb(bg,
                    new RectangleF(bounds.Width * 0.18f, bounds.Height * 0.48f, bounds.Width * 0.68f, bounds.Height * 0.64f),
                    IsLiquidGlassLight ? Color.FromArgb(92, 165, 243, 252) : Color.FromArgb(50, 20, 184, 166));
            }
            cached = bmp;
            BackdropCache[key] = cached;
            BackdropOrder.Enqueue(key);
        }

        g.DrawImageUnscaled(cached, bounds.X, bounds.Y);
    }

    internal static Font GetNavFont(bool active) => active ? FontNavBold : FontNavRegular;

    private static void DrawBokehOrb(Graphics g, RectangleF rect, Color centerColor)
    {
        if (rect.Width < 16 || rect.Height < 16) return;
        using var path = new GraphicsPath();
        path.AddEllipse(rect);
        using var pgb = new PathGradientBrush(path)
        {
            CenterColor = centerColor,
            SurroundColors = new[] { Color.FromArgb(0, centerColor) }
        };
        g.FillPath(pgb, path);
    }

    /// <summary>
    /// Draws a frosted Liquid Glass card with top convex specular reflection & dual refractive rim
    /// when Liquid Glass theme is active, or a crisp rounded card in standard Dark/Light modes.
    /// </summary>
    public static void DrawGlassCard(Graphics g, Rectangle rect, int radius = 14, Color? accentTint = null)
    {
        if (rect.Width <= 4 || rect.Height <= 4) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        if (!IsLiquidGlass)
        {
            using var stdPath = CreateRoundedRect(rect, Math.Min(radius, 12));
            using var stdBg = new SolidBrush(BgCard);
            using var stdBorder = new Pen(BorderSubtle, 1f);
            g.FillPath(stdBg, stdPath);
            g.DrawPath(stdBorder, stdPath);
            return;
        }

        // 1. Subtle soft glass drop shadow
        var shadowRect = new Rectangle(rect.X + 1, rect.Y + 2, rect.Width - 1, rect.Height - 1);
        using (var sp = CreateRoundedRect(shadowRect, radius))
        using (var sb = new SolidBrush(IsLiquidGlassLight ? Color.FromArgb(26, 30, 64, 120) : Color.FromArgb(75, 0, 0, 0)))
        {
            g.FillPath(sb, sp);
        }

        var cardRect = new Rectangle(rect.X, rect.Y, rect.Width - 1, rect.Height - 2);
        using var path = CreateRoundedRect(cardRect, radius);

        // 2. Frosted translucent glass vertical fill
        Color fillTop = IsLiquidGlassLight
            ? Color.FromArgb(228, 255, 255, 255)
            : Color.FromArgb(196, 30, 52, 92);
        Color fillBot = IsLiquidGlassLight
            ? Color.FromArgb(194, 236, 246, 255)
            : Color.FromArgb(172, 16, 28, 54);
        using (var fillBrush = new LinearGradientBrush(cardRect, fillTop, fillBot, 90f))
        {
            g.FillPath(fillBrush, path);
        }

        // 3. Convex iOS 26 specular liquid reflection along top 36% of the surface
        using var oldClip = g.Clip;
        g.SetClip(path, CombineMode.Intersect);
        int sheenH = Math.Max(14, (int)(cardRect.Height * 0.36f));
        var sheenRect = new Rectangle(cardRect.X, cardRect.Y, cardRect.Width, sheenH);
        using (var sheenBrush = new LinearGradientBrush(
            sheenRect,
            IsLiquidGlassLight ? Color.FromArgb(145, 255, 255, 255) : Color.FromArgb(56, 186, 230, 253),
            Color.FromArgb(0, 255, 255, 255),
            90f))
        {
            g.FillRectangle(sheenBrush, sheenRect);
        }

        // Optional subtle accent refraction tint along top rim
        if (accentTint.HasValue)
        {
            using var accentRim = new Pen(Color.FromArgb(IsLiquidGlassLight ? 75 : 95, accentTint.Value), 1.6f);
            g.DrawLine(accentRim, cardRect.X + radius, cardRect.Y + 1, cardRect.Right - radius, cardRect.Y + 1);
        }
        g.Clip = oldClip;

        // 4. Dual refractive glass border (bright crystalline top-left rim -> cooler bottom-right edge)
        Color rimTop = IsLiquidGlassLight
            ? Color.FromArgb(245, 255, 255, 255)
            : Color.FromArgb(165, 186, 230, 253);
        Color rimBot = IsLiquidGlassLight
            ? Color.FromArgb(155, 147, 197, 253)
            : Color.FromArgb(65, 56, 189, 248);
        using (var rimBrush = new LinearGradientBrush(cardRect, rimTop, rimBot, 125f))
        using (var rimPen = new Pen(rimBrush, 1.35f))
        {
            g.DrawPath(rimPen, path);
        }
    }

    /// <summary>
    /// Renders an authentic iPhone Liquid Glass translucent pill surface for floating overlays,
    /// Taskbar dock bars, popups, and Pulse HUD panels.
    /// </summary>
    public static void DrawGlassOverlaySurface(Graphics g, Rectangle bounds, int radius, bool lightGlass, Color? accentBorder = null)
    {
        if (bounds.Width <= 4 || bounds.Height <= 4) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var r = new Rectangle(bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
        using var path = CreateRoundedRect(r, radius);

        Color topCol = lightGlass ? Color.FromArgb(238, 250, 254, 255) : Color.FromArgb(228, 18, 34, 62);
        Color botCol = lightGlass ? Color.FromArgb(222, 224, 240, 255) : Color.FromArgb(220, 10, 18, 38);
        using (var bg = new LinearGradientBrush(r, topCol, botCol, 90f))
            g.FillPath(bg, path);

        // Specular top highlight
        using var oldClip = g.Clip;
        g.SetClip(path, CombineMode.Intersect);
        int sheenH = Math.Max(10, r.Height / 2);
        var sheenRect = new Rectangle(r.X, r.Y, r.Width, sheenH);
        using (var sheen = new LinearGradientBrush(
            sheenRect,
            lightGlass ? Color.FromArgb(145, 255, 255, 255) : Color.FromArgb(52, 186, 230, 253),
            Color.FromArgb(0, 255, 255, 255),
            90f))
        {
            g.FillRectangle(sheen, sheenRect);
        }
        g.Clip = oldClip;

        Color rimStart = lightGlass ? Color.FromArgb(250, 255, 255, 255) : Color.FromArgb(180, 125, 211, 252);
        Color rimEnd = accentBorder ?? (lightGlass ? Color.FromArgb(175, 56, 189, 248) : Color.FromArgb(85, 56, 189, 248));
        using var rimGrad = new LinearGradientBrush(r, rimStart, rimEnd, 130f);
        using var rimPen = new Pen(rimGrad, 1.4f);
        g.DrawPath(rimPen, path);
    }

    public static void ApplyCardSurfacePaint(Panel panel, int radius = 14)
    {
        EnableDoubleBuffering(panel);
        panel.Resize += (_, _) => panel.Invalidate();
        panel.Paint += (_, e) =>
        {
            if (panel.Width < 4 || panel.Height < 4) return;
            Color parentBg = ResolveOpaqueSurface(panel.Parent);
            using var parentBrush = new SolidBrush(parentBg);
            e.Graphics.FillRectangle(parentBrush, e.ClipRectangle);
            DrawGlassCard(e.Graphics, new Rectangle(0, 0, panel.Width, panel.Height), radius);
        };
    }

    public static void ApplyBackdropPaint(Control control)
    {
        EnableDoubleBuffering(control);
        control.Resize += (_, _) => control.Invalidate();
        control.Paint += (_, e) => DrawLiquidBackdrop(e.Graphics, control.ClientRectangle);
    }
}

internal sealed class NavItemControl : Control
{
    public int IconIndex { get; set; }
    public bool IsActive { get; set; }
    private bool _hovered;

    public NavItemControl()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Size = new Size(196, 38);
        Cursor = Cursors.Hand;
        Margin = new Padding(0, 0, 0, 4);
    }

    protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(ThemePalette.ResolveOpaqueSurface(Parent));

        if (IsActive || _hovered)
        {
            int radius = 6;
            var bgRect = new Rectangle(1, 1, Width - 3, Height - 3);
            using var path = ThemePalette.CreateRoundedRect(bgRect, radius);

            if (ThemePalette.IsLiquidGlass)
            {
                Color topC = IsActive
                    ? (ThemePalette.IsLiquidGlassLight ? Color.FromArgb(242, 255, 255, 255) : Color.FromArgb(185, 38, 72, 128))
                    : (ThemePalette.IsLiquidGlassLight ? Color.FromArgb(150, 255, 255, 255) : Color.FromArgb(90, 32, 56, 98));
                Color botC = IsActive
                    ? (ThemePalette.IsLiquidGlassLight ? Color.FromArgb(215, 212, 236, 255) : Color.FromArgb(145, 20, 42, 82))
                    : (ThemePalette.IsLiquidGlassLight ? Color.FromArgb(100, 224, 240, 255) : Color.FromArgb(60, 20, 36, 68));
                using (var grad = new LinearGradientBrush(bgRect, topC, botC, 90f))
                    g.FillPath(grad, path);

                Color rimC = IsActive
                    ? (ThemePalette.IsLiquidGlassLight ? Color.FromArgb(210, 56, 189, 248) : Color.FromArgb(175, 103, 232, 249))
                    : (ThemePalette.IsLiquidGlassLight ? Color.FromArgb(190, 255, 255, 255) : Color.FromArgb(85, 148, 163, 184));
                using (var rim = new Pen(rimC, IsActive ? 1.25f : 1f))
                    g.DrawPath(rim, path);
            }
            else
            {
                Color hoverBg = ThemePalette.IsLightMode ? Color.FromArgb(241, 245, 249) : Color.FromArgb(20, 31, 52);
                using var bgBrush = new SolidBrush(IsActive ? ThemePalette.BgCardHover : hoverBg);
                g.FillPath(bgBrush, path);
            }
        }

        if (IsActive)
        {
            using var pillBrush = new SolidBrush(ThemePalette.AccentCyan);
            using var pillPath = ThemePalette.CreateRoundedRect(new Rectangle(4, 9, 3, Height - 18), 2);
            g.FillPath(pillBrush, pillPath);
        }

        Color fg = IsActive ? ThemePalette.TextPrimary : (_hovered ? ThemePalette.TextPrimary : ThemePalette.TextSecondary);
        Color iconCol = IsActive ? ThemePalette.AccentCyan : fg;

        ThemePalette.DrawNavIcon(g, IconIndex, new Rectangle(14, (Height - 16) / 2, 16, 16), iconCol);

        using var textBrush = new SolidBrush(fg);
        using var sf = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString(Text, ThemePalette.GetNavFont(IsActive), textBrush, new RectangleF(40, 0, Width - 46, Height), sf);
    }
}
