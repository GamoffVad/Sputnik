using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Threading;

namespace Sputnik;

internal sealed class FeatureRuntime : IDisposable
{
    private readonly string directory;
    private readonly Action<string, string> open;
    private readonly Action<Window> position;
    private readonly Func<bool> blocked;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(5) };
    private Window? notice;
    private string? noticeId;
    private readonly HashSet<string> dismissed = new(StringComparer.Ordinal);
    private DateTime lastError;
    private DateTime nextSync, nextWeather;
    private bool weatherBusy;
    private DateTime focusWrite = DateTime.MinValue;
    private bool focusRunning;
    private long focusDue;
    private DateTime datesWrite = DateTime.MinValue;
    private DateTime datesLastMinute = DateTime.MinValue;
    private DateTime quietWrite = DateTime.MinValue;
    private JsonObject quietSettings = new();
    private DateTime inboxWrite = DateTime.MinValue;
    private JsonArray inboxItems = new();
    internal Func<Task>? Synchronize;
    internal bool HasNotice => notice is not null;
    internal void CloseNotice() => notice?.Close();

    internal FeatureRuntime(string directory, Action<string, string> open, Action<Window> position, Func<bool> blocked)
    {
        this.directory = directory;
        this.open = open;
        this.position = position;
        this.blocked = blocked;
        timer.Tick += (_, _) => Tick();
        timer.Start();
    }

    private static DateTime WriteStamp(string path) =>
        File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;

    private void TickFocus(DateTimeOffset now)
    {
        string path = Path.Combine(directory, "focus.json");
        DateTime write = WriteStamp(path);
        if (write == DateTime.MinValue)
        {
            focusWrite = DateTime.MinValue;
            focusRunning = false;
            return;
        }
        if (write != focusWrite)
        {
            var state = new FocusClock(directory).Load();
            focusWrite = write;
            focusRunning = state["running"]?.GetValue<bool>() == true;
            focusDue = focusRunning ? state["due"]?.GetValue<long>() ?? 0 : 0;
        }
        if (focusRunning && focusDue <= now.ToUnixTimeMilliseconds())
        {
            new FocusClock(directory).Tick(now);
            focusWrite = DateTime.MinValue;
        }
    }

    private void TickDates(DateTimeOffset now)
    {
        string path = Path.Combine(directory, "dates.json");
        DateTime write = WriteStamp(path);
        if (write == DateTime.MinValue)
        {
            datesWrite = DateTime.MinValue;
            return;
        }
        var local = now.LocalDateTime;
        var minute = new DateTime(local.Year, local.Month, local.Day, local.Hour, local.Minute, 0);
        if (write == datesWrite && minute == datesLastMinute)
            return;
        new PersonalDates(directory).Schedule(now);
        datesWrite = write;
        datesLastMinute = minute;
    }

    private bool IsQuiet(DateTimeOffset now)
    {
        string path = Path.Combine(directory, "notification-settings.json");
        DateTime write = WriteStamp(path);
        if (write != quietWrite)
        {
            quietSettings = write == DateTime.MinValue ? new() : FeatureFiles.Object(directory, "notification-settings.json");
            quietWrite = write;
        }
        return NotificationSettings.IsQuiet(quietSettings, now);
    }

    private JsonArray LoadInbox()
    {
        string path = Path.Combine(directory, "notifications.json");
        DateTime write = WriteStamp(path);
        if (write != inboxWrite)
        {
            inboxItems = write == DateTime.MinValue ? new() : new NotificationInbox(directory).Load();
            inboxWrite = write;
        }
        return inboxItems;
    }

    internal void Tick()
    {
        try
        {
            var now = DateTimeOffset.Now;
            TickFocus(now);
            if (DateTime.UtcNow >= nextSync && Synchronize is not null)
            {
                nextSync = DateTime.UtcNow.AddMinutes(1);
                _ = Sync();
            }
            if (DateTime.UtcNow >= nextWeather && !weatherBusy)
            {
                nextWeather = DateTime.UtcNow.AddMinutes(30);
                _ = Weather();
            }
            TickDates(now);
            var inbox = LoadInbox();
            if (notice is not null && !inbox.Any(i => i?["id"]?.ToString() == noticeId))
                notice.Close();
            if (notice is not null || blocked() || IsQuiet(now))
                return;
            var item = inbox.OfType<JsonObject>()
                .Where(item => !dismissed.Contains(item["id"]!.ToString()) && item["done"]?.GetValue<bool>() != true && item["due"]!.GetValue<long>() <= now.ToUnixTimeMilliseconds())
                .OrderBy(item => item["due"]!.GetValue<long>()).FirstOrDefault();
            if (item is not null)
                Show(item);
        }
        catch (Exception error)
        {
            if (DateTime.UtcNow - lastError > TimeSpan.FromMinutes(10))
            {
                App.WriteDiagnostic("personal-tools", error.ToString());
                lastError = DateTime.UtcNow;
            }
        }
    }

    private async Task Sync()
    {
        try
        {
            if (Synchronize is not null)
                await Synchronize();
        }
        catch (Exception error)
        {
            App.WriteDiagnostic("folder-sync", error.Message);
        }
    }

    private async Task Weather()
    {
        weatherBusy = true;
        try
        {
            await new WeatherModule(directory).Read();
        }
        catch (Exception error)
        {
            App.WriteDiagnostic("weather", error.Message);
        }
        finally
        {
            weatherBusy = false;
        }
    }

    private void Show(JsonObject item)
    {
        string id = item["id"]!.ToString();
        var window = new NotificationWindow(item["title"]?.ToString() ?? "Уведомление",
            item["text"]?.ToString() ?? "", null, command =>
            {
                if (command == "dismiss")
                    dismissed.Add(id);
                else
                    new NotificationInbox(directory).Finish(id, command.StartsWith("snooze", StringComparison.Ordinal), NotificationWindow.SnoozeMinutes(command));
            }, item["action"]?.ToString() is { Length: > 0 } action ? () =>
            {
                open(action, item["target"]?.ToString() ?? "");
                new NotificationInbox(directory).Finish(id);
                notice?.Close();
            }
        : null, "Открыть");
        window.Closed += (_, _) =>
        {
            notice = null;
            noticeId = null;
        };
        notice = window;
        noticeId = id;
        position(window);
        window.Show();
    }

    public void Dispose()
    {
        timer.Stop();
        notice?.Close();
    }
}
