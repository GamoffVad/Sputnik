using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Sputnik;

public partial class MainWindow
{
    private static readonly (string Name, string Url)[] Providers =
    [
        ("OpenAI", "https://api.openai.com/v1"), ("Claude (Anthropic)", "https://api.anthropic.com/v1"),
        ("Google Gemini", "https://generativelanguage.googleapis.com/v1beta/openai"), ("DeepSeek", "https://api.deepseek.com/v1"),
        ("OpenRouter", "https://openrouter.ai/api/v1"), ("Grok (xAI)", "https://api.x.ai/v1"),
        ("Mistral AI", "https://api.mistral.ai/v1"), ("Groq", "https://api.groq.com/openai/v1"),
        ("Kimi (Moonshot AI)", "https://api.moonshot.ai/v1"), ("Together AI", "https://api.together.ai/v1"),
        ("Cerebras", "https://api.cerebras.ai/v1"), ("Ollama (локально)", "http://localhost:11434/v1"),
        ("LM Studio (локально)", "http://localhost:1234/v1")
    ];

    private const string EyeIcon = "M1 8C3 4 5.5 3 8 3S13 4 15 8C13 12 10.5 13 8 13S3 12 1 8Z M8 6A2 2 0 1 0 8 10A2 2 0 1 0 8 6";
    private const string EyeOffIcon = EyeIcon + " M2 2L14 14";

    private void ShowModel()
    {
        var saved = Read(Settings);
        var fields = PageFields("Модель и API");
        var provider = new ComboBox { MaxDropDownHeight = 375,
            ItemsSource = Providers.Select(item => item.Name).Append("Другой провайдер").ToArray() };
        var url = Input("Базовый URL", Value(saved, "url"));
        var key = new PasswordBox { MaxLength = 1800 };
        AutomationProperties.SetName(key, "API-ключ");
        var clear = new CheckBox { Content = "Удалить сохранённый ключ", Margin = new Thickness(0, 0, 0, 6),
            Visibility = saved?["secret"] is null ? Visibility.Collapsed : Visibility.Visible };
        var model = new ComboBox { IsEditable = true, IsTextSearchEnabled = false, Text = Value(saved, "model") };
        AutomationProperties.SetName(model, "ID модели");
        var status = Status(13);
        bool syncing = false;
        int revision = 0;
        int ProviderIndex()
        {
            string address = url.Text.Trim().TrimEnd('/');
            int index = Array.FindIndex(Providers, item => item.Url == address);
            return index >= 0 ? index : address.Length > 0 ? Providers.Length : -1;
        }
        provider.SelectedIndex = ProviderIndex();
        provider.SelectionChanged += (_, _) =>
        {
            if (syncing || provider.SelectedIndex < 0) return;
            if (provider.SelectedIndex == Providers.Length) { url.Focus(); return; }
            if (ProviderIndex() != provider.SelectedIndex) url.Text = Providers[provider.SelectedIndex].Url;
        };
        url.TextChanged += (_, _) =>
        {
            if (syncing) return;
            syncing = true;
            provider.SelectedIndex = ProviderIndex();
            syncing = false;
            revision++;
            key.Clear();
            clear.IsChecked = false;
            model.Items.Clear();
            model.Text = "";
            status.Text = "";
        };

        JsonObject Draft() => new()
        {
            ["url"] = url.Text.Trim(), ["key"] = key.Password, ["clearKey"] = clear.IsChecked == true, ["model"] = model.Text.Trim(),
        };
        model.DropDownOpened += async (_, _) =>
        {
            int request = ++revision;
            var draft = Draft();
            status.Text = "Загрузка списка моделей…";
            try
            {
                var result = await ListModels(draft);
                if (revision != request || !fields.IsLoaded) return;
                bool reenterKey = false;
                if (result.Url is { } corrected)
                {
                    reenterKey = key.Password.Length == 0 && Value(draft, "url") == Value(saved, "url")
                        && saved?["secret"] is not null && clear.IsChecked != true;
                    syncing = true;
                    url.Text = corrected;
                    provider.SelectedIndex = ProviderIndex();
                    syncing = false;
                }
                string selected = model.Text;
                model.Items.Clear();
                foreach (string id in result.Models) model.Items.Add(id);
                model.Text = selected;
                status.Text = reenterKey ? "Адрес API уточнён. Введите ключ для этого URL перед сохранением."
                    : result.Models.Length > 0 ? "" : "Список пуст. Введите ID модели вручную.";
            }
            catch (Exception error) { if (revision == request) status.Text = error.Message; }
        };
        Field(fields, "Провайдер", provider);
        Field(fields, "Базовый URL", url);
        // The saved key is encrypted; show it masked (last four characters) so it is clear that one is stored.
        string? savedHint = saved?["secret"] is null ? null : ModelClient.SavedKeyHint(Settings);
        var keyHint = new TextBlock { Text = savedHint ?? "", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false, FontSize = 13 };
        keyHint.UseTheme(TextBlock.ForegroundProperty, "Muted");
        WorkspaceUi.SoftenPlaceholder(keyHint);
        keyHint.Opacity = .85;
        void UpdateKeyHint() => keyHint.Visibility = savedHint is not null && key.Password.Length == 0 && clear.IsChecked != true
            && url.Text.Trim() == Value(saved, "url") ? Visibility.Visible : Visibility.Collapsed;
        key.PasswordChanged += (_, _) => UpdateKeyHint();
        clear.Checked += (_, _) => UpdateKeyHint();
        clear.Unchecked += (_, _) => UpdateKeyHint();
        url.TextChanged += (_, _) => UpdateKeyHint();
        UpdateKeyHint();
        // Eye button: swap the password box for a plain text box showing the whole key (the saved one when nothing is typed).
        var keyText = new TextBox { MaxLength = 1800, Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(keyText, "API-ключ (показан)");
        key.Padding = keyText.Padding = new Thickness(8, 2, 34, 2);
        bool copying = false;
        key.PasswordChanged += (_, _) => { if (copying) return; copying = true; keyText.Text = key.Password; copying = false; };
        keyText.TextChanged += (_, _) => { if (copying) return; copying = true; key.Password = keyText.Text; copying = false; UpdateKeyHint(); };
        var eye = WorkspaceUi.IconButton("Показать ключ", EyeIcon);
        eye.Width = eye.Height = 26;
        eye.Background = System.Windows.Media.Brushes.Transparent;
        eye.BorderThickness = new Thickness(0);
        eye.HorizontalAlignment = HorizontalAlignment.Right;
        eye.Margin = new Thickness(0, 0, 4, 0);
        eye.Click += (_, _) =>
        {
            bool reveal = keyText.Visibility != Visibility.Visible;
            if (reveal && key.Password.Length == 0 && savedHint is not null && clear.IsChecked != true
                && url.Text.Trim() == Value(saved, "url") && ModelClient.SavedKey(Settings) is { } stored)
            {
                copying = true; key.Password = stored; keyText.Text = stored; copying = false;
                UpdateKeyHint();
            }
            keyText.Visibility = reveal ? Visibility.Visible : Visibility.Collapsed;
            key.Visibility = reveal ? Visibility.Collapsed : Visibility.Visible;
            eye.ToolTip = reveal ? "Скрыть ключ" : "Показать ключ";
            AutomationProperties.SetName(eye, (string)eye.ToolTip);
            ((System.Windows.Shapes.Path)eye.Content).Data = Geometry.Parse(reveal ? EyeOffIcon : EyeIcon);
            (reveal ? (Control)keyText : key).Focus();
        };
        var keyField = new Grid();
        keyField.Children.Add(key);
        keyField.Children.Add(keyText);
        keyField.Children.Add(keyHint);
        keyField.Children.Add(eye);
        Field(fields, saved?["secret"] is null ? "API-ключ" : "API-ключ (сохранён)", keyField);
        fields.Children.Add(clear);
        Field(fields, "ID модели", model);
        var saveButton = WorkspaceUi.IconButton("Сохранить", "M3 2H11L14 5V14H3Z M5 2V6H10V2 M5 14V9H12V14", true);
        saveButton.Click += (_, _) =>
        {
            try
            {
                SaveModel(Draft());
                key.Clear();
                clear.IsChecked = false;
                Hide();
            }
            catch (Exception error) { status.Text = error.Message; }
        };
        fields.Children.Add(Actions(AsyncIconButton("Проверить подключение", "M1 8H4L6 3L9 13L11 8H15", async () =>
        {
            status.Text = "Проверяю подключение…";
            try { status.Text = await Send(Draft(), new JsonArray(new JsonObject { ["role"] = "user", ["content"] = "Ответь одним словом: OK." }), true); }
            catch (Exception error) { status.Text = error.Message; }
        }), saveButton));
        fields.Children.Add(status);
    }
}
