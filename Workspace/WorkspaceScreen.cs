using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Sputnik;

/// <summary>One section of the workspace window. A screen owns all of its own view state.</summary>
internal interface IWorkspaceScreen
{
    /// <summary>Builds the section. <paramref name="id"/> is the section id the screen was registered under.</summary>
    void Show(string id);

    /// <summary>Called when another section is opened (or this one is reopened); drops view references.</summary>
    void Hide();
}

/// <summary>The narrow part of the workspace window that screens may use.</summary>
internal interface IWorkspaceHost
{
    string DataDirectory { get; }
    WorkspaceStore Files { get; }
    HttpClient Http { get; }
    Window Owner { get; }
    Dispatcher Dispatcher { get; }
    void HideWindow();
    void BeginEditor();
    string CurrentSection { get; }
    void InvalidateFrame();
    bool IsEditing { get; }
    object? PanelContent { get; }
    bool IsWindowVisible { get; }
    string? Choose(string filter);
    void OpenSection(string id);
    T Screen<T>() where T : class, IWorkspaceScreen;
    void UpdateWorkspace(Action<JsonObject> update, bool refreshPet = false);
    void ShowError(Exception error);
    DockPanel Page(string title, UIElement? action = null, double titleSize = 22);
    StackPanel PageFields(string title, UIElement? action = null, double titleSize = 22);
    StackPanel Editor(string title);
    Button Button(string label, Action action, bool primary = false);
    Button AsyncButton(string label, Func<Task> action, bool primary = false);
    Button AsyncIconButton(string label, string geometry, Func<Task> action, bool primary = false);
}

internal abstract class WorkspaceScreen(IWorkspaceHost host) : IWorkspaceScreen
{
    protected IWorkspaceHost Host { get; } = host;
    protected string DataDirectory => Host.DataDirectory;
    protected string Store => Host.Files.WorkspacePath;
    protected string Pending => Host.Files.PreviewDirectory;
    protected string Pets => Host.Files.PetsDirectory;
    protected string Favicons => Host.Files.FaviconsDirectory;
    protected string? Choose(string filter) => Host.Choose(filter);
    protected Dispatcher Dispatcher => Host.Dispatcher;

    public abstract void Show(string id);
    public virtual void Hide() { }

    protected JsonObject WorkspaceData() => Host.Files.LoadWorkspace();
    protected void UpdateWorkspace(Action<JsonObject> update, bool refreshPet = false) => Host.UpdateWorkspace(update, refreshPet);
    protected void OpenSection(string id) => Host.OpenSection(id);
    protected void ShowError(Exception error) => Host.ShowError(error);
    protected DockPanel Page(string title, UIElement? action = null, double titleSize = 22) => Host.Page(title, action, titleSize);
    protected StackPanel PageFields(string title, UIElement? action = null, double titleSize = 22) => Host.PageFields(title, action, titleSize);
    protected StackPanel Editor(string title) => Host.Editor(title);
    protected Button Button(string label, Action action, bool primary = false) => Host.Button(label, action, primary);
    protected Button AsyncButton(string label, Func<Task> action, bool primary = false) => Host.AsyncButton(label, action, primary);
    protected Button AsyncIconButton(string label, string geometry, Func<Task> action, bool primary = false) => Host.AsyncIconButton(label, geometry, action, primary);
}

/// <summary>Base for the pages reached from the Tools index.</summary>
internal abstract class ToolScreen(IWorkspaceHost host) : WorkspaceScreen(host)
{
    protected void NavigateTool(string id) { if (WorkspaceControls.Desktop is { } app) app.ShowWorkspace(id); else OpenSection(id); }

    protected StackPanel ToolPage(string title)
    {
        var page = PageFields(title, Button("Назад", () => NavigateTool("tools")), 19);
        // Once laid out, grow the window just enough that the page needs no scrolling.
        Host.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() => FitHeight(page)));
        return page;
    }

    // Grows (never shrinks) the window to the page height; a size the user chose is left alone.
    protected void FitHeight(FrameworkElement content)
    {
        var window = Host.Owner;
        if (PanelSize.Load(Host.Files, Host.CurrentSection) is not null || content.Parent is not System.Windows.Controls.ScrollViewer scroll || scroll.ViewportHeight <= 0) return;
        content.Measure(new System.Windows.Size(scroll.ViewportWidth > 0 ? scroll.ViewportWidth : window.Width, double.PositiveInfinity));
        double extra = content.DesiredSize.Height - scroll.ViewportHeight + 6;
        var area = System.Windows.SystemParameters.WorkArea;
        double target = Math.Min(window.Height + extra, Math.Max(window.Height, Math.Min(area.Height * .9, 720)));
        if (extra <= 0 || target <= window.Height) return;
        window.Height = target;
        if (window.Top + window.Height > area.Bottom) window.Top = Math.Max(area.Top, area.Bottom - window.Height);
    }
}

/// <summary>Adapter for a section that is still built by a MainWindow method.</summary>
internal sealed class LegacyScreen(Action show) : IWorkspaceScreen
{
    public void Show(string id) => show();
    public void Hide() { }
}

/// <summary>Maps section ids to screens and tracks which one is shown.</summary>
internal sealed class WorkspaceScreens(IWorkspaceScreen fallback, string fallbackId)
{
    private readonly Dictionary<string, IWorkspaceScreen> byId = new();
    private readonly List<IWorkspaceScreen> all = [fallback];
    private IWorkspaceScreen? current;

    internal void Register(IWorkspaceScreen screen, params string[] ids)
    {
        if (!all.Contains(screen)) all.Add(screen);
        foreach (string id in ids) byId[id] = screen;
    }

    internal T Get<T>() where T : class, IWorkspaceScreen => all.OfType<T>().Single();

    internal void Open(string id)
    {
        current?.Hide();
        bool known = byId.TryGetValue(id, out var found);
        current = known ? found : fallback;
        current!.Show(known ? id : fallbackId);
    }
}
