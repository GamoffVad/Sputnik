using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static Sputnik.WorkspaceControls;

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

    private JsonObject WorkspaceData() => Files.LoadWorkspace();

    private void UpdateWorkspace(Action<JsonObject> update, bool refreshPet = false)
    {
        Files.UpdateWorkspace(update);
        if (refreshPet) Desktop?.RefreshPet();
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
