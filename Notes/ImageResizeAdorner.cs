using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Sputnik;

// Outline and a drag handle drawn over the selected note image; dragging the corner resizes it, keeping its proportions.
internal sealed class ImageResizeAdorner : Adorner
{
    private const double GripSize = 14;
    private readonly Image image;
    private readonly Thumb grip;
    private readonly VisualCollection visuals;
    private readonly Brush accent;

    public ImageResizeAdorner(Image image, Action changed, Func<double> maxWidth) : base(image)
    {
        this.image = image;
        accent = image.TryFindResource("ThemeAccent") as Brush ?? Brushes.SteelBlue;
        var square = new FrameworkElementFactory(typeof(Border));
        square.SetValue(Border.BackgroundProperty, accent);
        square.SetValue(Border.BorderBrushProperty, Brushes.White);
        square.SetValue(Border.BorderThicknessProperty, new Thickness(1.5));
        square.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        grip = new Thumb
        {
            Width = GripSize, Height = GripSize, Cursor = Cursors.SizeNWSE, ToolTip = "Потяните, чтобы изменить размер",
            Template = new ControlTemplate(typeof(Thumb)) { VisualTree = square },
        };
        grip.DragDelta += (_, e) =>
        {
            double ratio = image.Source is BitmapSource { PixelWidth: > 0 } source ? (double)source.PixelHeight / source.PixelWidth : 1;
            double width = Compatibility.Clamp(image.Width + e.HorizontalChange, 30, Math.Max(60, maxWidth()));
            image.Width = width;
            image.Height = width * ratio;
            if (image.Parent is BlockUIContainer { Parent: Floater floater }) floater.Width = width;
            if (image.Parent is Grid { Parent: BlockUIContainer { Parent: Floater restored } }) restored.Width = width;
            changed();
            e.Handled = true;
        };
        visuals = new VisualCollection(this) { grip };
    }

    protected override int VisualChildrenCount => visuals.Count;
    protected override Visual GetVisualChild(int index) => visuals[index];

    protected override Size MeasureOverride(Size constraint)
    {
        grip.Measure(new Size(GripSize, GripSize));
        return AdornedElement.RenderSize;
    }

    protected override Size ArrangeOverride(Size size)
    {
        grip.Arrange(new Rect(Math.Max(0, size.Width - GripSize), Math.Max(0, size.Height - GripSize), GripSize, GripSize));
        return size;
    }

    protected override void OnRender(DrawingContext drawing)
    {
        var size = AdornedElement.RenderSize;
        drawing.DrawRectangle(null, new Pen(accent, 1.5), new Rect(.75, .75, Math.Max(0, size.Width - 1.5), Math.Max(0, size.Height - 1.5)));
    }
}
