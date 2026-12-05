using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using static Sputnik.WorkspaceControls;

namespace Sputnik;

public partial class MainWindow : Window
{
    private readonly string data = App.DataDirectory;
    private readonly HttpClient http = ModelClient.CreateHttpClient();
    private WorkspaceStore Files => new(data);
    private string section = "";
    private readonly WorkspaceScreens screens;

    public MainWindow()
    {
        InitializeComponent();
        screens = CreateScreens();
        RoundedWindow.Apply(this, Frame);
        Closed += (_, _) => http.Dispose();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            var source = e.OriginalSource as FrameworkElement;
            if (source is ComboBox { IsDropDownOpen: true } or DatePicker { IsDropDownOpen: true } ||
                source?.TemplatedParent is ComboBox { IsDropDownOpen: true } or DatePicker { IsDropDownOpen: true }) return;
            e.Handled = true;
            if (CloseEditor()) return;
            Hide();
        };
    }

    internal void OpenSection(string value)
    {
        section = value;
        OpenNativeSection(value);
    }

    internal void FocusSection() =>
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,
            new Action(() => PanelHost.MoveFocus(new TraversalRequest(FocusNavigationDirection.First))));

    private void DragHeader(object sender, MouseButtonEventArgs e)
    {
        if (!e.Handled) DragMove();
    }

    private void HidePanel(object sender, RoutedEventArgs e) => Hide();

    internal void EditReminder(JsonObject? existing, string? noteId = null) => screens.Get<RemindersScreen>().EditReminder(existing, noteId);

    internal void RefreshFavoriteList() => screens.Get<FavoritesScreen>().RefreshFavoriteList();

    internal void RefreshPlaybackControls() => screens.Get<MotionsScreen>().RefreshPlaybackControls();

    internal void SaveShufflePreference(bool enabled) => screens.Get<MotionsScreen>().SaveShufflePreference(enabled);

    internal Task<string> SendChat(string text) => screens.Get<ChatScreen>().SendChat(text);

    internal void RefreshChatHistory(JsonArray history, bool animate = true) => screens.Get<ChatScreen>().RefreshChatHistory(history, animate);

    private string? Choose(string filter)
    {
        var dialog = new OpenFileDialog { Filter = filter, CheckFileExists = true };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }



    internal static bool IsApplicationTarget(string path) => TargetLauncher.IsApplicationTarget(path);

    internal static bool IsFileTarget(string path) => TargetLauncher.IsFileTarget(path);

    internal static void OpenTarget(string kind, string target) => TargetLauncher.OpenTarget(kind, target);

    private static string WebsiteAddress(string address) => TargetLauncher.WebsiteAddress(address);

    private void SaveModel(JsonNode payload) => screens.Get<ModelScreen>().SaveModel(payload);

    private static (Uri, string?) ModelConnection(JsonNode? draft, JsonNode? saved) => ModelClient.ModelConnection(draft, saved);

    private Task<ModelCatalog> ListModels(JsonNode? draft) => screens.Get<ModelScreen>().ListModels(draft);

    private Task<string> Send(JsonNode? draft, JsonArray messages, bool testing) => screens.Get<ModelScreen>().Send(draft, messages, testing);
}
