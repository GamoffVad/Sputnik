using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using static Sputnik.WorkspaceControls;

namespace Sputnik;

internal static class WorkspaceUi
{
    internal const string SendIcon = "M8 13V3 M3.5 7.5L8 3L12.5 7.5";
    internal const string ExpandIcon = "M9 1H15V7 M15 1L8 8 M6 3H2V14H13V10";

    internal static Button IconButton(string label, string geometry, bool primary = false)
    {
        var icon = new Path
        {
            Data = Geometry.Parse(geometry), Width = 14, Height = 14, Stretch = Stretch.Uniform,
            StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            RenderTransformOrigin = new Point(.5, .5), RenderTransform = new ScaleTransform()
        };
        var button = new Button { Content = icon, Width = 28, Height = 28, Padding = new Thickness(4), ToolTip = label };
        if (primary) button.SetResourceReference(FrameworkElement.StyleProperty, "SputnikPrimaryButton");
        icon.SetBinding(Shape.StrokeProperty, new Binding(nameof(Control.Foreground)) { Source = button });
        AutomationProperties.SetName(button, label);
        button.MouseEnter += (_, _) => Scale(1.08);
        button.MouseLeave += (_, _) => Scale(1);
        button.PreviewMouseLeftButtonDown += (_, _) => Scale(.9);
        button.PreviewMouseLeftButtonUp += (_, _) => Scale(button.IsMouseOver ? 1.08 : 1);
        button.PreviewKeyDown += (_, e) => { if (e.Key is Key.Space or Key.Enter) Scale(.9); };
        button.PreviewKeyUp += (_, e) => { if (e.Key is Key.Space or Key.Enter) Scale(1); };
        button.IsEnabledChanged += (_, _) => Scale(1);
        return button;

        void Scale(double value)
        {
            var transform = (ScaleTransform)icon.RenderTransform;
            var animation = SystemParameters.ClientAreaAnimation ? new DoubleAnimation(value, TimeSpan.FromMilliseconds(100))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } } : null;
            transform.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
            transform.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
            if (animation is null) transform.ScaleX = transform.ScaleY = value;
        }
    }

    internal static Button CloseButton(string label)
    {
        var close = IconButton(label, "M4 4 L12 12 M12 4 L4 12");
        close.SetResourceReference(FrameworkElement.StyleProperty, "SputnikCloseButton");
        close.ClearValue(FrameworkElement.WidthProperty);
        close.ClearValue(FrameworkElement.HeightProperty);
        close.ClearValue(Control.PaddingProperty);
        var glyph = (Path)close.Content;
        glyph.Width = glyph.Height = 12;
        return close;
    }

    // Keep the full accessible name, even when the visible caption is shorter.
    internal static Button WithCaption(Button button, string caption)
    {
        var icon = (FrameworkElement)button.Content;
        button.Content = null;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        icon.Margin = new Thickness(0, 0, 6, 0);
        icon.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(icon);
        row.Children.Add(new TextBlock { Text = caption, VerticalAlignment = VerticalAlignment.Center });
        button.Content = row;
        button.Width = double.NaN;
        button.Padding = new Thickness(9, 0, 9, 0);
        return button;
    }

    // Keep hints legible in both light and dark pet themes.
    internal static void SoftenPlaceholder(FrameworkElement hint, double extraLeft = 2)
    {
        hint.Margin = new Thickness(hint.Margin.Left + extraLeft, hint.Margin.Top, hint.Margin.Right, hint.Margin.Bottom);
        hint.Opacity = 1;
    }

    internal static TextBox MessageText(string text)
    {
        var field = new TextBox
        {
            Text = text, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(0),
            MinHeight = 0, FontSize = 14, VerticalContentAlignment = VerticalAlignment.Top,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        field.UseTheme(Control.ForegroundProperty, "Ink");
        return field;
    }

    internal static void Reveal(FrameworkElement element)
    {
        element.BeginAnimation(UIElement.OpacityProperty, null);
        element.Opacity = 1;
        var slide = new TranslateTransform();
        element.RenderTransform = slide;
        if (!SystemParameters.ClientAreaAnimation) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        element.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
        slide.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(4, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
    }

    internal static void SetWaiting(TextBlock label, bool waiting)
    {
        label.BeginAnimation(UIElement.OpacityProperty, null);
        label.Opacity = 1;
        if (!waiting || !SystemParameters.ClientAreaAnimation) return;
        label.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(.55, 1, TimeSpan.FromMilliseconds(650))
        {
            AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        });
    }
}
