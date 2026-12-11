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
        bitmap.Render(row);
        bitmap.Freeze();

        _ghost = new Border
        {
            Width = row.ActualWidth,
            Height = row.ActualHeight,
            Background = System.Windows.Media.Brushes.White,
            BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xDA, 0xDC, 0xE0)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Opacity = 0.95,
            Child = new System.Windows.Controls.Image { Source = bitmap, Stretch = Stretch.None },
            Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 4, Direction = 270, Opacity = 0.22 },
            RenderTransformOrigin = new System.Windows.Point(0.5, 0.5),
            RenderTransform = new ScaleTransform(1.02, 1.02)
        };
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
