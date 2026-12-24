using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static Sputnik.WorkspaceControls;

namespace Sputnik;

internal sealed partial class ToolsScreen(IWorkspaceHost host) : ToolScreen(host)
{
    public override void Show(string id)
    {
        switch (id)
        {
            case "dates": ShowPersonalDates(); break;
            case "calendar": ShowPersonalCalendar(); break;
            case "notifications": ShowNotificationSettings(); break;
            default: ShowTools(); break;
        }
    }


    private static readonly (string Id, string Title, string Detail)[] ToolPages =
    [
        ("note-list", "Все заметки", "Поиск, открытие и полное удаление"),
        ("dates", "Дни рождения и даты", "Ежегодные события и предварительные уведомления"),
        ("calendar", "Календарь", "Сегодня, неделя и месяц"),
        ("notifications", "Не беспокоить", "Тихие часы и отложенные уведомления"),
        ("commands", "Быстрые команды", "Заметки, напоминания и таймер обычным текстом"),
        ("focus", "Фокус", "Рабочие интервалы и перерывы"),
        ("profiles", "Профили", "Отдельные заметки, избранное и сочетания клавиш"),
        ("sync", "Синхронизация", "Общая папка между компьютерами"),
        ("modules", "Модули", "Погода, ближайшие события и задачи")
    ];
    private void ShowTools() => ShowToolTiles();
    private void ShowPersonalDates()
    {
        var page = ToolPage("Дни рождения и даты");
        page.Children.Add(Actions(Button("Добавить дату", () => EditPersonalDate(null), true), Button("Загрузить списком", ImportPersonalDates)));
        var dates = new PersonalDates(DataDirectory).Load().OrderBy(item => item.Next(DateTime.Today)).ToArray();
        foreach (var date in dates)
            Entry(page, date.Name, date.Next(DateTime.Today).ToString("dd MMMM", CultureInfo.GetCultureInfo("ru-RU")) + (date.Year is { } year ? $" · с {year} г." : ""),
                Button("Изменить", () => EditPersonalDate(date)));
        if (dates.Length == 0) page.Children.Add(Text("Добавьте день рождения, годовщину или другую ежегодную дату. Год указывать необязательно.", "Muted"));
    }
    // Bulk import: paste lines or open a text/CSV file; the list is previewed before anything is saved.
    private void ImportPersonalDates()
    {
        Host.BeginEditor();
        var page = PageFields("Загрузить списком", Button("Назад", ShowPersonalDates), 19);
        page.Children.Add(Text("По одному человеку в строке: имя и дата, например:", "Muted", 12));
        page.Children.Add(Text("Анна Петрова; 25.12.1990\nИван — 3 марта\nМама, 07.09", "Muted", 12));
        var input = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 140, MaxHeight = 220, Margin = new Thickness(0, 6, 0, 6),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top, MaxLength = 200000 };
        AutomationProperties.SetName(input, "Список дней рождения");
        page.Children.Add(input);
        var summary = Status(13);
        var lead = new CheckBox { Content = "Напомнить также за день до", IsChecked = false, Margin = new Thickness(0, 4, 0, 4) };
        var add = Button("Добавить", () => { }, true);
        add.IsEnabled = false;
        List<PersonalDateList.Entry> parsed = [];
        void Preview()
        {
            var (entries, problems) = PersonalDateList.Parse(input.Text, DateTime.Now.Year);
            parsed = entries;
            string text = entries.Count == 0 && problems.Count == 0 ? "" : $"Распознано: {entries.Count}" + (problems.Count > 0 ? $", не распознано: {problems.Count}" : "");
            if (problems.Count > 0)
                text += "\n" + string.Join("\n", problems.Take(5).Select(item => $"Строка {item.Line}: {item.Reason} — {item.Text}")) + (problems.Count > 5 ? "\n…" : "");
            summary.Text = text;
            add.IsEnabled = entries.Count > 0;
        }
        input.TextChanged += (_, _) => Preview();
        var open = Button("Открыть файл…", () =>
        {
            if (Choose("Текстовый список (*.txt;*.csv)|*.txt;*.csv|Все файлы (*.*)|*.*") is not { } file) return;
            if (new System.IO.FileInfo(file).Length > 1_000_000) throw new InvalidOperationException("Файл слишком большой для списка дат.");
            input.Text = System.IO.File.ReadAllText(file);
        });
        page.Children.Add(Actions(open));
        page.Children.Add(lead);
        page.Children.Add(summary);
        add.Click += (_, _) =>
        {
            try
            {
                var leads = lead.IsChecked == true ? new[] { 0, 1 } : new[] { 0 };
                var values = parsed.Select(entry => new PersonalDate(Guid.NewGuid().ToString("N"), entry.Name, "birthday", entry.Month, entry.Day,
                    entry.Year, 540, leads)).ToArray();
                int added = new PersonalDates(DataDirectory).AddMany(values);
                ShowPersonalDates();
                if (added < values.Length || added == 0)
                    MessageBox.Show(Host.Owner, added == 0 ? "Все эти люди уже есть в списке." : $"Добавлено: {added}. Остальные уже были в списке.", "Спутник");
            }
            catch (Exception error) when (error is InvalidOperationException or System.IO.IOException) { summary.Text = error.Message; }
        };
        page.Children.Add(Actions(add));
    }
    internal void EditPersonalDate(PersonalDate? existing)
    {
        Host.BeginEditor();
        var page = PageFields(existing is null ? "Новая дата" : "Изменить дату", Button("Назад", ShowPersonalDates), 19);
        var name = Input("Имя или название", existing?.Name ?? "", 120);
        var kinds = new[] { "birthday", "anniversary", "date" };
        var kind = new ComboBox { ItemsSource = new[] { "День рождения", "Годовщина", "Памятная дата" }, SelectedIndex = Array.IndexOf(kinds, existing?.Kind ?? "birthday") };
        var day = Input("День", (existing?.Day ?? DateTime.Today.Day).ToString(), 2);
        var month = Input("Месяц", (existing?.Month ?? DateTime.Today.Month).ToString(), 2);
        var year = Input("Год (необязательно)", existing?.Year?.ToString() ?? "", 4);
        var time = new TimePicker { Value = TimeSpan.FromMinutes(existing?.Minute ?? 540) };
        var leap = new ComboBox { ItemsSource = new[] { "28 февраля", "1 марта" }, SelectedIndex = existing?.LeapRule == "mar1" ? 1 : 0 };
        Field(page, "Имя или название", name); Field(page, "Тип", kind);
        Row(page, Labeled("День", day), Labeled("Месяц", month), Labeled("Год", year));
        Field(page, "Время уведомления", time);
        var leads = new[] { (0, "В день события"), (1, "За день"), (7, "За неделю") };
        var checks = leads.Select(item => new CheckBox { Content = item.Item2, IsChecked = existing?.LeadDays.Contains(item.Item1) ?? item.Item1 == 0, Margin = new Thickness(0, 3, 0, 3) }).ToArray();
        foreach (var check in checks) page.Children.Add(check);
        Field(page, "29 февраля в обычном году", leap);
        var error = Status(); page.Children.Add(error);
        page.Children.Add(Actions(Button("Сохранить", () =>
        {
            try
            {
                if (!int.TryParse(day.Text, out int d) || !int.TryParse(month.Text, out int m) ||
                    year.Text.Length > 0 && !int.TryParse(year.Text, out _) || !time.TryGetValue(out var t)) throw new InvalidOperationException("Проверьте день, месяц, год и время.");
                new PersonalDates(DataDirectory).Save(new(existing?.Id ?? Guid.NewGuid().ToString("N"), name.Text.Trim(), kinds[kind.SelectedIndex], m, d,
                    year.Text.Length == 0 ? null : int.Parse(year.Text), (int)t.TotalMinutes, leads.Where((_, i) => checks[i].IsChecked == true).Select(item => item.Item1).ToArray(), leap.SelectedIndex == 0 ? "feb28" : "mar1"));
                ShowPersonalDates();
            }
            catch (Exception ex) { error.Text = ex.Message; }
        }, true), Button(existing is null ? "Отмена" : "Удалить", () =>
        {
            if (existing is not null) new PersonalDates(DataDirectory).Delete(existing.Id); ShowPersonalDates();
        })));
    }
    private DateTime calendarDay = DateTime.Today;
    private string calendarMode = "day";
    private void ShowPersonalCalendar()
    {
        var page = ToolPage("Календарь");
        var picker = new DatePicker { SelectedDate = calendarDay, FirstDayOfWeek = DayOfWeek.Monday, Language = System.Windows.Markup.XmlLanguage.GetLanguage("ru-RU") };
        AutomationProperties.SetName(picker, "Дата календаря");
        picker.SelectedDateChanged += (_, _) => { if (picker.SelectedDate is { } day) { calendarDay = day; ShowPersonalCalendar(); } };
        var date = new DockPanel();
        var today = Button("Сегодня", () => { calendarDay = DateTime.Today; calendarMode = "day"; ShowPersonalCalendar(); });
        today.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(today, Dock.Right);
        date.Children.Add(today);
        date.Children.Add(picker);
        page.Children.Add(date);
        var periods = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        foreach (var (id, caption) in new[] { ("day", "День"), ("week", "Неделя"), ("month", "Месяц") })
        {
            var option = new RadioButton { Content = caption, IsChecked = calendarMode == id, GroupName = "calendarPeriod" };
            option.SetResourceReference(FrameworkElement.StyleProperty, "SputnikSegment");
            option.Checked += (_, _) => { calendarMode = id; ShowPersonalCalendar(); };
            periods.Children.Add(option);
        }
        var strip = new Border { Child = periods, Padding = new Thickness(3), CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 6, 0, 4) };
        strip.UseTheme(Border.BackgroundProperty, "Field");
        page.Children.Add(strip);
        DateTime start = calendarMode == "month" ? new DateTime(calendarDay.Year, calendarDay.Month, 1) : calendarMode == "week" ? calendarDay.AddDays(-((int)calendarDay.DayOfWeek + 6) % 7) : calendarDay;
        int count = calendarMode == "month" ? DateTime.DaysInMonth(start.Year, start.Month) : calendarMode == "week" ? 7 : 1;
        var reminders = (WorkspaceData()["reminders"] as JsonArray ?? new()).OfType<JsonObject>().Where(item => !ReminderScheduler.IsDone(item)).ToArray();
        var dates = new PersonalDates(DataDirectory).Load(); int total = 0;
        for (int i = 0; i < count; i++)
        {
            DateTime day = start.AddDays(i);
            var due = reminders.Where(item => ReminderScheduler.AsLocalTime(ReminderScheduler.Due(item))?.Date == day.Date).OrderBy(ReminderScheduler.Due).ToArray();
            var annual = dates.Where(item => item.InYear(day.Year) == day.Date).ToArray();
            if (due.Length + annual.Length == 0 && count > 1) continue;
            var label = Text(day.ToString("dddd, dd MMMM", CultureInfo.GetCultureInfo("ru-RU")), "Link", 13);
            label.FontWeight = FontWeights.SemiBold;
            label.Margin = new Thickness(0, 5, 0, 4);
            page.Children.Add(label);
            foreach (var item in due) Entry(page, Value(item, "title"), ReminderScheduler.AsLocalTime(ReminderScheduler.Due(item))?.ToString("HH:mm") ?? "", Button("Открыть", () => Host.Screen<RemindersScreen>().EditReminder(item)));
            foreach (var item in annual) Entry(page, item.Name, item.Kind == "birthday" ? "День рождения" : "Памятная дата", Button("Открыть", () => EditPersonalDate(item)));
            total += due.Length + annual.Length;
        }
        if (total == 0) page.Children.Add(new Border { Child = Text("На выбранный период событий нет.", "Muted", 13), Margin = new Thickness(0, 0, 0, 8) });
        page.Children.Add(Button("Добавить напоминание", () => Host.Screen<RemindersScreen>().EditReminder(new JsonObject { ["due"] = new DateTimeOffset(calendarDay.AddHours(9)).ToUnixTimeMilliseconds() })));
    }
    private void ShowNotificationSettings()
    {
        var page = ToolPage("Не беспокоить"); var settings = FeatureFiles.Object(DataDirectory, "notification-settings.json");
        var manual = new CheckBox { Content = "Не беспокоить сейчас", IsChecked = settings["manual"]?.GetValue<bool>() == true && (settings["until"] is null || settings["until"]!.GetValue<long>() > DateTimeOffset.Now.ToUnixTimeMilliseconds()) };
        var duration = new ComboBox { ItemsSource = new[] { "До выключения вручную", "На 1 час", "На 2 часа" }, SelectedIndex = 0 };
        var sound = new CheckBox { Content = "Звук напоминаний", IsChecked = settings["sound"]?.GetValue<bool>() != false };
        var schedule = new CheckBox { Content = "Тихие часы по расписанию", IsChecked = settings["schedule"]?.GetValue<bool>() == true };
        var start = new TimePicker { Value = TimeSpan.FromMinutes(settings["start"]?.GetValue<int>() ?? 1320) };
        var end = new TimePicker { Value = TimeSpan.FromMinutes(settings["end"]?.GetValue<int>() ?? 540) };
        foreach (var toggle in new[] { manual, sound, schedule })
        {
            toggle.SetResourceReference(FrameworkElement.StyleProperty, "SputnikSettingsToggle");
            toggle.MinHeight = 36;
            toggle.Margin = new Thickness(0, 0, 0, 5);
        }
        var summary = Text(NotificationSettings.IsQuiet(DataDirectory, DateTimeOffset.Now) ? "Уведомления отложены до окончания тихих часов." : "Уведомления включены.", "Muted", 12);
        summary.Margin = new Thickness(0, 0, 0, 6);
        page.Children.Add(summary);
        page.Children.Add(manual); Field(page, "Продолжительность", duration); page.Children.Add(sound); page.Children.Add(schedule);
        Row(page, Labeled("С", start), Labeled("До", end));
        var labels = new[] { "Вс", "Пн", "Вт", "Ср", "Чт", "Пт", "Сб" };
        var days = Enumerable.Range(0, 7).Select(i => new CheckBox { Content = labels[i], IsChecked = (settings["days"] as JsonArray)?.Any(v => v!.GetValue<int>() == i) ?? true,
            Padding = new Thickness(1, 4, 1, 4), Margin = new Thickness(1, 0, 1, 0) }).ToArray();
        var week = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(0, 2, 0, 5) };
        // Monday first in the UI. Keep DayOfWeek's Sunday-first storage order.
        foreach (int i in new[] { 1, 2, 3, 4, 5, 6, 0 })
        {
            days[i].SetResourceReference(FrameworkElement.StyleProperty, "SputnikSegment");
            var name = CultureInfo.GetCultureInfo("ru-RU").DateTimeFormat.GetDayName((DayOfWeek)i);
            days[i].ToolTip = name;
            AutomationProperties.SetName(days[i], name);
            week.Children.Add(days[i]);
        }
        page.Children.Add(week);
        var hint = Text("Выберите дни начала тихих часов. Напоминания появятся после их окончания.", "Muted", 12);
        hint.Margin = new Thickness(0, 0, 0, 6);
        page.Children.Add(hint);
        var status = Status(); page.Children.Add(status);
        page.Children.Add(Button("Сохранить", () =>
        {
            if (!start.TryGetValue(out var s) || !end.TryGetValue(out var e)) { status.Text = "Проверьте время."; return; }
            FeatureFiles.Write(DataDirectory, "notification-settings.json", new JsonObject { ["manual"] = manual.IsChecked == true,
                ["until"] = duration.SelectedIndex == 0 ? null : JsonValue.Create(DateTimeOffset.Now.AddHours(duration.SelectedIndex).ToUnixTimeMilliseconds()),
                ["sound"] = sound.IsChecked == true, ["schedule"] = schedule.IsChecked == true, ["start"] = (int)s.TotalMinutes, ["end"] = (int)e.TotalMinutes,
                ["days"] = new JsonArray(Enumerable.Range(0, 7).Where(i => days[i].IsChecked == true).Select(i => (JsonNode?)JsonValue.Create(i)).ToArray()) });
            ShowNotificationSettings();
        }, true));
    }
}
