using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Sputnik;

// MainWindow exposes only this narrow surface to workspace screens.
public partial class MainWindow : IWorkspaceHost
{
    string IWorkspaceHost.DataDirectory => data;
    WorkspaceStore IWorkspaceHost.Files => Files;
    HttpClient IWorkspaceHost.Http => http;
    Window IWorkspaceHost.Owner => this;
    Dispatcher IWorkspaceHost.Dispatcher => Dispatcher;
    void IWorkspaceHost.HideWindow() => Hide();
    void IWorkspaceHost.OpenSection(string id) => OpenSection(id);
    T IWorkspaceHost.Screen<T>() => screens.Get<T>();
    void IWorkspaceHost.UpdateWorkspace(Action<JsonObject> update, bool refreshPet) => UpdateWorkspace(update, refreshPet);
    void IWorkspaceHost.ShowError(Exception error) => ShowError(error);
    DockPanel IWorkspaceHost.Page(string title, UIElement? action, double titleSize) => Page(title, action, titleSize);
    StackPanel IWorkspaceHost.PageFields(string title, UIElement? action, double titleSize) => PageFields(title, action, titleSize);
    StackPanel IWorkspaceHost.Editor(string title) => Editor(title);
    Button IWorkspaceHost.Button(string label, Action action, bool primary) => Button(label, action, primary);
    Button IWorkspaceHost.AsyncButton(string label, Func<Task> action, bool primary) => AsyncButton(label, action, primary);

    private WorkspaceScreens CreateScreens()
    {
        var chat = new ChatScreen(this);
        var registry = new WorkspaceScreens(chat, "chat");
        registry.Register(chat, "chat");
        registry.Register(new ModelScreen(this), "model");
        registry.Register(new LegacyScreen(ShowMotions), "motion");
        registry.Register(new LegacyScreen(ShowPets), "pets");
        registry.Register(new LegacyScreen(ShowFavorites), "favorites");
        registry.Register(new LegacyScreen(ShowAppearance), "theme");
        registry.Register(new LegacyScreen(ShowManage), "manage");
        registry.Register(new LegacyScreen(ShowSharing), "sharing");
        registry.Register(new LegacyScreen(ShowReminders), "reminders");
        registry.Register(new LegacyScreen(ShowTools), "tools");
        registry.Register(new LegacyScreen(ShowNotesList), "note-list");
        registry.Register(new LegacyScreen(ShowPersonalDates), "dates");
        registry.Register(new LegacyScreen(ShowPersonalCalendar), "calendar");
        registry.Register(new LegacyScreen(ShowNotificationSettings), "notifications");
        registry.Register(new LegacyScreen(ShowCommands), "commands");
        registry.Register(new LegacyScreen(ShowFocus), "focus");
        registry.Register(new LegacyScreen(ShowProfiles), "profiles");
        registry.Register(new LegacyScreen(ShowSync), "sync");
        registry.Register(new LegacyScreen(ShowModules), "modules");
        return registry;
    }
}
