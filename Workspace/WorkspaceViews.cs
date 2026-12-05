using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Sputnik;

public partial class MainWindow
{
    private bool editing;
    private Action? motionRefresh;
    internal void RefreshPlaybackControls() => motionRefresh?.Invoke();
    internal void SaveShufflePreference(bool enabled) => UpdateWorkspace(current => current["shuffleMotions"] = enabled);
    private StackPanel? chatHistory;
    private ScrollViewer? chatScroll;
    private Action? chatSendState;
    private TextBlock? chatTitle;
    private string? displayedChat;
    private readonly List<(string Role, string Content)> renderedMessages = [];
    private static App? Desktop => Application.Current as App;

    private JsonObject WorkspaceData() => Files.LoadWorkspace();

    private void UpdateWorkspace(Action<JsonObject> update, bool refreshPet = false)
    {
        Files.UpdateWorkspace(update);
        if (refreshPet) Desktop?.RefreshPet();
    }

    private static JsonArray Items(JsonObject data, string key)
    {
        if (data[key] is JsonArray existing) return existing;
        var created = new JsonArray();
        data[key] = created;
        return created;
    }

    private static string Value(JsonNode? node, string key, string fallback = "") => node?[key]?.ToString() ?? fallback;

    private static TextBlock Text(string content, string role = "Ink", double size = 14)
    {
        var text = new TextBlock { Text = content, FontSize = size, TextWrapping = TextWrapping.Wrap };
        text.UseTheme(TextBlock.ForegroundProperty, role);
        return text;
    }

    private static TextBlock Status(double size = 12)
    {
        var text = Text("", "Muted", size);
        text.SetResourceReference(StyleProperty, "SputnikStatus");
        return text;
    }

    private static TextBox Input(string label, string content = "", int max = 1800)
    {
        var input = new TextBox { Text = content, MaxLength = max };
        AutomationProperties.SetName(input, label);
        return input;
    }

    private static StackPanel Labeled(string label, FrameworkElement input)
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

    private static void Field(Panel panel, string label, FrameworkElement input) =>
        panel.Children.Add(Labeled(label, input));

    private static void Row(Panel panel, params FrameworkElement[] fields)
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

    private Button Button(string label, Action action, bool primary = false)
    {
        var button = label == "Назад" ? WorkspaceUi.IconButton(label, "M10 2L4 8L10 14") : new Button { Content = label };
        if (primary) button.SetResourceReference(StyleProperty, "SputnikPrimaryButton");
        button.Click += (_, _) =>
        {
            try { action(); }
            catch (Exception error) { ShowError(error); }
        };
        return button;
    }

    private Button AsyncButton(string label, Func<Task> action, bool primary = false)
    {
        var button = Button(label, () => { }, primary);
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try { await action(); }
            catch (Exception error) { ShowError(error); }
            finally { button.IsEnabled = true; }
        };
        return button;
    }

    // Icon-only variant of AsyncButton: disabled while the action runs.
    private Button AsyncIconButton(string label, string geometry, Func<Task> action, bool primary = false)
    {
        var button = WorkspaceUi.IconButton(label, geometry, primary);
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try { await action(); }
            catch (Exception error) { ShowError(error); }
            finally { button.IsEnabled = true; }
        };
        return button;
    }

    private static WrapPanel Actions(params UIElement[] actions)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 4, 0, 2) };
        foreach (var action in actions)
        {
            if (action is FrameworkElement element) element.Margin = new Thickness(0, 0, 6, 4);
            row.Children.Add(action);
        }
        return row;
    }

    private static void Entry(Panel panel, string title, string detail, params UIElement[] actions)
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

    private DockPanel Page(string title, UIElement? action = null, double titleSize = 22)
    {
        var root = new DockPanel { Margin = new Thickness(10, 7, 10, 8) };
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        if (action is not null)
        {
            if (action is FrameworkElement element)
            {
                element.VerticalAlignment = VerticalAlignment.Center;
                element.Margin = new Thickness(8, 0, 0, 0);
            }
            DockPanel.SetDock(action, Dock.Right);
            header.Children.Add(action);
        }
        var heading = Text(title, "Ink", titleSize);
        heading.FontWeight = FontWeights.SemiBold;
        AutomationProperties.SetName(heading, title);
        header.Children.Add(heading);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        // Each page paints the full content area so layered windows cannot retain
        // pixels from the previous page between otherwise transparent controls.
        var surface = new Border { Child = root, ClipToBounds = true };
        surface.UseTheme(Border.BackgroundProperty, "PageSurface");
        PanelHost.Content = null;
        PanelHost.Content = surface;
        Frame.InvalidateVisual();
        return root;
    }

    private StackPanel PageFields(string title, UIElement? action = null, double titleSize = 22)
    {
        var fields = new StackPanel();
        Page(title, action, titleSize).Children.Add(new ScrollViewer
        {
            Content = fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        });
        return fields;
    }

    private StackPanel Editor(string title)
    {
        editing = true;
        return PageFields(title, Button("Назад", () => OpenSection(section)));
    }

    private bool CloseEditor()
    {
        if (!editing) return false;
        OpenSection(section);
        return true;
    }

    private void ShowError(Exception error) => MessageBox.Show(this, error.Message, "Спутник", MessageBoxButton.OK, MessageBoxImage.Warning);

    private void OpenNativeSection(string value)
    {
        motionRefresh = null;
        editing = false;
        chatHistory = null;
        chatScroll = null;
        chatSendState = null;
        chatTitle = null;
        displayedChat = null;
        renderedMessages.Clear();
        switch (value)
        {
            case "model": ShowModel(); break;
            case "chat": ShowChat(); break;
            case "motion": ShowMotions(); break;
            case "pets": ShowPets(); break;
            case "favorites": ShowFavorites(); break;
            case "theme": ShowAppearance(); break;
            case "manage": ShowManage(); break;
            case "sharing": ShowSharing(); break;
            case "reminders": ShowReminders(); break;
            case "tools": ShowTools(); break;
            case "note-list": ShowNotesList(); break;
            case "dates": ShowPersonalDates(); break;
            case "calendar": ShowPersonalCalendar(); break;
            case "notifications": ShowNotificationSettings(); break;
            case "commands": ShowCommands(); break;
            case "focus": ShowFocus(); break;
            case "profiles": ShowProfiles(); break;
            case "sync": ShowSync(); break;
            case "modules": ShowModules(); break;
            default: ShowChat(); break;
        }
    }
}
