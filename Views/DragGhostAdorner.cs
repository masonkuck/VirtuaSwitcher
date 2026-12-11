using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace VirtuaSwitcher.Views;

/// <summary>
/// A lifted snapshot of a list row that follows the pointer while it is dragged.
/// Drawn in the list's adorner layer, so it never takes part in hit testing or layout.
/// </summary>
internal sealed class DragGhostAdorner : Adorner
{
    private readonly Border _ghost;
    private double _left;
    private double _top;

    public DragGhostAdorner(UIElement list, FrameworkElement row) : base(list)
    {
        IsHitTestVisible = false;

        // Snapshot the row before it is faded as the placeholder.
        var dpi = VisualTreeHelper.GetDpi(row);
        int width = Math.Max(1, (int)Math.Ceiling(row.ActualWidth * dpi.DpiScaleX));
        int height = Math.Max(1, (int)Math.Ceiling(row.ActualHeight * dpi.DpiScaleY));
        var bitmap = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        // Draw through a VisualBrush: rendering the row directly would place it at its offset
        // in the list, outside the bitmap, for every row but the first.
        var snapshot = new DrawingVisual();
        using (var dc = snapshot.RenderOpen())
            dc.DrawRectangle(new VisualBrush(row), null, new Rect(0, 0, row.ActualWidth, row.ActualHeight));
        bitmap.Render(snapshot);
        bitmap.Freeze();

        _ghost = new Border
        {
            Width = row.ActualWidth,
            Height = row.ActualHeight,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Opacity = 0.95,
            Child = new System.Windows.Controls.Image { Source = bitmap, Stretch = Stretch.None },
            Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 4, Direction = 270, Opacity = 0.22 },
            RenderTransformOrigin = new System.Windows.Point(0.5, 0.5),
            RenderTransform = new ScaleTransform(1.02, 1.02)
        };
        // Theme colours, so the lifted row matches the list in light and dark.
        _ghost.SetResourceReference(Border.BackgroundProperty, "SelectedBrush");
        _ghost.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
        AddVisualChild(_ghost);
    }

    /// <summary>Moves the ghost's top-left corner, in the list's coordinates.</summary>
    public void MoveTo(double left, double top)
    {
        _left = left;
        _top = top;
        (Parent as AdornerLayer)?.Update(AdornedElement);
    }

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) => _ghost;

    protected override System.Windows.Size MeasureOverride(System.Windows.Size constraint)
    {
        _ghost.Measure(constraint);
        return _ghost.DesiredSize;
    }

    protected override System.Windows.Size ArrangeOverride(System.Windows.Size finalSize)
    {
        _ghost.Arrange(new Rect(_ghost.DesiredSize));
        return finalSize;
    }

    public override GeneralTransform GetDesiredTransform(GeneralTransform transform)
    {
        var group = new GeneralTransformGroup();
        group.Children.Add(base.GetDesiredTransform(transform));
        group.Children.Add(new TranslateTransform(_left, _top));
        return group;
    }
}
