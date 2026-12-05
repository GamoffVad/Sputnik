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
    void IWorkspaceHost.BeginEditor() => editing = true;
    string IWorkspaceHost.CurrentSection => section;
    bool IWorkspaceHost.IsEditing => editing;
    object? IWorkspaceHost.PanelContent => PanelHost.Content;
    bool IWorkspaceHost.IsWindowVisible => IsVisible;
    string? IWorkspaceHost.Choose(string filter) => Choose(filter);
    void IWorkspaceHost.InvalidateFrame() => Frame.InvalidateVisual();
    void IWorkspaceHost.OpenSection(string id) => OpenSection(id);
    T IWorkspaceHost.Screen<T>() => screens.Get<T>();
    void IWorkspaceHost.UpdateWorkspace(Action<JsonObject> update, bool refreshPet) => UpdateWorkspace(update, refreshPet);
    void IWorkspaceHost.ShowError(Exception error) => ShowError(error);
    DockPanel IWorkspaceHost.Page(string title, UIElement? action, double titleSize) => Page(title, action, titleSize);
    StackPanel IWorkspaceHost.PageFields(string title, UIElement? action, double titleSize) => PageFields(title, action, titleSize);
    StackPanel IWorkspaceHost.Editor(string title) => Editor(title);
    Button IWorkspaceHost.Button(string label, Action action, bool primary) => Button(label, action, primary);
    Button IWorkspaceHost.AsyncButton(string label, Func<Task> action, bool primary) => AsyncButton(label, action, primary);
    Button IWorkspaceHost.AsyncIconButton(string label, string geometry, Func<Task> action, bool primary) => AsyncIconButton(label, geometry, action, primary);

    private WorkspaceScreens CreateScreens()
    {
        var chat = new ChatScreen(this);
        var registry = new WorkspaceScreens(chat, "chat");
        registry.Register(chat, "chat");
        registry.Register(new ModelScreen(this), "model");
        registry.Register(new RemindersScreen(this), "reminders");
        registry.Register(new ToolsScreen(this), "tools", "dates", "calendar", "notifications");
        registry.Register(new ProductivityScreen(this), "commands", "focus", "profiles");
        registry.Register(new ModulesScreen(this), "sync", "modules");
        registry.Register(new NotesListScreen(this), "note-list");
        registry.Register(new SharingScreen(this), "sharing");
        registry.Register(new GuideScreen(this), "guide");
        registry.Register(new ManageScreen(this), "manage");
        registry.Register(new DataFilesScreen(this));
        registry.Register(new MotionsScreen(this), "motion");
        registry.Register(new PetsScreen(this), "pets");
        registry.Register(new FavoritesScreen(this), "favorites");
        registry.Register(new AppearanceScreen(this), "theme");
        return registry;
    }
}
