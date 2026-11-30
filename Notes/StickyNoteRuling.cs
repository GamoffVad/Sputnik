using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace Sputnik;

internal sealed class NotePaperMargin : Control
{
    internal NotePaperMargin()
    {
        Width = 14;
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
        const double outerRadius = 3.5;
        var edge = (BorderBrush ?? Brushes.Transparent).CloneCurrentValue();
        edge.Opacity *= .4;
        var outline = new Pen(edge, .75);
        double radius = outerRadius - outline.Thickness / 2;
        for (double y = 20; y + outerRadius + 10 <= ActualHeight; y += 48)
            drawing.DrawEllipse(Background, outline, new Point(ActualWidth / 2, y), radius, radius);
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
