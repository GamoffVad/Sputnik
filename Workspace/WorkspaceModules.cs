using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;
using static Sputnik.WorkspaceControls;

namespace Sputnik;

internal sealed class ModulesScreen(IWorkspaceHost host) : ToolScreen(host)
{
    public override void Show(string id)
    {
        if (id == "sync") ShowSync(); else ShowModules();
    }


    private void ShowSync()
    {
        var page = ToolPage("Синхронизация");
        var sync = new FolderSync(DataDirectory);
        var config = sync.Configuration;
        var server = SftpSettings.From(config);
        page.Children.Add(Text("Передаются заметки, избранное, даты, напоминания и задачи. Питомцы, чат, API-ключи и горячие клавиши остаются на этом компьютере.", "Muted", 12));
        var enabled = new CheckBox { Content = "Включить синхронизацию", IsChecked = config["enabled"]?.GetValue<bool>() == true, Margin = new Thickness(0, 10, 0, 6) };
        page.Children.Add(enabled);
        var viaServer = new RadioButton { Content = "Сервер (SFTP)", IsChecked = server is not null, GroupName = "syncMode", Margin = new Thickness(0, 4, 14, 4) };
        var github = GitHubSettings.From(config);
        var viaGitHub = new RadioButton { Content = "GitHub", IsChecked = github is not null, GroupName = "syncMode", Margin = new Thickness(0, 4, 14, 4) };
        var viaFolder = new RadioButton { Content = "Общая папка", IsChecked = server is null && github is null, GroupName = "syncMode", Margin = new Thickness(0, 4, 0, 4) };
        page.Children.Add(new WrapPanel { Children = { viaServer, viaGitHub, viaFolder } });

        var serverBox = new StackPanel();
        serverBox.Children.Add(Text("Укажите сервер, логин и пароль, а также папку на сервере, где будут лежать данные приложения. Папка создаётся автоматически. Сервер должен принимать SSH (SFTP), на Ubuntu это обычно уже включено.", "Muted", 12));
        var host = Input("Адрес сервера", server?.Host ?? "", 253);
        var port = Input("Порт", (server?.Port ?? 22).ToString(), 5);
        var user = Input("Логин", server?.User ?? "", 100);
        var password = new SecretBox("Пароль", server?.Password ?? "", 200);
        var remote = Input("Папка на сервере", server?.Remote ?? "", 500);
        Field(serverBox, "Адрес сервера", host);
        Field(serverBox, "Порт (обычно 22)", port);
        Field(serverBox, "Логин", user);
        Field(serverBox, "Пароль", password);
        Field(serverBox, "Папка на сервере (например /home/user/sputnik)", remote);
        string fingerprint = server?.Fingerprint ?? "";

        var gitBox = new StackPanel();
        gitBox.Children.Add(Text("Заметки хранятся в вашем репозитории на GitHub. 1) Создайте токен: GitHub → Settings → Developer settings → Fine-grained tokens, доступ к репозиториям и право Contents: Read and write (для создания репозитория из приложения нужен классический токен со scope repo). 2) Вставьте токен и нажмите «Загрузить мои репозитории». 3) Выберите репозиторий или создайте новый приватный.", "Muted", 12));
        var token = new SecretBox("Токен GitHub", github?.Token ?? "", 300);
        Field(gitBox, "Токен доступа GitHub", token);
        var repo = new ComboBox { IsEditable = true, Text = github?.Repo ?? "", MinHeight = 28 };
        AutomationProperties.SetName(repo, "Репозиторий");
        Field(gitBox, "Репозиторий (владелец/название)", repo);
        var repoStatus = Status();
        bool loading = false;
        async Task LoadRepos()
        {
            if (loading || token.Password.Trim().Length == 0) return;
            loading = true;
            try
            {
                repoStatus.Text = "Загрузка…";
                string[] names = await Task.Run(() => new GitHubSettings("", "", "", token.Password).ListRepos());
                string current = repo.Text;
                repo.Items.Clear();
                foreach (string name in names) repo.Items.Add(name);
                repo.Text = current;
                repoStatus.Text = names.Length == 0
                    ? "Репозиториев с правом записи не найдено. Создайте новый или проверьте права токена."
                    : "Найдено репозиториев: " + names.Length + ". Выберите нужный из списка.";
            }
            catch (Exception error) { repoStatus.Text = error.Message; }
            finally { loading = false; }
        }
        token.LostFocusSecret += async (_, _) => { if (repo.Items.Count == 0) await LoadRepos(); };
        repo.DropDownOpened += async (_, _) => { if (repo.Items.Count == 0) await LoadRepos(); };
        gitBox.Children.Add(Actions(
            AsyncButton("Загрузить мои репозитории", LoadRepos),
            AsyncButton("Создать приватный репозиторий", async () =>
            {
                try
                {
                    repoStatus.Text = "Создание…";
                    string created = await Task.Run(() => new GitHubSettings("", "", "", token.Password).CreateRepo("sputnik-data"));
                    repo.Items.Insert(0, created);
                    repo.Text = created;
                    repoStatus.Text = "Создан приватный репозиторий " + created + ".";
                }
                catch (Exception error) { repoStatus.Text = error.Message; }
            })));
        gitBox.Children.Add(repoStatus);
        var folderBox = new StackPanel();
        folderBox.Children.Add(Text("Выберите одну папку на обоих компьютерах: сетевую или папку облачного клиента.", "Muted", 12));
        var folder = Input("Общая папка", server is null && github is null ? config["folder"]?.ToString() ?? "" : "", 2000);
        Field(folderBox, "Папка", folder);
        folderBox.Children.Add(Button("Выбрать папку…", () =>
        {
#if NETFRAMEWORK
            var picker=new OpenFileDialog{Title="Выберите файл в общей папке",CheckFileExists=false,FileName="Общая папка"};
            if(picker.ShowDialog(Host.Owner)==true)folder.Text=System.IO.Path.GetDirectoryName(picker.FileName)!;
#else
            var picker = new OpenFolderDialog { Title = "Общая папка Спутника", Multiselect = false };
            if (picker.ShowDialog(Host.Owner) == true)
                folder.Text = picker.FolderName;
#endif
        }));
        void Mode() { serverBox.Visibility = viaServer.IsChecked == true ? Visibility.Visible : Visibility.Collapsed; gitBox.Visibility = viaGitHub.IsChecked == true ? Visibility.Visible : Visibility.Collapsed; folderBox.Visibility = viaFolder.IsChecked == true ? Visibility.Visible : Visibility.Collapsed; }
        viaServer.Click += (_, _) => Mode();
        viaFolder.Click += (_, _) => Mode();
        viaGitHub.Click += (_, _) => Mode();
        Mode();
        page.Children.Add(serverBox);
        page.Children.Add(gitBox);
        page.Children.Add(folderBox);

        var status = Status();
        status.Text = FeatureFiles.Object(DataDirectory, "sync-status.json")[sync.Active]?.ToString() ?? "Синхронизация ещё не выполнялась.";
        page.Children.Add(status);
        SftpSettings Current()
        {
            if (!int.TryParse(port.Text.Trim(), out int number)) number = 0;
            string address = host.Text.Trim();
            if (server is not null && fingerprint == server.Fingerprint && (server.Host != address || server.Port != number)) fingerprint = "";
            return new SftpSettings(address, number, user.Text.Trim(), password.Password, remote.Text.Trim(), fingerprint);
        }
        void Save()
        {
            if (viaGitHub.IsChecked == true) sync.ConfigureGitHub(new GitHubSettings(repo.Text.Trim(), github?.Branch ?? "", github?.Folder ?? "", token.Password), enabled.IsChecked == true);
            else if (viaServer.IsChecked == true) sync.ConfigureServer(Current(), enabled.IsChecked == true);
            else sync.Configure(folder.Text, enabled.IsChecked == true);
            status.Text = "Настройки сохранены.";
        }
        var test = AsyncButton("Проверить подключение", async () =>
        {
            try
            {
                var settings = Current();
                if (viaGitHub.IsChecked == true)
                {
                    status.Text = "Подключение…";
                    var hub = new GitHubSettings(repo.Text.Trim(), github?.Branch ?? "", github?.Folder ?? "", token.Password);
                    status.Text = await Task.Run(hub.Test);
                    return;
                }
                if (viaServer.IsChecked != true) { status.Text = "Для общей папки проверка не нужна."; return; }
                if (server is not null && (server.Host != settings.Host || server.Port != settings.Port)) settings = settings with { Fingerprint = "" };
                status.Text = "Подключение…";
                string found = "";
                string message = await Task.Run(() => SftpSync.Test(settings, out found));
                if (settings.Fingerprint.Length == 0 && found.Length > 0)
                {
                    var answer = MessageBox.Show(Host.Owner, "Это первое подключение к серверу " + settings.Host + ".\n\nОтпечаток ключа сервера:\nSHA256:" + found +
                        "\n\nДоверять этому серверу? Если отпечаток не совпадает с тем, что показывает ваш сервер, нажмите «Нет».",
                        "Спутник", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (answer != MessageBoxResult.Yes) { status.Text = "Подключение отменено."; return; }
                    fingerprint = found;
                }
                status.Text = message;
            }
            catch (Exception error) { status.Text = error.Message; }
        });
        page.Children.Add(Actions(Button("Сохранить", Save, true), test, AsyncButton("Синхронизировать сейчас", async () =>
        {
            try
            {
                Save();
                status.Text = "Синхронизация…";
                status.Text = Desktop is { } app ? await app.SyncNow() : "Для синхронизации запустите установленное приложение.";
            }
            catch (Exception error) { status.Text = error.Message; }
        })));
        page.Children.Add(Text("Изменения проверяются раз в минуту. При одновременном редактировании сохраняется копия с пометкой «конфликт». Удаления запоминаются для офлайн-компьютеров. Пароль хранится на этом компьютере в зашифрованном виде и доступен только вашей учётной записи Windows. Файлы на сервере читаемые (JSON): ограничьте доступ к папке.", "Muted", 12));
        page.Children.Add(Button("Открыть резервные копии синхронизации", () =>
        {
            string path = System.IO.Path.Combine(DataDirectory, "sync-backups");
            System.IO.Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true });
        }));
    }
    private void ShowModules()
    {
        var page = ToolPage("Модули");
        var settings = FeatureFiles.Object(DataDirectory, "modules.json");
        page.Children.Add(Text("Включите нужные модули. Погода обращается к Open-Meteo только после включения и выбора города.", "Muted", 12));
        void Toggle(string key, string title)
        {
            var check = new CheckBox { Content = title, IsChecked = settings[key]?.GetValue<bool>() == true, Margin = new Thickness(0, 6, 0, 6) };
            check.Click += (_, _) => { try { var current = FeatureFiles.Object(DataDirectory, "modules.json"); current[key] = check.IsChecked == true; FeatureFiles.Write(DataDirectory, "modules.json", current); ShowModules(); } catch (Exception error) { ShowError(error); } };
            page.Children.Add(check);
        }
        Toggle("weather", "Погода");
        if (settings["weather"]?.GetValue<bool>() == true)
            BuildWeather(page, settings);
        Toggle("calendar", "Ближайшие события");
        if (settings["calendar"]?.GetValue<bool>() == true)
        {
            var next = (WorkspaceData()["reminders"] as JsonArray ?? new()).OfType<JsonObject>().Where(i => !ReminderScheduler.IsDone(i)).OrderBy(ReminderScheduler.Due).Take(5).ToArray();
            foreach (var item in next)
                Entry(page, Value(item, "title"), ReminderScheduler.AsLocalTime(ReminderScheduler.Due(item))?.ToString("g") ?? "", Button("Открыть", () => Host.Screen<RemindersScreen>().EditReminder(item)));
            foreach (var item in new PersonalDates(DataDirectory).Load().OrderBy(d => d.Next(DateTime.Today)).Take(3))
                Entry(page, item.Name, item.Next(DateTime.Today).ToString("dd.MM"), Button("Открыть", () => Host.Screen<ToolsScreen>().EditPersonalDate(item)));
            page.Children.Add(Button("Весь календарь", () => NavigateTool("calendar")));
        }
        Toggle("tasks", "Задачи");
        if (settings["tasks"]?.GetValue<bool>() == true)
        {
            var manager = new PersonalTasks(DataDirectory);
            var input = Input("Новая задача", max: 200);
            Field(page, "Новая задача", input);
            page.Children.Add(Button("Добавить задачу", () => { manager.Add(input.Text); ShowModules(); }, true));
            foreach (var item in manager.Load().OrderBy(i => i!["done"]!.GetValue<bool>()))
            {
                string id = item!["id"]!.ToString();
                Entry(page, item["title"]!.ToString(), item["done"]!.GetValue<bool>() ? "Выполнено" : "В работе",
                    Button(item["done"]!.GetValue<bool>() ? "Вернуть" : "Готово", () => { manager.Change(id); ShowModules(); }), Button("Удалить", () => { manager.Change(id, true); ShowModules(); }));
            }
        }
    }
    private void BuildWeather(StackPanel page, JsonObject settings)
    {
        var city = Input("Город для погоды", "", 120);
        Field(page, "Поиск города", city);
        var results = new StackPanel();
        var status = Status();
        page.Children.Add(status);
        page.Children.Add(AsyncButton("Найти город", async () =>
        {
            status.Text = "Поиск…";
            results.Children.Clear();
            try
            {
                var found = await new WeatherModule(DataDirectory).Search(city.Text);
                if (!page.IsLoaded)
                    return;
                status.Text = found.Length == 0 ? "Город не найден. Уточните название." : "Выберите город:";
                foreach (var option in found)
                    results.Children.Add(Button(option.Name, () =>
                {
                    var value = FeatureFiles.Object(DataDirectory, "modules.json");
                    value["city"] = new JsonObject { ["name"] = option.Name, ["latitude"] = option.Latitude, ["longitude"] = option.Longitude };
                    FeatureFiles.Write(DataDirectory, "modules.json", value);
                    ShowModules();
                }));
            }
            catch (Exception error) { status.Text = error.Message; }
        }));
        page.Children.Add(results);
        if (settings["city"] is not JsonObject selected)
            return;
        page.Children.Add(Text(selected["name"]!.ToString(), "Accent", 15));
        var weather = Text("Загрузка погоды…");
        page.Children.Add(weather);
        async Task Update(bool force)
        {
            try
            {
                var reading = await new WeatherModule(DataDirectory).Read(force);
                if (!page.IsLoaded)
                    return;
                weather.Text = reading is null ? "Выберите город." : $"{reading.Temperature:+0.#;-0.#;0} °C · {WeatherModule.Description(reading.Code)}\nВетер {reading.Wind:0.#} м/с\nОбновлено {reading.Updated.LocalDateTime:dd.MM HH:mm}" + (reading.Status.Length > 0 ? "\n" + reading.Status : "");
            }
            catch (Exception error) { weather.Text = error.Message; }
        }
        page.Children.Add(AsyncButton("Обновить погоду", () => Update(true)));
        page.Children.Add(Button("Данные Open-Meteo", () => Process.Start(new ProcessStartInfo("https://open-meteo.com/") { UseShellExecute = true })));
        page.Loaded += async (_, _) => await Update(false);
    }
}
