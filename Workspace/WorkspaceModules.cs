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
        var github = GitHubSettings.From(config);
        var data = FeatureFiles.Object(DataDirectory, "sync-status.json");

        void Refit() => Host.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() => FitHeight(page)));
        void Open(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        void Notify(string text, bool failed) => MessageBox.Show(Host.Owner, text, "Спутник", MessageBoxButton.OK, failed ? MessageBoxImage.Warning : MessageBoxImage.Information);

        // Compact status card: title + switch on the first line, status + sync button on the second.
        var enabled = new CheckBox { IsChecked = config["enabled"]?.GetValue<bool>() == true, MinHeight = 36 };
        AutomationProperties.SetName(enabled, "Автоматическая синхронизация");
        enabled.SetResourceReference(FrameworkElement.StyleProperty, "SputnikSettingsToggle");
        var headline = Text("", size: 13);
        headline.FontWeight = FontWeights.SemiBold;
        headline.VerticalAlignment = VerticalAlignment.Center;
        enabled.Content = headline;
        var status = Status();
        status.TextWrapping = TextWrapping.Wrap;
        status.VerticalAlignment = VerticalAlignment.Center;
        status.Text = data[sync.Active]?.ToString() ?? "Синхронизация ещё не выполнялась.";
        void Headline() => headline.Text = enabled.IsChecked == true ? "Синхронизация включена" : "Синхронизация выключена";
        Headline();
        Action save = () => { };
        var syncNow = AsyncButton("Синхронизировать", async () =>
        {
            try
            {
                save();
                status.Text = "Синхронизация…";
                status.Text = Desktop is { } app ? await app.SyncNow() : "Для синхронизации запустите установленное приложение.";
            }
            catch (Exception error) { status.Text = error.Message; Notify(error.Message, true); }
        }, true);
        var helpTip = new TextBlock
        {
            Text = "Заметки, избранное, даты, напоминания и задачи появятся на всех ваших компьютерах. Питомцы, чат, ключи и горячие клавиши остаются на этом.\n\n• Изменения проверяются раз в минуту.\n• При одновременном редактировании сохраняется копия с пометкой «конфликт».\n• Удаления запоминаются для компьютеров, которые были выключены.\n• Перед каждым применением чужих изменений делается резервная копия.\n• Токен, пароль и ключ хранятся зашифрованно и доступны только вашей учётной записи Windows.\n\nGitHub: данные лежат в вашем приватном репозитории; токен нужен только этому приложению.\nСервер: подойдёт любой сервер с SSH, папка создаётся автоматически.\nПапка: выберите одну и ту же папку на обоих компьютерах (сетевую или облачную).",
            TextWrapping = TextWrapping.Wrap, MaxWidth = 340, FontSize = 12
        };
        var help = new Button
        {
            Content = "?", Width = 26, Height = 26, MinHeight = 26, Padding = new Thickness(0), FontWeight = FontWeights.SemiBold,
            ToolTip = new ToolTip { Content = helpTip }, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center
        };
        System.Windows.Controls.ToolTipService.SetInitialShowDelay(help, 100);
        System.Windows.Controls.ToolTipService.SetShowDuration(help, 60000);
        AutomationProperties.SetName(help, "Как это работает");
        AutomationProperties.SetHelpText(help, helpTip.Text);
        help.Click += (_, _) => { var tip = (ToolTip)help.ToolTip; tip.PlacementTarget = help; tip.IsOpen = !tip.IsOpen; };
        var title = new DockPanel();
        DockPanel.SetDock(help, Dock.Left);
        title.Children.Add(help);
        title.Children.Add(enabled);
        var cardGrid = new Grid();
        cardGrid.ColumnDefinitions.Add(new ColumnDefinition());
        cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        syncNow.Margin = new Thickness(10, 6, 0, 0);
        Grid.SetColumnSpan(title, 2);
        Grid.SetRow(status, 1);
        Grid.SetRow(syncNow, 1);
        Grid.SetColumn(syncNow, 1);
        cardGrid.Children.Add(title);
        cardGrid.Children.Add(status);
        cardGrid.Children.Add(syncNow);
        var card = new Border { Child = cardGrid, Padding = new Thickness(10, 7, 10, 8), CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 0, 8) };
        card.UseTheme(Border.BackgroundProperty, "Field");
        page.Children.Add(card);

        // ── Step 1: where to keep the data ───────────────────────────────────────────
        RadioButton Choice(string text, bool on)
        {
            var radio = new RadioButton { Content = text, IsChecked = on, GroupName = "syncMode", Margin = new Thickness(1, 0, 1, 0), Padding = new Thickness(2, 5, 2, 5) };
            radio.SetResourceReference(FrameworkElement.StyleProperty, "SputnikSegment");
            return radio;
        }
        var viaGitHub = Choice("GitHub", github is not null);
        var viaServer = Choice("Мой сервер", server is not null);
        var viaFolder = Choice("Папка", server is null && github is null);
        var strip = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        strip.Children.Add(viaGitHub);
        strip.Children.Add(viaServer);
        strip.Children.Add(viaFolder);
        var stripFrame = new Border { Child = strip, Padding = new Thickness(3), CornerRadius = new CornerRadius(9) };
        stripFrame.UseTheme(Border.BackgroundProperty, "Field");
        page.Children.Add(stripFrame);
        var about = Text("", "Muted", 12);

        // ── Step 2: connection details for the chosen place ──────────────────────────

        var gitBox = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        gitBox.Children.Add(Actions(
            Button("① Создать токен на GitHub", () => Open("https://github.com/settings/tokens/new?scopes=repo&description=Sputnik"))));
        var token = new SecretBox("Токен GitHub", github?.Token ?? "", 300);
        Field(gitBox, "② Вставьте токен", token);
        var repo = new ComboBox { IsEditable = true, Text = github?.Repo ?? "", MinHeight = 28 };
        AutomationProperties.SetName(repo, "Репозиторий");
        Field(gitBox, "③ Выберите репозиторий или создайте новый", repo);
        var repoStatus = Status();
        bool loading = false;
        string loadedFor = "";
        async Task LoadRepos()
        {
            string secret = token.Password.Trim();
            if (loading) return;
            if (secret.Length == 0) { repoStatus.Text = "Сначала вставьте токен."; return; }
            loading = true;
            try
            {
                repoStatus.Text = "Загрузка…";
                string[] names = await Task.Run(() => new GitHubSettings("", "", "", secret).ListRepos());
                loadedFor = secret;
                string current = repo.Text;
                repo.Items.Clear();
                foreach (string name in names) repo.Items.Add(name);
                repo.Text = current;
                repoStatus.Text = names.Length == 0
                    ? "Репозиториев с правом записи не найдено. Создайте новый или проверьте права токена."
                    : "Найдено репозиториев: " + names.Length + ". Выберите нужный в списке.";
            }
            catch (Exception error) { repoStatus.Text = error.Message; }
            finally { loading = false; }
        }
        token.LostFocusSecret += async (_, _) => { if (token.Password.Trim() != loadedFor) await LoadRepos(); };
        repo.DropDownOpened += async (_, _) => { if (token.Password.Trim() != loadedFor) await LoadRepos(); };
        gitBox.Children.Add(Actions(
            AsyncButton("Создать приватный репозиторий", async () =>
            {
                try
                {
                    repoStatus.Text = "Создание…";
                    string secret = token.Password.Trim();
                    string created = await Task.Run(() => new GitHubSettings("", "", "", secret).CreateRepo("sputnik-data"));
                    repo.Items.Insert(0, created);
                    repo.Text = created;
                    repoStatus.Text = "Репозиторий " + created + " готов. Нажмите «Сохранить».";
                }
                catch (Exception error) { repoStatus.Text = error.Message; }
            })));
        gitBox.Children.Add(repoStatus);

        var serverBox = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        var host = Input("Адрес сервера", server?.Host ?? "", 253);
        var port = Input("Порт", (server?.Port ?? 22).ToString(), 5);
        var user = Input("Логин", server?.User ?? "", 100);
        var password = new SecretBox("Пароль", server?.Password ?? "", 200);
        var remote = Input("Папка на сервере", server?.Remote ?? "", 500);
        var hostRow = new Grid();
        hostRow.ColumnDefinitions.Add(new ColumnDefinition());
        hostRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        var hostField = Labeled("Адрес сервера", host);
        hostField.Margin = new Thickness(0, 0, 8, 5);
        var portField = Labeled("Порт", port);
        Grid.SetColumn(portField, 1);
        hostRow.Children.Add(hostField);
        hostRow.Children.Add(portField);
        serverBox.Children.Add(hostRow);
        string fingerprint = server?.Fingerprint ?? "";
        string keyPem = server?.Key ?? "", pubKey = server?.PublicKey ?? "";
        RadioButton AuthChoice(string text, bool on)
        {
            var radio = new RadioButton { Content = text, IsChecked = on, GroupName = "syncAuth", Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(10, 5, 10, 5) };
            radio.SetResourceReference(FrameworkElement.StyleProperty, "SputnikSegment");
            return radio;
        }
        var viaPassword = AuthChoice("Пароль", keyPem.Length == 0);
        var viaKey = AuthChoice("SSH-ключ", keyPem.Length > 0);
        var authStrip = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        authStrip.Children.Add(viaPassword);
        authStrip.Children.Add(viaKey);
        var authFrame = new Border { Child = authStrip, Padding = new Thickness(3), CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 2, 0, 6) };
        authFrame.UseTheme(Border.BackgroundProperty, "Field");
        serverBox.Children.Add(authFrame);
        var credRow = new Grid();
        credRow.ColumnDefinitions.Add(new ColumnDefinition());
        credRow.ColumnDefinitions.Add(new ColumnDefinition());
        var loginField = Labeled("Логин", user);
        var passwordBox = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
        Field(passwordBox, "Пароль", password);
        Grid.SetColumn(passwordBox, 1);
        credRow.Children.Add(loginField);
        credRow.Children.Add(passwordBox);
        serverBox.Children.Add(credRow);
        var keyBox = new StackPanel();
        keyBox.Children.Add(Text("Введите пароль сервера один раз: приложение создаст ключ, добавит его на сервер и дальше войдёт без пароля.", "Muted", 12));
        var keyStatus = Text("", "Muted", 12);
        keyStatus.Margin = new Thickness(0, 4, 0, 0);
        var commandBox = new StackPanel();
        var command = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MinHeight = 60 };
        AutomationProperties.SetName(command, "Команда для сервера");
        Field(commandBox, "Выполните один раз на сервере (вставьте в терминал SSH)", command);
        commandBox.Children.Add(Button("Копировать команду", () => { Clipboard.SetText(command.Text); keyStatus.Text = "Команда скопирована. Вставьте её в терминал на сервере."; }));
        void KeyView()
        {
            keyStatus.Text = keyPem.Length == 0 ? "Ключ ещё не создан." : "Ключ готов и хранится на этом компьютере зашифрованно.";
            commandBox.Visibility = pubKey.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            command.Text = pubKey.Length > 0 ? SshKeys.InstallCommand(pubKey) : "";
        }
        var oncePassword = new SecretBox("Пароль сервера (один раз)", "", 200);
        Field(keyBox, "Пароль сервера (нужен один раз, не сохраняется)", oncePassword);
        keyBox.Children.Add(Actions(
            AsyncButton("Создать ключ и добавить на сервер", async () =>
            {
                try
                {
                    string address = host.Text.Trim(), login = user.Text.Trim(), secret = oncePassword.Password;
                    if (!int.TryParse(port.Text.Trim(), out int number) || number is < 1 or > 65535 || address.Length == 0 || login.Length == 0)
                    { keyStatus.Text = "Сначала укажите адрес сервера, порт и логин."; return; }
                    if (secret.Length == 0) { keyStatus.Text = "Введите пароль сервера. Он нужен один раз и не сохраняется."; return; }
                    keyStatus.Text = "Проверка сервера…";
                    string known = server is not null && server.Host == address && server.Port == number ? fingerprint : "";
                    string seen = await Task.Run(() => SftpKeyInstall.ProbeFingerprint(address, number));
                    if (known != seen)
                    {
                        var answer = MessageBox.Show(Host.Owner, "Это первое подключение к серверу " + address + ".\n\nОтпечаток ключа сервера:\nSHA256:" + seen +
                            "\n\nДоверять этому серверу? Если отпечаток не совпадает с тем, что показывает ваш сервер, нажмите «Нет».",
                            "Спутник", MessageBoxButton.YesNo, MessageBoxImage.Question);
                        if (answer != MessageBoxResult.Yes) { keyStatus.Text = "Отменено."; return; }
                    }
                    keyStatus.Text = "Создание ключа…";
                    var (created, publicLine) = await Task.Run(SshKeys.Generate);
                    keyStatus.Text = "Добавление ключа на сервер…";
                    await Task.Run(() => SftpKeyInstall.Install(address, number, login, secret, seen, publicLine));
                    keyPem = created;
                    pubKey = publicLine;
                    fingerprint = seen;
                    oncePassword.Password = "";
                    KeyView();
                    commandBox.Visibility = Visibility.Collapsed;
                    keyStatus.Text = "Готово: ключ создан и добавлен на сервер. Нажмите «Сохранить» и «Проверить подключение».";
                }
                catch (Exception error) { keyStatus.Text = error.Message; }
            }, true),
            AsyncButton("Вручную", async () =>
            {
                try
                {
                    keyStatus.Text = "Создание ключа…";
                    var (created, publicLine) = await Task.Run(SshKeys.Generate);
                    keyPem = created;
                    pubKey = publicLine;
                    KeyView();
                    keyStatus.Text = "Ключ создан. Добавьте его на сервер командой ниже, затем нажмите «Проверить подключение».";
                }
                catch (Exception error) { keyStatus.Text = error.Message; }
            }),
            Button("Из файла…", () =>
            {
                var picker = new OpenFileDialog { Title = "Закрытый SSH-ключ (например id_rsa или id_ed25519)", CheckFileExists = true };
                if (picker.ShowDialog(Host.Owner) != true) return;
                string pem = System.IO.File.ReadAllText(picker.FileName);
                SshKeys.Validate(pem);
                keyPem = pem;
                pubKey = "";
                KeyView();
                keyStatus.Text = "Ключ загружен из файла. Его открытая часть уже должна быть на сервере.";
            })));
        keyBox.Children.Add(keyStatus);
        keyBox.Children.Add(commandBox);
        KeyView();
        serverBox.Children.Add(keyBox);
        void Auth()
        {
            passwordBox.Visibility = viaPassword.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            Grid.SetColumnSpan(loginField, viaKey.IsChecked == true ? 2 : 1);
            keyBox.Visibility = viaKey.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        }
        viaPassword.Click += (_, _) => { Auth(); Refit(); };
        viaKey.Click += (_, _) => { Auth(); Refit(); };
        Auth();
        var browseSlot = new ContentControl { Margin = new Thickness(6, 0, 0, 0) };
        var remoteRow = new DockPanel();
        DockPanel.SetDock(browseSlot, Dock.Right);
        remoteRow.Children.Add(browseSlot);
        remoteRow.Children.Add(remote);
        Field(serverBox, "Папка на сервере, например /home/user/sputnik", remoteRow);

        var folderBox = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        folderBox.Children.Add(Text("Одна и та же папка на обоих компьютерах: сетевая или папка облачного клиента.", "Muted", 12));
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
        void Mode()
        {
            gitBox.Visibility = viaGitHub.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            serverBox.Visibility = viaServer.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            folderBox.Visibility = viaFolder.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            about.Text = viaGitHub.IsChecked == true ? "Данные лежат в вашем приватном репозитории на GitHub. Сервер не нужен."
                : viaServer.IsChecked == true ? "Данные лежат в папке на вашем сервере. Пароль хранится на этом компьютере зашифрованно."
                : "Данные лежат в обычной папке, которую видят оба компьютера.";
        }
        viaGitHub.Click += (_, _) => { Mode(); Refit(); };
        viaServer.Click += (_, _) => { Mode(); Refit(); };
        viaFolder.Click += (_, _) => { Mode(); Refit(); };
        Mode();
        page.Children.Add(gitBox);
        page.Children.Add(serverBox);
        page.Children.Add(folderBox);

        SftpSettings Current()
        {
            if (!int.TryParse(port.Text.Trim(), out int number)) number = 0;
            string address = host.Text.Trim();
            if (server is not null && fingerprint == server.Fingerprint && (server.Host != address || server.Port != number)) fingerprint = "";
            bool useKey = viaKey.IsChecked == true;
            return new SftpSettings(address, number, user.Text.Trim(), useKey ? "" : password.Password, remote.Text.Trim(), fingerprint, useKey ? keyPem : "", useKey ? pubKey : "");
        }
        browseSlot.Content = AsyncButton("Обзор…", async () =>
        {
            try
            {
                string address = host.Text.Trim();
                if (!int.TryParse(port.Text.Trim(), out int number) || address.Length == 0 || user.Text.Trim().Length == 0)
                { status.Text = "Сначала укажите адрес сервера, порт и логин."; return; }
                var settings = Current();
                if (settings.Key.Length == 0 && settings.Password.Length == 0) throw new InvalidOperationException("Укажите пароль или создайте SSH-ключ.");
                if (settings.Fingerprint.Length == 0)
                {
                    status.Text = "Проверка сервера…";
                    string seen = await Task.Run(() => SftpKeyInstall.ProbeFingerprint(address, number));
                    var answer = MessageBox.Show(Host.Owner, "Это первое подключение к серверу " + address + ".\n\nОтпечаток ключа сервера:\nSHA256:" + seen +
                        "\n\nДоверять этому серверу? Если отпечаток не совпадает с тем, что показывает ваш сервер, нажмите «Нет».",
                        "Спутник", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (answer != MessageBoxResult.Yes) { status.Text = "Отменено."; return; }
                    fingerprint = seen;
                    settings = settings with { Fingerprint = seen };
                }
                status.Text = "Подключение…";
                var dialog = new ServerFolderDialog(Host.Owner, settings, remote.Text);
                status.Text = "";
                if (dialog.ShowDialog() == true) { remote.Text = dialog.SelectedPath; status.Text = "Выбрана папка на сервере: " + dialog.SelectedPath; }
            }
            catch (Exception error) { status.Text = error.Message; }
        });
        GitHubSettings CurrentHub() => new(repo.Text.Trim(), github?.Branch ?? "", github?.Folder ?? "", token.Password);
        void Save()
        {
            if (viaGitHub.IsChecked == true) sync.ConfigureGitHub(CurrentHub(), enabled.IsChecked == true);
            else if (viaServer.IsChecked == true) sync.ConfigureServer(Current(), enabled.IsChecked == true);
            else sync.Configure(folder.Text, enabled.IsChecked == true);
            Headline();
        }
        save = Save;
        enabled.Click += (_, _) =>
        {
            try { Save(); status.Text = enabled.IsChecked == true ? "Включено. Нажмите «Синхронизировать» или подождите минуту." : "Выключено."; }
            catch (Exception error)
            {
                enabled.IsChecked = false;
                Headline();
                status.Text = error.Message;
            }
        };
        var test = AsyncButton("Проверить подключение", async () =>
        {
            try
            {
                if (viaGitHub.IsChecked == true)
                {
                    status.Text = "Подключение…";
                    var hub = CurrentHub();
                    string ok = await Task.Run(hub.Test);
                    status.Text = ok;
                    Notify(ok, false);
                    return;
                }
                if (viaServer.IsChecked != true) { status.Text = "Для папки проверка не нужна: просто сохраните."; Notify(status.Text, false); return; }
                var settings = Current();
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
                Notify(message, false);
            }
            catch (Exception error) { status.Text = error.Message; Notify(error.Message, true); }
        });
        page.Children.Add(Actions(Button("Сохранить", () => { Save(); status.Text = "Настройки сохранены."; }, true), test, Button("Резервные копии", () =>
        {
            string path = System.IO.Path.Combine(DataDirectory, "sync-backups");
            System.IO.Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true });
        })));
    }
    private void ShowModules()
    {
        var page = ToolPage("Модули");
        var settings = FeatureFiles.Object(DataDirectory, "modules.json");
        page.Children.Add(Text("Включите нужные модули. Погода обращается к Open-Meteo только после включения и выбора города.", "Muted", 12));
        void Toggle(string key, string title)
        {
            var check = new CheckBox { Content = title, IsChecked = settings[key]?.GetValue<bool>() == true, Margin = new Thickness(0, 5, 0, 1), MinHeight = 36 };
            check.SetResourceReference(FrameworkElement.StyleProperty, "SputnikSettingsToggle");
            AutomationProperties.SetName(check, title);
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
