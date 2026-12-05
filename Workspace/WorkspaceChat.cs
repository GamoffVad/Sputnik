using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using static Sputnik.WorkspaceControls;

namespace Sputnik;

internal sealed partial class ChatScreen(IWorkspaceHost host) : WorkspaceScreen(host)
{
    private readonly Dictionary<string, string> chatDrafts = new();
    private StackPanel? chatHistory;
    private ScrollViewer? chatScroll;
    private Action? chatSendState;
    private TextBlock? chatTitle;
    private string? displayedChat;
    private readonly List<(string Role, string Content)> renderedMessages = [];
    private bool sending;

    internal StackPanel? HistoryPanel => chatHistory;

    public override void Show(string id) => ShowChat();

    public override void Hide() => ResetView();

    private void ResetView()
    {
        chatHistory = null;
        chatScroll = null;
        chatSendState = null;
        chatTitle = null;
        displayedChat = null;
        renderedMessages.Clear();
    }

    internal async Task<string> SendChat(string text)
    {
        if (text.Length is < 1 or > 10000) throw new InvalidOperationException("Введите сообщение длиной до 10 000 символов.");
        if (sending) throw new InvalidOperationException("Дождитесь ответа на предыдущее сообщение.");
        sending = true;
        chatSendState?.Invoke();
        try
        {
            var chats = new ChatHistory(DataDirectory);
            string chatId = chats.Active()?["id"]?.ToString() ?? chats.Create();
            JsonArray history = AppendChatMessage(chatId, "user", text)!;
            string reply = await ModelClient.SendAsync(Host.Http, Host.Files.ModelSettingsPath, null, new JsonArray(history.Skip(Math.Max(0, history.Count - 40)).Select(message =>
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
        var chats = new ChatHistory(DataDirectory);
        var messages = chats.Append(id, role, text);
        if (messages is not null && chats.Active()?["id"]?.ToString() == id && displayedChat == id)
        {
            if (chatTitle is not null) chatTitle.Text = Value(chats.Active(), "title", "Новый чат");
            RefreshChatHistory(messages);
        }
        return messages;
    }

    private void ShowChat()
    {
        var chats = new ChatHistory(DataDirectory);
        var active = chats.Active();
        if (active is null) { chats.Create(); active = chats.Active()!; }
        displayedChat = active["id"]!.ToString();
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        static Button Compact(Button button) { button.Width = button.Height = 28; button.Padding = new Thickness(3); return button; }
        var history = Compact(WorkspaceUi.IconButton("История чатов", "M2 8A6 6 0 1 0 8 2A6.5 6.5 0 0 0 3.5 3.83L2 5.33 M2 2V5.33H5.33 M8 4.67V8L10.67 9.33"));
        history.Click += (_, _) => ShowChatHistory();
        actions.Children.Add(history);
        var create = Compact(WorkspaceUi.IconButton("Новый чат", "M8 2V14 M2 8H14"));
        create.Margin = new Thickness(3, 0, 0, 0);
        create.Click += (_, _) => { chatDrafts.Remove(chats.Create()); ShowChat(); };
        actions.Children.Add(create);
        var settings = Compact(WorkspaceUi.IconButton("Модель и API", "M2 4H14 M2 12H14 M5 1V7 M11 9V15"));
        settings.Margin = new Thickness(3, 0, 0, 0);
        settings.Click += (_, _) => OpenSection("model");
        actions.Children.Add(settings);
        var page = Page("Чат", actions, 17);
        chatTitle = Text(Value(active, "title", "Новый чат"), "Muted", 12);
        chatTitle.TextWrapping = TextWrapping.NoWrap;
        chatTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        chatTitle.Margin = new Thickness(1, 0, 0, 5);
        DockPanel.SetDock(chatTitle, Dock.Top);
        page.Children.Add(chatTitle);
        var input = Input("Сообщение модели", max: 10000);
        string draftId = displayedChat!;
        input.Text = chatDrafts.TryGetValue(draftId, out var draft) ? draft : "";
        input.TextChanged += (_, _) => chatDrafts[draftId] = input.Text;
        input.AcceptsReturn = true;
        input.TextWrapping = TextWrapping.Wrap;
        input.MinHeight = 32;
        input.MaxHeight = 96;
        input.FontSize = 13;
        input.Padding = new Thickness(8, 6, 8, 6);
        input.BorderThickness = new Thickness(0);
        input.Background = System.Windows.Media.Brushes.Transparent;
        input.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        input.ToolTip = "Enter — отправить · Shift+Enter — новая строка";
        var status = Status();
        status.Margin = new Thickness(2, 0, 0, 5);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        status.Unloaded += (_, _) => WorkspaceUi.SetWaiting(status, false);
        var submit = WorkspaceUi.IconButton("Отправить сообщение (Enter)", WorkspaceUi.SendIcon);
        submit.SetResourceReference(FrameworkElement.StyleProperty, "SputnikSendButton");
        submit.Width = submit.Height = 28;
        bool pending = false;
        void UpdateComposer() => submit.IsEnabled = !pending && !sending && !string.IsNullOrWhiteSpace(input.Text);
        chatSendState = UpdateComposer;
        input.TextChanged += (_, _) => UpdateComposer();
        UpdateComposer();
        async Task Submit()
        {
            string text = input.Text.Trim();
            if (text.Length == 0 || sending || pending) return;
            pending = true;
            input.Clear();
            UpdateComposer();
            status.Text = "Модель отвечает…";
            WorkspaceUi.SetWaiting(status, true);
            try { await SendChat(text); status.Text = ""; }
            catch (Exception error)
            {
                status.Text = error.Message;
                if (input.Text.Length == 0) input.Text = text;
            }
            finally
            {
                pending = false;
                WorkspaceUi.SetWaiting(status, false);
                UpdateComposer();
                if (input.IsVisible) input.Focus();
            }
        }
        submit.Click += async (_, _) => await Submit();
        input.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
            e.Handled = true;
            await Submit();
        };
        var hint = Text("Написать сообщение…", "Muted", 13);
        hint.Margin = new Thickness(8, 6, 8, 6);
        hint.IsHitTestVisible = false;
        WorkspaceUi.SoftenPlaceholder(hint);
        hint.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        input.TextChanged += (_, _) => hint.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var field = new Grid();
        field.Children.Add(input);
        field.Children.Add(hint);
        var composer = new DockPanel { Margin = new Thickness(3) };
        submit.Margin = new Thickness(3, 0, 1, 2);
        submit.VerticalAlignment = VerticalAlignment.Bottom;
        DockPanel.SetDock(submit, Dock.Right);
        composer.Children.Add(submit);
        composer.Children.Add(field);
        var composerFrame = new Border { Child = composer, CornerRadius = new CornerRadius(15), BorderThickness = new Thickness(1) };
        composerFrame.UseTheme(Border.BackgroundProperty, "Field");
        composerFrame.UseTheme(Border.BorderBrushProperty, "Line");
        input.GotKeyboardFocus += (_, _) => composerFrame.UseTheme(Border.BorderBrushProperty, "Accent");
        input.LostKeyboardFocus += (_, _) => composerFrame.UseTheme(Border.BorderBrushProperty, "Line");
        var footer = new StackPanel();
        footer.Children.Add(status);
        footer.Children.Add(composerFrame);
        var keyboardHint = Text("Enter — отправить · Shift+Enter — новая строка", "Muted", 10);
        keyboardHint.Margin = new Thickness(3, 3, 0, 0);
        keyboardHint.VerticalAlignment = VerticalAlignment.Center;
        var hintRow = new Grid();
        hintRow.Children.Add(keyboardHint);
        hintRow.Children.Add(ResizeGrip());
        footer.Children.Add(hintRow);
        DockPanel.SetDock(footer, Dock.Bottom);
        page.Children.Add(footer);
        chatHistory = new StackPanel();
        renderedMessages.Clear();
        chatScroll = new ScrollViewer { Content = chatHistory, Margin = new Thickness(0, 0, 0, 5),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        page.Children.Add(chatScroll);
        RefreshChatHistory(active["messages"]!.AsArray(), false);
    }

    // Bottom-right grip: drags (or arrow keys) change the window size; the size is remembered between openings.
    private Thumb ResizeGrip()
    {
        var grip = new Thumb
        {
            Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Cursor = Cursors.SizeNWSE, ToolTip = "Изменить размер", Focusable = true
        };
        AutomationProperties.SetName(grip, "Изменить размер чата");
        var shape = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
        shape.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M3 13L13 3 M8 13L13 8"));
        shape.SetValue(System.Windows.Shapes.Shape.StrokeThicknessProperty, 1.2);
        shape.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "ThemeMuted");
        grip.Template = new ControlTemplate(typeof(Thumb)) { VisualTree = shape };
        void Resize(double dx, double dy)
        {
            var window = Host.Owner;
            double screenW = SystemParameters.VirtualScreenWidth, screenH = SystemParameters.VirtualScreenHeight;
            window.Width = Math.Clamp(window.Width + dx, window.MinWidth, Math.Max(window.MinWidth, screenW));
            window.Height = Math.Clamp(window.Height + dy, window.MinHeight, Math.Max(window.MinHeight, screenH));
        }
        grip.DragDelta += (_, e) => Resize(e.HorizontalChange, e.VerticalChange);
        grip.DragCompleted += (_, _) => SaveSize();
        grip.KeyDown += (_, e) =>
        {
            var delta = e.Key switch { Key.Left => (-10, 0), Key.Right => (10, 0), Key.Up => (0, -10), Key.Down => (0, 10), _ => (0, 0) };
            if (delta == (0, 0)) return;
            Resize(delta.Item1, delta.Item2);
            SaveSize();
            e.Handled = true;
        };
        return grip;
    }

    internal static Size? SavedSize(WorkspaceStore files)
    {
        try
        {
            var size = files.LoadWorkspace()["chatSize"] as JsonArray;
            if (size is { Count: 2 } && size[0]!.GetValue<double>() is var w and >= 200 and <= 5000
                && size[1]!.GetValue<double>() is var h and >= 150 and <= 5000) return new Size(w, h);
        }
        catch (Exception error) when (error is InvalidOperationException or FormatException or IOException) { }
        return null;
    }

    private void SaveSize()
    {
        double w = Math.Round(Host.Owner.Width), h = Math.Round(Host.Owner.Height);
        UpdateWorkspace(ws => ws["chatSize"] = new JsonArray(w, h));
    }

    internal void RefreshChatHistory(JsonArray history, bool animate = true)
    {
        if (chatHistory is null) return;
        var messages = history.Skip(Math.Max(0, history.Count - 200))
            .Select(item => (Role: Value(item, "role"), Content: Value(item, "content"))).ToArray();
        bool follow = !animate || chatScroll is null || chatScroll.ScrollableHeight - chatScroll.VerticalOffset < 32
            || (messages.Length > 0 && messages[messages.Length - 1].Role == "user");
        int common = 0;
        while (common < Math.Min(messages.Length, renderedMessages.Count) && messages[common] == renderedMessages[common]) common++;
        if (renderedMessages.Count == 0) chatHistory.Children.Clear();
        while (chatHistory.Children.Count > common) chatHistory.Children.RemoveAt(chatHistory.Children.Count - 1);
        for (int index = common; index < messages.Length; index++)
        {
            var message = messages[index];
            bool user = message.Role == "user";
            var content = WorkspaceUi.MessageText(message.Content, voice: !user);
            content.FontSize = user ? 13 : 14;
            AutomationProperties.SetName(content, user ? "Ваше сообщение" : "Ответ модели");
            var messageBody = new StackPanel();
            Border bubble;
            if (user)
            {
                content.UseTheme(Control.ForegroundProperty, "AccentInk");
                messageBody.Children.Add(content);
                bubble = new Border
                {
                    Child = messageBody, Padding = new Thickness(11, 6, 11, 7),
                    Margin = new Thickness(32, 0, 2, 8), CornerRadius = new CornerRadius(14, 14, 4, 14),
                    HorizontalAlignment = HorizontalAlignment.Right
                };
                bubble.UseTheme(Border.BackgroundProperty, "Accent");
            }
            else
            {
                var avatar = new Border
                {
                    Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 6, 0),
                    Child = new TextBlock { Text = "С", FontSize = 10, FontWeight = FontWeights.Bold,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                };
                avatar.UseTheme(Border.BackgroundProperty, "Accent");
                ((TextBlock)avatar.Child).UseTheme(TextBlock.ForegroundProperty, "AccentInk");
                var author = Text("Спутник", "Muted", 11);
                author.FontWeight = FontWeights.SemiBold;
                author.VerticalAlignment = VerticalAlignment.Center;
                var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
                header.Children.Add(avatar);
                header.Children.Add(author);
                messageBody.Children.Add(header);
                messageBody.Children.Add(content);
                bubble = new Border
                {
                    Child = messageBody, Padding = new Thickness(11, 7, 11, 8),
                    Margin = new Thickness(2, 0, 16, 8), CornerRadius = new CornerRadius(4, 14, 14, 14),
                    HorizontalAlignment = HorizontalAlignment.Stretch, BorderThickness = new Thickness(1)
                };
                bubble.UseTheme(Border.BackgroundProperty, "Field");
                bubble.UseTheme(Border.BorderBrushProperty, "Line");
            }
            chatHistory.Children.Add(bubble);
            if (animate && index == messages.Length - 1) WorkspaceUi.Reveal(bubble);
        }
        renderedMessages.Clear();
        renderedMessages.AddRange(messages);
        if (messages.Length == 0)
        {
            var empty = new StackPanel { Margin = new Thickness(3, 28, 3, 12) };
            var badge = new Border
            {
                Width = 44, Height = 44, CornerRadius = new CornerRadius(22), HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 14),
                Child = new TextBlock { Text = "С", FontSize = 20, FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            badge.UseTheme(Border.BackgroundProperty, "Accent");
            ((TextBlock)badge.Child).UseTheme(TextBlock.ForegroundProperty, "AccentInk");
            empty.Children.Add(badge);
            var title = Text("С чего начнём?", size: 22); title.FontWeight = FontWeights.SemiBold;
            empty.Children.Add(title);
            var detail = Text("Задайте вопрос, обсудите идею или попросите помочь с планом.", "Muted", 13);
            detail.Margin = new Thickness(0, 8, 0, 0); empty.Children.Add(detail);
            chatHistory.Children.Add(empty);
        }
        if (follow && chatScroll is { } scroll)
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(scroll.ScrollToEnd));
    }

}
