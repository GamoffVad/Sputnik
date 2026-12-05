using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using static Sputnik.WorkspaceControls;

namespace Sputnik;

internal sealed class RemindersScreen(IWorkspaceHost host) : WorkspaceScreen(host)
{
    private const string ReminderDeleteIcon = "M2 4H14 M6 4V2H10V4 M4 5L5 14H11L12 5 M7 7V12 M9 7V12";
    private const string ReminderCheckIcon = "M2 8L6 12L15 3";
    private const string ReminderEditIcon = "M2 14L3 10L11 2L14 5L6 13Z M9 4L12 7";

    private Button ReminderAction(string label, string icon, Action action, bool primary = false)
    {
        var button = WorkspaceUi.IconButton(label, icon, primary);
        button.Width = button.Height = 28;
        button.Padding = new Thickness(5);
        button.Click += (_, _) =>
        {
            try { action(); }
            catch (Exception error) { ShowError(error); }
        };
        return button;
    }

    private static readonly (string Id, string Label)[] RepeatOptions =
    [
        ("none", "Без повтора"), ("5", "Каждые 5 минут"), ("10", "Каждые 10 минут"),
        ("15", "Каждые 15 минут"), ("20", "Каждые 20 минут"), ("30", "Каждые 30 минут"),
        ("60", "Каждый час"), ("120", "Каждые 2 часа"), ("180", "Каждые 3 часа"),
        ("daily", "Каждый день"), ("weekly", "Каждую неделю"), ("custom", "Свой интервал"),
    ];

    public override void Show(string id) => ShowReminders();

    private void DeleteReminder(string id)
    {
        UpdateWorkspace(state => { var items = Items(state, "reminders"); items.Remove(items.FirstOrDefault(item => Value(item, "id") == id)); });
        Desktop?.ResetReminder(id);
        OpenSection("reminders");
    }

    private void ShowReminders()
    {
        var page = PageFields("Напоминания", ReminderAction("Добавить напоминание", "M8 2V14 M2 8H14", () => EditReminder(null), true), 18);
        var reminders = WorkspaceData()["reminders"] as JsonArray ?? new JsonArray();
        foreach (var reminder in reminders.OfType<JsonObject>().OrderBy(ReminderScheduler.IsDone).ThenBy(ReminderScheduler.Due))
        {
            long timestamp = ReminderScheduler.Due(reminder);
            string detail = ReminderScheduler.AsLocalTime(timestamp)?.ToString("g") ?? "Укажите дату";
            var edit = ReminderAction("Изменить напоминание", ReminderEditIcon, () => EditReminder(reminder));
            var remove = ReminderAction("Удалить напоминание", ReminderDeleteIcon, () => DeleteReminder(Value(reminder, "id")));
            if (ReminderScheduler.IsDone(reminder))
                Entry(page, Value(reminder, "title"), detail + " · Выполнено", edit, remove);
            else
                Entry(page, Value(reminder, "title"), detail,
                    edit, ReminderAction("Отметить выполненным", ReminderCheckIcon, () =>
                    {
                        ReminderScheduler.Update(Store, Value(reminder, "id"), "done");
                        OpenSection("reminders");
                    }), remove);
        }
        if (reminders.Count == 0) page.Children.Add(Text("Добавьте напоминание, чтобы получить его в нужное время.", "Muted"));
    }

    internal void EditReminder(JsonObject? existing, string? noteId = null)
    {
        Host.BeginEditor();
        bool isSaved = existing?["id"] is not null;
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        var root = Page(isSaved ? "Напоминание" : "Новое напоминание", actions, 17);
        var page = new StackPanel();
        root.Children.Add(new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        var initial = ReminderScheduler.AsLocalTime(ReminderScheduler.Due(existing)) ?? DateTime.Now.AddMinutes(10);
        var title = Input("Название", Value(existing, "title"), 120);
        title.Height = 32;
        var titleField = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        titleField.Children.Add(title);
        var prompt = Text("О чём напомнить?", "Muted", 13);
        prompt.Margin = new Thickness(8, 0, 0, 0);
        prompt.VerticalAlignment = VerticalAlignment.Center;
        prompt.IsHitTestVisible = false;
        WorkspaceUi.SoftenPlaceholder(prompt);
        void UpdatePrompt() => prompt.Visibility = title.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        title.TextChanged += (_, _) => UpdatePrompt();
        UpdatePrompt();
        titleField.Children.Add(prompt);
        page.Children.Add(titleField);
        var date = new DatePicker
        {
            SelectedDate = initial.Date, FirstDayOfWeek = DayOfWeek.Monday,
            Language = System.Windows.Markup.XmlLanguage.GetLanguage("ru-RU"), Height = 32, ToolTip = "Дата напоминания",
            SelectedDateFormat = DatePickerFormat.Short
        };
        AutomationProperties.SetName(date, "Дата");
        var time = new TimePicker { Height = 32, Value = new TimeSpan(initial.Hour, initial.Minute, 0) };
        var repeat = new ComboBox { MaxDropDownHeight = 325, Height = 30, ToolTip = "Повтор напоминания",
            ItemsSource = RepeatOptions.Select(option => option.Label).ToArray() };
        AutomationProperties.SetName(repeat, "Повтор");
        repeat.SelectedIndex = Math.Max(0, Array.FindIndex(RepeatOptions, option => option.Id == Value(existing, "repeat")));
        var minutes = Input("Интервал в минутах", Value(existing, "repeatMinutes", "10"), 9);
        minutes.Height = 30;
        var custom = new DockPanel { Width = 92, Margin = new Thickness(6, 0, 0, 0) };
        var unit = Text("мин", "Muted", 12);
        unit.VerticalAlignment = VerticalAlignment.Center;
        unit.Margin = new Thickness(5, 0, 0, 0);
        DockPanel.SetDock(unit, Dock.Right);
        custom.Children.Add(unit);
        custom.Children.Add(minutes);
        var repeatRow = new DockPanel();
        var repeatIcon = new System.Windows.Shapes.Path
        {
            Data = System.Windows.Media.Geometry.Parse("M2 7V6A3 3 0 0 1 5 3H14 M11 0L14 3L11 6 M14 9V10A3 3 0 0 1 11 13H2 M5 10L2 13L5 16"),
            Width = 15, Height = 15, Stretch = System.Windows.Media.Stretch.Uniform, StrokeThickness = 1.5,
            Margin = new Thickness(2, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = "Повтор",
        };
        repeatIcon.UseTheme(System.Windows.Shapes.Shape.StrokeProperty, "Muted");
        repeatRow.Children.Add(repeatIcon);
        DockPanel.SetDock(custom, Dock.Right);
        repeatRow.Children.Add(custom);
        repeatRow.Children.Add(repeat);
        void UpdateRepeat()
        {
            bool show = repeat.SelectedIndex == RepeatOptions.Length - 1;
            custom.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }
        repeat.SelectionChanged += (_, _) => UpdateRepeat();
        UpdateRepeat();
        var schedule = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        schedule.ColumnDefinitions.Add(new ColumnDefinition());
        schedule.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 142 });
        date.Margin = new Thickness(0, 0, 6, 0);
        schedule.Children.Add(date);
        Grid.SetColumn(time, 1);
        schedule.Children.Add(time);
        page.Children.Add(schedule);

        var shortcuts = new WrapPanel { Margin = new Thickness(0, 0, 0, 7) };
        var hint = Text("Через", "Muted", 11);
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.Margin = new Thickness(0, 0, 6, 0);
        shortcuts.Children.Add(hint);
        foreach (var option in new[] { (10, "10 мин"), (30, "30 мин"), (60, "1 час") })
        {
            var quick = Button(option.Item2, () =>
            {
                var next = DateTime.Now.AddMinutes(option.Item1);
                date.SelectedDate = next.Date;
                time.Value = new TimeSpan(next.Hour, next.Minute, 0);
            });
            quick.MinHeight = 24;
            quick.FontSize = 11;
            quick.Padding = new Thickness(8, 1, 8, 1);
            quick.Margin = new Thickness(0, 0, 5, 0);
            AutomationProperties.SetName(quick, "Напомнить через " + option.Item2);
            shortcuts.Children.Add(quick);
        }
        page.Children.Add(shortcuts);
        page.Children.Add(repeatRow);

        var status = Status(11);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Assertive);
        page.Children.Add(status);
        void Invalid(string message, UIElement input)
        {
            status.Text = message;
            input.Focus();
        }
        title.TextChanged += (_, _) => status.Text = "";
        date.SelectedDateChanged += (_, _) => status.Text = "";
        time.ValueChanged += (_, _) => status.Text = "";
        minutes.TextChanged += (_, _) => status.Text = "";
        repeat.SelectionChanged += (_, _) => status.Text = "";
        date.DateValidationError += (_, e) => { e.ThrowException = false; status.Text = "Укажите существующую дату."; };

        string id = Value(existing, "id", Guid.NewGuid().ToString());
        var save = ReminderAction("Сохранить", ReminderCheckIcon, () =>
        {
            string label = title.Text.Trim();
            if (label.Length == 0) { Invalid("Введите название напоминания.", title); return; }
            if (date.SelectedDate is not { } day) { Invalid("Выберите дату напоминания.", date); return; }
            if (!time.TryGetValue(out var hhmm)) { Invalid("Укажите часы от 00 до 23 и минуты от 00 до 59.", time.Hours); return; }
            DateTime local = DateTime.SpecifyKind(day.Date + hhmm, DateTimeKind.Unspecified);
            if (TimeZoneInfo.Local.IsInvalidTime(local)) { Invalid("Это время недоступно в текущем часовом поясе.", time.Hours); return; }
            var due = new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
            string interval = RepeatOptions[repeat.SelectedIndex].Id;
            var reminder = new JsonObject { ["id"] = id, ["title"] = label, ["due"] = due.ToUnixTimeMilliseconds(), ["repeat"] = interval, ["done"] = false };
            string linked = noteId ?? Value(existing, "noteId");
            if (linked.Length > 0) reminder["noteId"] = linked;
            if (interval == "custom")
            {
                if (!int.TryParse(minutes.Text, out int count) || count < 1 || count > (DateTimeOffset.MaxValue - due).TotalMinutes)
                { Invalid("Укажите интервал целым числом минут, от 1.", minutes); return; }
                reminder["repeatMinutes"] = count;
            }
            UpdateWorkspace(state =>
            {
                var items = Items(state, "reminders");
                var previous = items.FirstOrDefault(item => Value(item, "id") == id);
                if (previous is null) items.Add(reminder); else items[items.IndexOf(previous)] = reminder;
            });
            Desktop?.ResetReminder(id);
            OpenSection("reminders");
        }, true);
        save.IsDefault = true;
        actions.Children.Add(ReminderAction("Назад без сохранения", "M10 2L4 8L10 14", () => OpenSection("reminders")));
        if (isSaved)
        {
            var delete = ReminderAction("Удалить напоминание", ReminderDeleteIcon, () => DeleteReminder(id));
            delete.Margin = new Thickness(4, 0, 0, 0);
            actions.Children.Add(delete);
        }
        save.Margin = new Thickness(4, 0, 0, 0);
        actions.Children.Add(save);
        title.Loaded += (_, _) => title.Focus();
    }
}
