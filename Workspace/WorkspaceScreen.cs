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
    void OpenSection(string id);
    T Screen<T>() where T : class, IWorkspaceScreen;
    void UpdateWorkspace(Action<JsonObject> update, bool refreshPet = false);
    void ShowError(Exception error);
    DockPanel Page(string title, UIElement? action = null, double titleSize = 22);
    StackPanel PageFields(string title, UIElement? action = null, double titleSize = 22);
    StackPanel Editor(string title);
    Button Button(string label, Action action, bool primary = false);
    Button AsyncButton(string label, Func<Task> action, bool primary = false);
}

internal abstract class WorkspaceScreen(IWorkspaceHost host) : IWorkspaceScreen
{
    protected IWorkspaceHost Host { get; } = host;
    protected string DataDirectory => Host.DataDirectory;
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
