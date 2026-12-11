using System.Windows;
using System.Windows.Controls;
using VirtuaSwitcher.Models;
using Panel = System.Windows.Controls.Panel;
using Size = System.Windows.Size;

namespace VirtuaSwitcher.Views;

/// <summary>
/// Items panel that draws monitors where they sit on the desktop, scaled to fit and centred.
/// Each child's DataContext is a <see cref="MonitorInfo"/>.
/// </summary>
public class MonitorLayoutPanel : Panel
{
    /// <summary>Space kept clear around the layout.</summary>
    public double Inset { get; set; } = 20;

    /// <summary>Gap between neighbouring tiles, taken out of each tile.</summary>
    public double Gap { get; set; } = 8;

    protected override Size MeasureOverride(Size availableSize)
    {
        var tiles = Layout(availableSize);
        foreach (UIElement child in InternalChildren)
        {
            var rect = tiles.TryGetValue(child, out var r) ? r : Rect.Empty;
            child.Measure(rect.IsEmpty ? new Size(0, 0) : rect.Size);
        }
        return new Size(
            double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width,
            double.IsInfinity(availableSize.Height) ? 0 : availableSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var tiles = Layout(finalSize);
        foreach (UIElement child in InternalChildren)
            child.Arrange(tiles.TryGetValue(child, out var r) ? r : new Rect(0, 0, 0, 0));
        return finalSize;
    }

    private Dictionary<UIElement, Rect> Layout(Size size)
    {
        var result = new Dictionary<UIElement, Rect>();
        var items = InternalChildren.Cast<UIElement>()
            .Select(c => (child: c, m: (c as FrameworkElement)?.DataContext as MonitorInfo))
            .Where(t => t.m is { Width: > 0, Height: > 0 })
            .ToList();
        if (items.Count == 0 || double.IsInfinity(size.Width) || double.IsInfinity(size.Height)) return result;

        double minX = items.Min(t => t.m!.X), minY = items.Min(t => t.m!.Y);
        double maxX = items.Max(t => t.m!.X + t.m!.Width), maxY = items.Max(t => t.m!.Y + t.m!.Height);
        double totalW = maxX - minX, totalH = maxY - minY;

        double scale = Math.Min((size.Width - Inset * 2) / totalW, (size.Height - Inset * 2) / totalH);
        if (scale <= 0) return result;

        double offX = (size.Width - totalW * scale) / 2;
        double offY = (size.Height - totalH * scale) / 2;
        double half = Gap / 2;

        foreach (var (child, m) in items)
        {
            double x = offX + (m!.X - minX) * scale + half;
            double y = offY + (m.Y - minY) * scale + half;
            double w = Math.Max(0, m.Width * scale - Gap);
            double h = Math.Max(0, m.Height * scale - Gap);
            result[child] = new Rect(Math.Round(x), Math.Round(y), Math.Round(w), Math.Round(h));
        }
        return result;
    }
}
