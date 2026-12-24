using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace Sputnik;

internal sealed class NotePaperMargin : Control
{
    internal const double HoleRadius = 4.25;
    internal IEnumerable<Point> HoleCenters()
    {
        for (double y = 20; y + HoleRadius + 10 <= ActualHeight; y += 48)
            yield return new Point(ActualWidth / 2, y);
    }

    internal NotePaperMargin()
    {
        Width = 24;
        IsHitTestVisible = Focusable = false;
        this.UseTheme(BackgroundProperty, "Surface");
        this.UseTheme(BorderBrushProperty, "Accent");
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == BackgroundProperty || e.Property == BorderBrushProperty)
            InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        // A pressed-in paper rim catches light on its lower edge. The inner
        // shadow is strongest at the top, with a little of the paper hue below.
        var rim = new LinearGradientBrush(Color.FromArgb(95, 0, 0, 0), Color.FromArgb(210, 255, 255, 255),
            new Point(.36, 0), new Point(.64, 1));
        rim.GradientStops.Add(new GradientStop(Color.FromArgb(48, 0, 0, 0), .35));
        rim.GradientStops.Add(new GradientStop(Color.FromArgb(92, 255, 255, 255), .67));
        var inside = new RadialGradientBrush
        {
            Center = new Point(.56, .72), GradientOrigin = new Point(.56, .72),
            RadiusX = .61, RadiusY = .72,
            GradientStops =
            {
                new GradientStop(Color.FromArgb(142, 0, 0, 0), 0),
                new GradientStop(Color.FromArgb(150, 0, 0, 0), .55),
                new GradientStop(Color.FromArgb(219, 0, 0, 0), 1)
            }
        };
        rim.Freeze();
        inside.Freeze();
        // Blend the whole recess with the paper, keeping the margin rule independent.
        drawing.PushOpacity(.45);
        foreach (var center in HoleCenters())
        {
            drawing.DrawEllipse(rim, null, center, HoleRadius + 1, HoleRadius + 1);
            drawing.DrawEllipse(Background, null, center, HoleRadius, HoleRadius);
            drawing.DrawEllipse(inside, null, center, HoleRadius, HoleRadius);
        }
        drawing.Pop();
        drawing.PushOpacity(.55);
        drawing.DrawRectangle(BorderBrush, null, new Rect(ActualWidth - .5, 0, .5, ActualHeight));
        drawing.Pop();
    }
}

// A decoration beneath the editor: it never enters note content or exports.
internal sealed class NoteRuling(RichTextBox editor) : FrameworkElement
{
    internal const double LineSpacing = 21;
    internal static readonly DependencyProperty InkProperty = DependencyProperty.Register(
        nameof(Ink), typeof(Brush), typeof(NoteRuling), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush Ink { get => (Brush)GetValue(InkProperty); set => SetValue(InkProperty, value); }
    internal double ScrollOffset { get; set; }
    internal double Step { get; set; } = LineSpacing;

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        if (ActualWidth <= 28 || Step <= 0) return;
        var pen = new Pen(Ink, .5);
        drawing.PushOpacity(.15);
        double first = editor.Padding.Top - ScrollOffset;
        if (first < 0) first -= Math.Floor(first / Step) * Step;
        for (double y = first; y < ActualHeight; y += Step)
            drawing.DrawLine(pen, new Point(editor.Padding.Left, y), new Point(ActualWidth - editor.Padding.Right, y));
        drawing.Pop();
    }
}

internal sealed class RuledImageMargin(double step) : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        double height = values[0] is double requested && !double.IsNaN(requested)
            ? requested : values[1] is double actual ? actual : 0;
        double rows = Math.Ceiling(Math.Round(height, 6) / step);
        return new Thickness(0, 0, 0, Math.Max(0, rows * step - height));
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
