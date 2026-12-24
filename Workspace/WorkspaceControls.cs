using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Sputnik;

// Stateless control and JSON helpers shared by every workspace screen.
internal static class WorkspaceControls
{
    internal static App? Desktop => Application.Current as App;

    internal static JsonArray Items(JsonObject data, string key)
    {
        if (data[key] is JsonArray existing) return existing;
        var created = new JsonArray();
        data[key] = created;
        return created;
    }

    internal static string Value(JsonNode? node, string key, string fallback = "") => node?[key]?.ToString() ?? fallback;

    internal static TextBlock Text(string content, string role = "Ink", double size = 14)
    {
        var text = new TextBlock { Text = content, FontSize = size, TextWrapping = TextWrapping.Wrap };
        text.UseTheme(TextBlock.ForegroundProperty, role);
        return text;
    }

    internal static TextBlock Status(double size = 12)
    {
        var text = Text("", "Muted", size);
        text.SetResourceReference(FrameworkElement.StyleProperty, "SputnikStatus");
        return text;
    }

    internal static TextBox Input(string label, string content = "", int max = 1800)
    {
        var input = new TextBox { Text = content, MaxLength = max };
        AutomationProperties.SetName(input, label);
        return input;
    }

    internal static StackPanel Labeled(string label, FrameworkElement input)
    {
        var text = Text(label, "Muted", 12);
        text.FontWeight = FontWeights.SemiBold;
        text.Margin = new Thickness(0, 0, 0, 3);
        AutomationProperties.SetLabeledBy(input, text);
        var field = new StackPanel { Margin = new Thickness(0, 0, 0, 5) };
        field.Children.Add(text);
        field.Children.Add(input);
        return field;
    }

    internal static void Field(Panel panel, string label, FrameworkElement input) =>
        panel.Children.Add(Labeled(label, input));

    internal static void EmptyHint(Panel panel, string glyph, string title, string detail)
    {
        var row = new DockPanel { Margin = new Thickness(0, 10, 0, 6) };
        var icon = DesktopControls.Glyph(glyph);
        icon.Width = icon.Height = 18;
        var badge = new Border { Child = icon, Width = 34, Height = 34, VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 10, 0) };
        badge.UseTheme(Border.BackgroundProperty, "Selected");
        row.Children.Add(badge);
        var labels = new StackPanel();
        var heading = Text(title, size: 13);
        heading.FontWeight = FontWeights.SemiBold;
        heading.Margin = new Thickness(0, 0, 0, 2);
        labels.Children.Add(heading);
        labels.Children.Add(Text(detail, "Muted", 12));
        row.Children.Add(labels);
        panel.Children.Add(row);
    }

    internal static void Row(Panel panel, params FrameworkElement[] fields)
    {
        var row = new Grid();
        foreach (var field in fields)
        {
            int column = row.ColumnDefinitions.Count;
            row.ColumnDefinitions.Add(new ColumnDefinition());
            if (column < fields.Length - 1) field.Margin = new Thickness(0, 0, 8, field.Margin.Bottom);
            Grid.SetColumn(field, column);
            row.Children.Add(field);
        }
        panel.Children.Add(row);
    }

    internal static WrapPanel Actions(params UIElement[] actions)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 4, 0, 2) };
        foreach (var action in actions)
        {
            if (action is FrameworkElement element) element.Margin = new Thickness(0, 0, 6, 4);
            row.Children.Add(action);
        }
        return row;
    }

    internal static void Entry(Panel panel, string title, string detail, params UIElement[] actions)
    {
        var text = Text(title, size: 13);
        text.FontWeight = FontWeights.SemiBold;
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        labels.Children.Add(text);
        if (detail.Length > 0) labels.Children.Add(Text(detail, "Muted", 12));
        var row = new DockPanel();
        var buttons = Actions(actions);
        buttons.Margin = new Thickness(8, 0, -6, 0);
        foreach (FrameworkElement button in buttons.Children) button.Margin = new Thickness(0, 0, 6, 0);
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        row.Children.Add(labels);
        var entry = new Border { Child = row, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 4),
            CornerRadius = new CornerRadius(8) };
        entry.UseTheme(Border.BackgroundProperty, "Field");
        panel.Children.Add(entry);
    }
}
