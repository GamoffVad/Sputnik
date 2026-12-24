using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace Sputnik;

public partial class App : Application
{
    private const string StartupKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Preference = "desktop-only-autostart-off";
    private Mutex? instance;
    private EventWaitHandle? showRequest;
    private RegisteredWaitHandle? showWait;
    private EventWaitHandle? updateRequest;
    private RegisteredWaitHandle? updateWait;
    private MainWindow? workspace;
    private DesktopPetWindow? pet;
    private StickyNotes? notes;
    private QuickChatWindow? quickChat;
    private DesktopHotkeys? hotkeys;
    private ReminderScheduler? reminders;
    private FeatureRuntime? features;
    private bool syncing;
    private static string HotkeysFile => Path.Combine(DataDirectory, "hotkeys.json");
    private bool exiting;

    internal static string DataDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sputnik");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
#if !NET40
        // WPF 4.0 only offers item scrolling. Set the newer option before the style is sealed.
        if (Resources[typeof(System.Windows.Controls.ComboBox)] is Style { IsSealed: false } comboStyle)
            comboStyle.Setters.Add(new Setter(System.Windows.Controls.VirtualizingPanel.ScrollUnitProperty,
                System.Windows.Controls.ScrollUnit.Pixel));
#endif
#if NET461 || NET462
        // These HttpClientHandler versions rely on the process-wide TLS setting.
        if (System.Net.ServicePointManager.SecurityProtocol != 0)
            System.Net.ServicePointManager.SecurityProtocol = System.Net.SecurityProtocolType.Tls12;
#endif
        bool desktopOnly = e.Args.Contains("--desktop-only");
        showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Sputnik.OpenWorkspace");
        instance = new Mutex(true, @"Local\Sputnik.Desktop", out bool first);
        if (!first)
        {
            if (!desktopOnly) showRequest.Set();
            Shutdown();
            return;
        }

        // Keep a local stack trace for any future unexpected failure; do not
        // suppress exceptions or continue with a potentially inconsistent UI.
        DispatcherUnhandledException += (_, error) => WriteDiagnostic("unhandled-ui", error.Exception.ToString());
        AppDomain.CurrentDomain.UnhandledException += (_, error) => WriteDiagnostic("unhandled", error.ExceptionObject?.ToString() ?? "Unknown exception");

        updateRequest = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Sputnik.CloseForUpdate");
        updateWait = ThreadPool.RegisterWaitForSingleObject(updateRequest, (_, _) =>
            Dispatcher.BeginInvoke(ExitApp), null, Timeout.Infinite, true);
        try
        {
            StartDesktop();
            showWait = ThreadPool.RegisterWaitForSingleObject(showRequest, (_, _) =>
                Dispatcher.BeginInvoke(() => ShowWorkspace("quick")), null, Timeout.Infinite, false);
        }
        catch (Exception error)
        {
            string message = "Не удалось запустить «Спутник». " + error.Message;
            string? log = WriteDiagnostic("startup", error.ToString());
            if (log is not null) message += $"\n\nЖурнал: {log}";
            MessageBox.Show(message, "Спутник", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    internal static string? WriteDiagnostic(string stage, string details)
    {
        try
        {
            var folder = Path.Combine(DataDirectory, "logs");
            Directory.CreateDirectory(folder);
            var log = Path.Combine(folder, $"{stage}-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.log");
            File.WriteAllText(log, $"{DateTimeOffset.Now:O}{Environment.NewLine}{details}");
            return log;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void StartDesktop()
    {
        Directory.CreateDirectory(DataDirectory);
        new ChatHistory(DataDirectory).Load();
        DataTransfer.SyncAll(DataDirectory);
        RefreshWindowMaterial();
        StickyNotes.EnsureCreationTimes(DataDirectory);
        pet = new DesktopPetWindow(ShowWorkspace, ExitApp);
        pet.UpdateFromStore();
        pet.Show();
        tray = new DesktopTray(RestoreFromTray, () => ShowWorkspace("quick"), HideToTray, ExitApp, () => hiddenInTray);
        _ = RefreshSiteIcons();
        reminders = new ReminderScheduler(DataDirectory, window => pet?.PositionPanel(window, "reminders")) { Attention = on => pet?.Attention(on) };
        reminders.OpenNote = id => Notes().OpenById(id);
        reminders.Blocked = () => features?.HasNotice == true;
        features = new FeatureRuntime(DataDirectory, (section, id) =>
        {
            if (section == "note") Notes().OpenById(id); else ShowWorkspace(section);
        }, window => pet?.PositionPanel(window, "reminders"), () => reminders.HasNotice);
        features.Synchronize = async () => { await SyncNow(); };
        hotkeys = new DesktopHotkeys(ShowWorkspace);
        hotkeys.Attach(new WindowInteropHelper(pet).Handle);
        hotkeys.Restore(ReadHotkeys());
        if (!File.Exists(Path.Combine(DataDirectory, Preference)))
        {
            try { SetAutoStart(true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                MessageBox.Show("Не удалось настроить запуск Спутника при входе в Windows. " + error.Message, "Спутник");
            }
        }
    }

    private async Task RefreshSiteIcons()
    {
        try
        {
            string path = Path.Combine(DataDirectory, "workspace.json");
            if (!File.Exists(path) || JsonNode.Parse(File.ReadAllText(path))?["favorites"] is not JsonArray favorites) return;
            var icons = new SiteIcons(Path.Combine(DataDirectory, "site-icons"));
            foreach (var favorite in favorites.OfType<JsonObject>().Where(SiteIcons.UsesAutomaticIcon))
            {
                if (exiting) return;
                await icons.UpdateFavorite(DataDirectory, favorite["id"]?.ToString() ?? "", favorite["target"]?.ToString() ?? "", refresh: true);
            }
            if (!exiting) pet?.RefreshFavoriteIcons();
            if (!exiting) workspace?.RefreshFavoriteList();
        }
        catch (Exception error) when (error is IOException or System.Net.Http.HttpRequestException or InvalidOperationException or System.Text.Json.JsonException)
        { WriteDiagnostic("favorite-icon-refresh", error.GetType().Name); }
    }

    internal void ShowWorkspace(string section)
    {
        if (exiting) return;
        if (section == "tray") { HideToTray(); return; }
        RestoreFromTray();
        if (section == "settings") section = SettingsTabs.Last;
        if (section == "notes")
        {
            workspace?.Hide();
            Notes().Toggle();
            return;
        }
        if (section == "quick")
        {
            workspace?.Hide();
            if (quickChat is null)
            {
                quickChat = new QuickChatWindow(window => pet?.PositionBubble(window),
                    () => ShowWorkspace("chat"), text => Workspace().SendChat(text));
                pet?.WatchQuickChat(quickChat);
            }
            quickChat.Compose();
            return;
        }

        try
        {
            var panel = Workspace();
            pet?.PositionPanel(panel, section);
            panel.OpenSection(section);
            panel.Show();
            if (panel.WindowState == WindowState.Minimized) panel.WindowState = WindowState.Normal;
            panel.Activate();
            panel.FocusSection();
        }
        catch (Exception error)
        {
            string message = "Не удалось открыть окно «Спутника». " + error.Message;
            string? log = WriteDiagnostic("window", $"{section}{Environment.NewLine}{error}");
            if (log is not null) message += $"\n\nЖурнал: {log}";
            MessageBox.Show(message, "Спутник", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private MainWindow Workspace()
    {
        if (workspace is null)
        {
            workspace = new MainWindow();
            MainWindow = workspace;
            workspace.Closing += (_, args) =>
            {
                if (exiting) return;
                args.Cancel = true;
                workspace.Hide();
            };
        }

        return workspace;
    }

    internal void FollowQuickChat()
    {
        quickChat?.FollowPosition();
    }

    internal void RefreshPet() { pet?.UpdateFromStore(); RefreshWindowMaterial(); }
    internal void PreviewPetTopmost(bool enabled) => pet?.ApplyTopmost(enabled);
    internal void PreviewPlaybackSpeed(double speed) => pet?.ApplyPlaybackSpeed(speed);
    private static void RefreshWindowMaterial()
    {
        string path = Path.Combine(DataDirectory, "workspace.json");
        WindowMaterial.Configure(File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject : null);
    }
    internal void ResetReminder(string id) => reminders?.Forget(id);
    internal void PreviewFavoriteSpheres() => pet?.ShowFavoriteSpheres();
    internal void PreviewPetAppearance(double size, bool smoothing) => pet?.ApplyPetAppearance(size, smoothing);
    internal void PreviewSphereSizes(double size, double spread, double offset) => pet?.ApplySphereSizes(size, spread, offset);

    internal static JsonObject ReadHotkeys() => File.Exists(HotkeysFile)
        ? JsonNode.Parse(File.ReadAllText(HotkeysFile)) as JsonObject ?? new()
        : new();

    internal void SetHotkey(string section, uint modifiers, uint key)
    {
        var settings = ReadHotkeys();
        hotkeys?.Set(section, modifiers, key);
        if (key == 0) settings.Remove(section);
        else settings[section] = new JsonObject { ["modifiers"] = modifiers, ["key"] = key };
        try
        {
            string temp = HotkeysFile + ".tmp";
            File.WriteAllText(temp, settings.ToJsonString());
            Compatibility.ReplaceFile(temp, HotkeysFile);
            DataTransfer.SyncFor(HotkeysFile);
        }
        catch
        {
            var old = ReadHotkeys()[section];
            hotkeys?.Set(section, old?["modifiers"]?.GetValue<uint>() ?? 0, old?["key"]?.GetValue<uint>() ?? 0);
            throw;
        }
    }
    internal NoteMode NotesMode => notes?.Mode ?? NoteMode.Hidden;
    internal event Action? NotesChanged;
    private StickyNotes Notes()
    {
        if (notes is not null) return notes;
        notes = new StickyNotes(DataDirectory, window => pet?.PositionPanel(window, "sticky"), () => ShowWorkspace("sharing"));
        notes.Changed += () => NotesChanged?.Invoke();
        notes.ModeChanged += RefreshNotesMode;
        notes.Remind = id =>
        {
            ShowWorkspace("reminders");
            Workspace().EditReminder(new JsonObject { ["title"] = StickyNotes.Text(notes.All.First(n => n.Id == id)).Split('\n')[0] }, id);
        };
        notes.Deleted += id => reminders?.NoteDeleted(id);
        return notes;
    }
    internal void OpenNote(string id) => Notes().OpenById(id);
    internal void DeleteNote(string id) => Notes().RequestDelete(id);
    internal string CreateNote(string text) => Notes().CreateText(text);
    internal void SwitchProfile(string id)
    {
        FlushNotes(); var mode = PrepareNotesImport();
        var names = PersonalProfiles.Files.Select(f => f.File).Concat(new[]{"workspace.json","profiles.json"});
        var before = names.ToDictionary(n => n, n => File.Exists(Path.Combine(DataDirectory,n)) ? File.ReadAllText(Path.Combine(DataDirectory,n)) : null);
        try
        {
            new PersonalProfiles(DataDirectory).Switch(id);
            features?.CloseNotice();
            ApplyImportedSettings(null); reminders?.Dispose();
            reminders = new ReminderScheduler(DataDirectory, window => pet?.PositionPanel(window,"reminders")) { OpenNote = OpenNote, Blocked = () => features?.HasNotice == true, Attention = on => pet?.Attention(on) };
        }
        catch
        {
            FeatureFiles.Commit(DataDirectory,before); DataTransfer.SyncAll(DataDirectory); ApplyImportedSettings(null); throw;
        }
        finally { FinishNotesImport(mode); }
    }
    internal async Task<string> SyncNow()
    {
        if(syncing)return "Синхронизация уже выполняется.";
        var sync=new FolderSync(DataDirectory);var config=sync.Configuration;
        if(config["enabled"]?.GetValue<bool>()!=true)return "Синхронизация выключена.";
        syncing=true;string profile=sync.Active,folder=config["folder"]?.ToString()??"";
        IRemoteSync? server=null;
        try
        {
            server=SftpSettings.From(config) is {} sftp?new SftpRemote(sftp):GitHubSettings.From(config);
            if(server is not null){folder=SftpSync.CacheDirectory(DataDirectory,profile);var cache=folder;var remote=server;await Task.Run(()=>{Directory.CreateDirectory(cache);remote.Download(cache);});}
            var peers=await Task.Run(()=>FolderSync.ReadPeers(folder));
            if(exiting || sync.Active!=profile || FolderSync.Canonical(config)!=FolderSync.Canonical(sync.Configuration))return "Настройки изменились. Повторите синхронизацию.";
            FlushNotes();var local=sync.Collect();var merged=sync.Merge(profile,local,peers);
            var incoming=new JsonObject();foreach(var entry in merged["records"]!.AsObject())if(entry.Value!["value"] is {} value)incoming[entry.Key]=value.DeepClone();
            bool change=FolderSync.Canonical(local)!=FolderSync.Canonical(incoming);
            var mode=change ? PrepareNotesImport() : NoteMode.Hidden;
            try
            {
                if(change) merged=sync.Merge(profile,sync.Collect(),peers);
                sync.Apply(profile,merged);
            }
            finally {if(change)FinishNotesImport(mode);}
            if(change){RefreshPet();reminders?.Reload((FeatureFiles.Object(DataDirectory,"workspace.json")["reminders"] as JsonArray??new()).Select(i=>i!["id"]!.ToString()));}
            await Task.Run(()=>{FolderSync.Publish(folder,merged);if(server is not null)server.Upload(Path.Combine(folder,"Sputnik-sync-v1",merged["device"]!.ToString()+".json"));});
            string message="Синхронизировано: "+DateTime.Now.ToString("dd.MM HH:mm");
            var statuses=FeatureFiles.Object(DataDirectory,"sync-status.json");statuses[profile]=message;FeatureFiles.Write(DataDirectory,"sync-status.json",statuses);return message;
        }
        catch(Exception error)
        {
            var statuses=FeatureFiles.Object(DataDirectory,"sync-status.json");statuses[profile]="Ошибка: "+error.Message;FeatureFiles.Write(DataDirectory,"sync-status.json",statuses);throw;
        }
        finally{syncing=false;}
    }
    internal void FlushNotes() => notes?.Flush();
    internal void ArrangeNotes() => Notes().Arrange();
    internal NoteMode PrepareNotesImport()
    {
        var mode = NotesMode;
        notes?.CloseWindows();
        notes = null;
        return mode;
    }
    internal void FinishNotesImport(NoteMode mode)
    {
        if (mode != NoteMode.Hidden)
        {
            Notes().Show();
            if (mode == NoteMode.AboveWindows) Notes().ShowAboveWindows();
        }
        RefreshNotesMode();
    }
    internal void ReloadImportedReminders(JsonArray incoming) => reminders?.Reload(incoming.Select(item => item!["id"]!.GetValue<string>()));
    internal void ApplyImportedSettings(JsonNode? settings)
    {
        bool previousAutoStart = AutoStartEnabled();
        try
        {
            hotkeys?.Replace(ReadHotkeys());
            if (settings?["autoStart"] is JsonValue autoStart) SetAutoStart(autoStart.GetValue<bool>());
            RefreshPet();
        }
        catch
        {
            if (AutoStartEnabled() != previousAutoStart) SetAutoStart(previousAutoStart);
            throw;
        }
    }
    private void RefreshNotesMode() => pet?.SetNotesMode(NotesMode);

    internal void SetPlayback(string command, int index)
    {
        if (command == "shuffle")
        {
            bool enabled = !PlaybackState.Shuffle;
            if (workspace is not null) workspace.SaveShufflePreference(enabled);
            else
            {
                var state = FeatureFiles.Object(DataDirectory, "workspace.json");
                state[WorkspaceSettings.Keys.ShuffleMotions] = enabled;
                FeatureFiles.Write(DataDirectory, "workspace.json", state);
                DataTransfer.SyncFor(Path.Combine(DataDirectory, "workspace.json"));
            }
            pet?.SetShufflePreference(enabled);
        }
        else pet?.SetPlayback(command, index);
        workspace?.RefreshPlaybackControls();
    }
    internal (bool Paused, bool Shuffle) PlaybackState => pet?.PlaybackState ?? (false, true);

    internal (string Pet, (string Name, bool Enabled)[] Clips) MotionSettings() => pet?.MotionSettings() ?? ("", []);

    internal static bool AutoStartEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupKey);
        return key?.GetValue("Sputnik") is string;
    }

    internal static void SetAutoStart(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(StartupKey);
        string preference = Path.Combine(DataDirectory, Preference);
        if (enabled)
        {
            string executable = Compatibility.ProcessPath ?? throw new IOException("Не найден путь к исполняемому файлу.");
            string command = $"\"{executable}\" --desktop-only";
            if (!Equals(key.GetValue("Sputnik"), command)) key.SetValue("Sputnik", command);
            File.Delete(preference);
        }
        else
        {
            File.WriteAllText(preference, "");
            key.DeleteValue("Sputnik", throwOnMissingValue: false);
        }
        DataTransfer.SyncFor(preference);
    }

    private void ExitApp()
    {
        exiting = true;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        tray?.Dispose();
        try { StickyNoteContent.ClearImageCache(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { WriteDiagnostic("image-cache-cleanup", error.Message); }
        hotkeys?.Dispose();
        reminders?.Dispose();
        features?.Dispose();
        updateWait?.Unregister(null);
        updateRequest?.Dispose();
        showWait?.Unregister(null);
        showRequest?.Dispose();
        instance?.Dispose();
        base.OnExit(e);
    }
}
