using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using static Sputnik.WorkspaceControls;

namespace Sputnik;

internal sealed partial class ToolsScreen
{
    // Icon geometry (16x16 grid) and colour per tool id; the colour tints the badge behind the icon.
    private static readonly Dictionary<string, (string Icon, string Color)> ToolLooks = new()
    {
        ["note-list"] = ("M3 2H10L13 5V14H3Z M10 2V5H13 M5 8H11 M5 11H9", "#F6CC67"),
        ["dates"] = ("M2 7H14V14H2Z M1 5H15V7H1Z M8 5V14 M8 5C6 5 5 2 7 2C8 2 8 4 8 5 M8 5C10 5 11 2 9 2C8 2 8 4 8 5", "#F19ABD"),
        ["calendar"] = ("M2 3H14V14H2Z M2 6H14 M5 1V4 M11 1V4", "#8DC9EB"),
        ["notifications"] = ("M13 9A6 6 0 1 1 7 3A5 5 0 0 0 13 9Z", "#C7A8EC"),
        ["commands"] = ("M2 3H14V13H2Z M4.5 6L7 8.5 4.5 11 M8.5 11H11.5", "#A9CF85"),
        ["focus"] = ("M8 2A6 6 0 1 0 8 14A6 6 0 1 0 8 2 M8 5A3 3 0 1 0 8 11A3 3 0 1 0 8 5 M8 7.5V8.5", "#F4A58A"),
        ["profiles"] = ("M6 7A2.5 2.5 0 1 0 6 2A2.5 2.5 0 1 0 6 7 M1.5 14C1.5 10.5 3.5 9 6 9S10.5 10.5 10.5 14 M11 3.2A2.5 2.5 0 0 1 11 7.8 M12 9.2C13.8 9.8 14.5 11.5 14.5 14", "#8DC9EB"),
        ["sync"] = ("M13 8A5 5 0 0 0 4 5 M3 2V5H6 M3 8A5 5 0 0 0 12 11 M13 14V11H10", "#A9CF85"),
        ["modules"] = ("M4.5 12A3 3 0 0 1 4 6A4 4 0 0 1 11.5 5A3.5 3.5 0 0 1 12 12Z", "#F6CC67"),
    };

    // "Tools" as a 3-column grid of tiles: a coloured badge with the icon, the name, the description as a tooltip.
    private void ShowToolTiles()
    {
        var page = PageFields("Инструменты", titleSize: 20);
        var grid = new UniformGrid { Columns = 3, Margin = new Thickness(-3, 0, -3, 0) };
        grid.SizeChanged += (_, e) =>
        {
            // Leave room for the full Russian names at the narrowest size.
            if (e.NewSize.Width < 324) grid.Columns = 2;
            else if (e.NewSize.Width > 340) grid.Columns = 3;
        };
        foreach (var tool in ToolPages)
        {
            var (icon, tint) = ToolLooks.TryGetValue(tool.Id, out var look) ? look : ("M3 3H13V13H3Z", "#A8B7EF");
            var color = (Color)ColorConverter.ConvertFromString(tint);
            var surface = ((SolidColorBrush)Application.Current.Resources["ThemeSurface"]).Color;
            var glyph = new Path
            {
                Data = Geometry.Parse(icon), Width = 18, Height = 18, Stretch = Stretch.Uniform, StrokeThickness = 1.5,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                Stroke = new SolidColorBrush(ThemePalette.Readable(color, surface)),
            };
            var badge = new Border
            {
                Width = 32, Height = 32, CornerRadius = new CornerRadius(9), Child = glyph,
                Background = new SolidColorBrush(Color.FromArgb(0x28, color.R, color.G, color.B)),
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 5),
            };
            glyph.HorizontalAlignment = HorizontalAlignment.Center;
            glyph.VerticalAlignment = VerticalAlignment.Center;
            var label = Text(tool.Title, size: 12);
            label.FontWeight = FontWeights.SemiBold;
            label.TextAlignment = TextAlignment.Center;
            label.TextWrapping = TextWrapping.Wrap;
            var content = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(badge);
            content.Children.Add(label);
            var tile = new Button { Content = content, Margin = new Thickness(3), MinHeight = 84, Padding = new Thickness(3, 5, 3, 5),
                ToolTip = tool.Detail, BorderThickness = new Thickness(1) };
            tile.UseTheme(Control.BackgroundProperty, "Field");
            AutomationProperties.SetName(tile, tool.Title);
            AutomationProperties.SetHelpText(tile, tool.Detail);
            string id = tool.Id;
            tile.Click += (_, _) => NavigateTool(id);
            grid.Children.Add(tile);
        }
        page.Children.Add(grid);
    }
}
