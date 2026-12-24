using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Sputnik;

/// <summary>The sections gathered under the "Настройки" menu entry and shown with a tab strip above them.</summary>
internal static class SettingsTabs
{
    // 24x24 icon grid, same as the menu glyphs.
    internal static readonly (string Id, string Title, string Icon)[] All =
    [
        ("theme", "Вид", "M5 18 L19 4 M11 4 H19 V12 M5 10 V18 H13"),
        ("pets", "Питомцы", "M15.5 7 A3.5 3.5 0 1 1 8.5 7 A3.5 3.5 0 1 1 15.5 7 M5 16 Q5 14 7 14 H17 Q19 14 19 16 Q19 21 12 21 Q5 21 5 16 Z"),
        ("motion", "Движения", "M6 3 L20 12 6 21 Z"),
        ("model", "Модель", "M5 5H19V19H5Z M9 9H15V15H9Z M9 2V5 M15 2V5 M9 19V22 M15 19V22 M2 9H5 M2 15H5 M19 9H22 M19 15H22"),
        ("sharing", "Каналы", "M10 7 H7 A5 5 0 0 0 7 17 H10 M14 7 H17 A5 5 0 0 1 17 17 H14 M8 12 H16"),
        ("manage", "Система", "M4 6H20 M4 12H20 M4 18H20 M9 4V8 M15 10V14 M8 16V20"),
        ("guide", "Справка", "M4 5 Q4 3 6 3 H20 V18 H6 Q4 18 4 20 Q4 22 6 22 H20 M4 5 V20 M8 8 H16 M8 12 H14"),
    ];

    /// <summary>The tab opened by the menu entry: the one used last.</summary>
    internal static string Last { get; set; } = "theme";

    internal static bool Contains(string section) => All.Any(tab => tab.Id == section);
}

public partial class MainWindow
{
    // Rebuilds the strip for the open section; it is hidden for every section that is not a settings tab.
    private void UpdateSettingsTabs(string current)
    {
        if (!SettingsTabs.Contains(current))
        {
            TabHost.Content = null;
            TabHost.Visibility = Visibility.Collapsed;
            return;
        }
        SettingsTabs.Last = current;
        // Reserve only the active label. The six remaining glyphs share the
        // available width, including on 300-DIP panels with display scaling.
        var strip = new Grid { Margin = new Thickness(7, 1, 7, 4), MaxWidth = 520 };
        AutomationProperties.SetName(strip, "Разделы настроек");
        foreach (var (id, title, icon) in SettingsTabs.All)
        {
            bool selected = id == current;
            var glyph = new Path
            {
                Data = Geometry.Parse(icon), Width = 15, Height = 15, Stretch = Stretch.Uniform, StrokeThickness = 1.6,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                VerticalAlignment = VerticalAlignment.Center
            };
            glyph.UseTheme(Shape.StrokeProperty, selected ? "Accent" : "Muted");
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(glyph);
            if (selected)
            {
                var label = new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                label.UseTheme(TextBlock.ForegroundProperty, "Ink");
                content.Children.Add(label);
            }
            var button = new Button { Content = content, Background = Brushes.Transparent, BorderThickness = new Thickness(1),
                BorderBrush = Brushes.Transparent, Padding = new Thickness(selected ? 8 : 2, 0, selected ? 8 : 2, 0),
                ToolTip = title, MinHeight = 28, Margin = new Thickness(1,0,1,0) };
            if (selected) button.UseTheme(Control.BackgroundProperty, "Selected");
            else
            {
                button.MouseEnter += (_, _) => button.UseTheme(Control.BackgroundProperty, "Hover");
                button.MouseLeave += (_, _) => button.Background = Brushes.Transparent;
            }
            AutomationProperties.SetName(button, title);
            AutomationProperties.SetItemStatus(button, selected ? "Текущий раздел" : "");
            string target = id;
            button.Click += (_, _) => { if (target != section) OpenSection(target); };
            int column = strip.ColumnDefinitions.Count;
            strip.ColumnDefinitions.Add(new ColumnDefinition { Width = selected ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(button, column);
            strip.Children.Add(button);
            if (selected)
            {
                var line = new Border { Width = 18, Height = 2, VerticalAlignment = VerticalAlignment.Bottom,
                    CornerRadius = new CornerRadius(1), IsHitTestVisible = false };
                line.UseTheme(Border.BackgroundProperty, "Link");
                Grid.SetColumn(line, column);
                strip.Children.Add(line);
            }
        }
        var tabs = new Border { Child = strip, BorderThickness = new Thickness(0, 0, 0, 1) };
        tabs.UseTheme(Border.BorderBrushProperty, "Stroke");
        tabs.UseTheme(Border.BackgroundProperty, "Header");
        TabHost.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        TabHost.Content = tabs;
        TabHost.Visibility = Visibility.Visible;
    }
}
