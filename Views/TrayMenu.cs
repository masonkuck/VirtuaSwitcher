using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VirtuaSwitcher.Views;

/// <summary>Colours for the tray menu, read from the active WPF palette.</summary>
internal sealed record TrayPalette(Color Menu, Color Border, Color Hover, Color Text, Color Muted, Color Accent)
{
    public static TrayPalette FromResources()
    {
        static Color Get(string key, Color fallback) =>
            System.Windows.Application.Current?.TryFindResource(key) is System.Windows.Media.SolidColorBrush b
                ? Color.FromArgb(b.Color.A, b.Color.R, b.Color.G, b.Color.B)
                : fallback;

        return new TrayPalette(
            Menu:   Get("MenuBrush",       Color.White),
            Border: Get("MenuBorderBrush", Color.FromArgb(0xDF, 0xE2, 0xE7)),
            Hover:  Get("MenuHoverBrush",  Color.FromArgb(0xF0, 0xF3, 0xFA)),
            Text:   Get("TextBrush",       Color.FromArgb(0x16, 0x18, 0x1D)),
            Muted:  Get("MutedBrush",      Color.FromArgb(0x5A, 0x61, 0x70)),
            Accent: Get("AccentBrush",     Color.FromArgb(0x2F, 0x5B, 0xEA)));
    }
}

/// <summary>
/// Draws the tray menu's frame in the app's palette: flat background, 1 px border and separators,
/// no gradients. The rows (<see cref="TrayMenuItem"/>) and header paint themselves.
/// </summary>
internal sealed class ThemedToolStripRenderer(TrayPalette palette) : ToolStripRenderer
{
    public TrayPalette Palette { get; } = palette;

    private static float Scale(ToolStripItem item) => (item.Owner?.DeviceDpi ?? 96) / 96f;

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var brush = new SolidBrush(Palette.Menu);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var pen = new Pen(Palette.Border);
        var r = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        e.Graphics.DrawRectangle(pen, r);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
        // The check column has no separate background.
    }

    /// <summary>The design's tick: M5 12.5 l4.5 4.5 L19 7.5 on a 24 grid, drawn into a square.</summary>
    internal static void DrawTick(Graphics g, Color color, float x, float y, float size)
    {
        float k = size / 24f;
        using var pen = new Pen(color, 2.5f * k) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        var mode = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.DrawLines(pen, [
            new PointF(x + 5 * k, y + 12.5f * k),
            new PointF(x + 9.5f * k, y + 17 * k),
            new PointF(x + 19 * k, y + 7.5f * k)
        ]);
        g.SmoothingMode = mode;
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        float s = Scale(e.Item);
        int y = e.Item.Height / 2;
        using var pen = new Pen(Palette.Border);
        e.Graphics.DrawLine(pen, (int)((TrayMenuItem.Inset + 4) * s), y, e.Item.Width - (int)((TrayMenuItem.Inset + 4) * s), y);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        // No submenus.
    }

    internal static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

/// <summary>
/// A 40 px menu row laid out like the design: 10 px in, a 16 px tick column, 10 px gap, the name,
/// and the shortcut right-aligned. It paints itself, because the stock dropdown layout puts the
/// tick against the edge and can't inset the rounded highlight.
/// </summary>
internal sealed class TrayMenuItem(string text, string? shortcut = null) : ToolStripMenuItem(text)
{
    /// <summary>Horizontal gap between the menu edge and a row's highlight.</summary>
    public const float Inset = 4;

    private float S => (Owner?.DeviceDpi ?? 96) / 96f;

    private Font ShortcutFont => Owner?.Font ?? Font;

    public override Size GetPreferredSize(Size constrainingSize)
    {
        float s = S;
        int textWidth = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPrefix).Width;
        int shortcutWidth = string.IsNullOrEmpty(shortcut)
            ? 0
            : TextRenderer.MeasureText(shortcut, ShortcutFont).Width + (int)(32 * s);
        int width = (int)((Inset * 2 + 10 + 16 + 10 + 10) * s) + textWidth + shortcutWidth;
        return new Size(Math.Max(width, (int)(260 * s)), (int)Math.Round(40 * s));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if ((Owner?.Renderer as ThemedToolStripRenderer)?.Palette is not { } palette)
        {
            base.OnPaint(e);
            return;
        }

        float s = S;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        // Highlight: the active preset always, any row while hovered or keyboard-selected.
        if ((Selected && Enabled) || Checked)
        {
            var bg = new RectangleF(Inset * s, 0, Width - Inset * 2 * s, Height - 1);
            using var path = ThemedToolStripRenderer.RoundedRect(bg, 8 * s);
            using var brush = new SolidBrush(palette.Hover);
            g.FillPath(brush, path);
        }

        float x = (Inset + 10) * s;
        if (Checked)
            ThemedToolStripRenderer.DrawTick(g, palette.Accent, x, (Height - 16 * s) / 2, 16 * s);

        int textX = (int)(x + 26 * s);
        int right = Width - (int)((Inset + 10) * s);
        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

        int shortcutLeft = right;
        if (!string.IsNullOrEmpty(shortcut))
        {
            int w = TextRenderer.MeasureText(shortcut, ShortcutFont).Width;
            shortcutLeft = right - w;
            TextRenderer.DrawText(g, shortcut, ShortcutFont, new Rectangle(shortcutLeft, 0, w, Height), palette.Muted, flags);
        }

        TextRenderer.DrawText(g, Text, Font, new Rectangle(textX, 0, Math.Max(0, shortcutLeft - textX - (int)(16 * s)), Height),
            palette.Text, flags | TextFormatFlags.EndEllipsis);
    }
}

/// <summary>The "VIRTUASWITCHER / Current: …" block at the top. Not clickable.</summary>
internal sealed class TrayHeaderItem : ToolStripLabel
{
    private readonly string _current;
    private readonly TrayPalette _palette;
    private Font? _titleFont;
    private Font? _titleSource;

    public TrayHeaderItem(string current, TrayPalette palette)
    {
        _current = current;
        _palette = palette;
        AutoSize = true;
        // WinForms rescales the item's own font when the menu moves to a screen with another DPI.
        Font = new Font("Segoe UI", 9f);
        AccessibleName = $"VirtuaSwitcher. Current: {current}";
    }

    private float S => (Owner?.DeviceDpi ?? 96) / 96f;

    private Font _lineFont => Font;

    /// <summary>A semibold copy of the item font, remade if WinForms has rescaled that font.</summary>
    private Font TitleFont
    {
        get
        {
            if (_titleFont is null || !ReferenceEquals(_titleSource, Font))
            {
                _titleFont?.Dispose();
                _titleFont = new Font(Font, FontStyle.Bold);
                _titleSource = Font;
            }
            return _titleFont;
        }
    }

    public override Size GetPreferredSize(Size constrainingSize)
    {
        var title = TextRenderer.MeasureText("VIRTUASWITCHER", TitleFont);
        var line = TextRenderer.MeasureText($"Current: {_current}", _lineFont);
        int width = Math.Max(title.Width, line.Width) + (int)((TrayMenuItem.Inset + 10) * 2 * S);
        int height = title.Height + line.Height + (int)(20 * S);
        return new Size(width, height);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        float s = S;
        // Labels are placed further in than menu rows; line the text up with the rows' tick column.
        int rowX = Owner?.Items.OfType<TrayMenuItem>().FirstOrDefault()?.Bounds.X ?? Bounds.X;
        int x = (int)((TrayMenuItem.Inset + 10) * s) + rowX - Bounds.X, y = (int)(8 * s);
        TextRenderer.DrawText(e.Graphics, "VIRTUASWITCHER", TitleFont, new Point(x, y), _palette.Muted, TextFormatFlags.NoPrefix);
        y += TextRenderer.MeasureText("VIRTUASWITCHER", TitleFont).Height + (int)(2 * s);
        TextRenderer.DrawText(e.Graphics, $"Current: {_current}", _lineFont, new Point(x, y), _palette.Muted,
            TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _titleFont?.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal static class TrayMenuWindow
{
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>Rounds the menu's outer corners on Windows 11. Windows 10 ignores it and keeps them square.</summary>
    public static void RoundCorners(IntPtr hwnd)
    {
        int pref = DWMWCP_ROUND;
        _ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
    }
}
