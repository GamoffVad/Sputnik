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
    private string Store => Files.WorkspacePath;
    private string Settings => Files.ModelSettingsPath;
    private string Pending => Files.PreviewDirectory;
    private string Pets => Files.PetsDirectory;
    private string Favicons => Files.FaviconsDirectory;
    private string section = "";
    private bool sending;

    public MainWindow()
    {
        InitializeComponent();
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

    internal async Task<string> SendChat(string text)
    {
        if (text.Length is < 1 or > 10000) throw new InvalidOperationException("Введите сообщение длиной до 10 000 символов.");
        if (sending) throw new InvalidOperationException("Дождитесь ответа на предыдущее сообщение.");
        sending = true;
        chatSendState?.Invoke();
        try
        {
            var chats = new ChatHistory(data);
            string chatId = chats.Active()?["id"]?.ToString() ?? chats.Create();
            JsonArray history = AppendChatMessage(chatId, "user", text)!;
            string reply = await Send(null, new JsonArray(history.Skip(Math.Max(0, history.Count - 40)).Select(message =>
            {
                string content = message?["content"]?.ToString() ?? "";
                return (JsonNode)new JsonObject { ["role"] = message?["role"]?.ToString(), ["content"] = content.Length > 20000 ? content[..20000] : content };
            }).ToArray()), false);
            AppendChatMessage(chatId, "assistant", reply);
            return reply;
        }
        finally { sending = false; chatSendState?.Invoke(); }
    }

    private JsonArray? AppendChatMessage(string id, string role, string text)
    {
        var chats = new ChatHistory(data);
        var messages = chats.Append(id, role, text);
        if (messages is not null && chats.Active()?["id"]?.ToString() == id && displayedChat == id)
        {
            if (chatTitle is not null) chatTitle.Text = Value(chats.Active(), "title", "Новый чат");
            RefreshChatHistory(messages);
        }
        return messages;
    }

    private string? Choose(string filter)
    {
        var dialog = new OpenFileDialog { Filter = filter, CheckFileExists = true };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private static JsonNode? Read(string path) => WorkspaceStore.ReadJson(path);

    private static void Save(string path, string content) => WorkspaceStore.SaveJson(path, content);

    internal static bool IsApplicationTarget(string path) => TargetLauncher.IsApplicationTarget(path);

    internal static bool IsFileTarget(string path) => TargetLauncher.IsFileTarget(path);

    internal static void OpenTarget(string kind, string target) => TargetLauncher.OpenTarget(kind, target);

    private static string WebsiteAddress(string address) => TargetLauncher.WebsiteAddress(address);

    private void SaveModel(JsonNode payload) => ModelClient.SaveModel(Settings, payload);

    private static (Uri, string?) ModelConnection(JsonNode? draft, JsonNode? saved) => ModelClient.ModelConnection(draft, saved);

    private Task<ModelCatalog> ListModels(JsonNode? draft) => ModelClient.ListModelsAsync(http, Settings, draft);

    private Task<string> Send(JsonNode? draft, JsonArray messages, bool testing) =>
        ModelClient.SendAsync(http, Settings, draft, messages, testing);
}
