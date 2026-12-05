using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Threading;

namespace Sputnik;

internal sealed class ReminderScheduler : IDisposable
{
    private readonly string store;
    private readonly Action<Window> position;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly HashSet<string> dismissed = new(StringComparer.Ordinal);
    private Window? notice;
    private string? noticeId;
    private DateTime lastWrite;
    private JsonArray items = new();
    internal Func<bool>? Blocked;
    internal Action<string>? OpenNote;
    internal Action<bool>? Attention;
    internal bool HasNotice => notice is not null;

    internal void NoteDeleted(string id)
    {
        if (items.FirstOrDefault(item => item?["id"]?.ToString() == noticeId)?["noteId"]?.ToString() == id) notice?.Close();
        lastWrite = DateTime.MinValue;
    }

    internal ReminderScheduler(string data, Action<Window> position)
    {
        store = Path.Combine(data, "workspace.json");
        this.position = position;
        timer.Tick += (_, _) => Check();
        timer.Start();
    }

    internal static long Due(JsonNode? node) => node?["due"] is JsonValue value && value.TryGetValue<long>(out long due) ? due : -1;
    internal static bool IsDone(JsonNode? node) => node?["done"]?.GetValue<bool>() == true;
    internal static DateTime? AsLocalTime(long timestamp) =>
        timestamp < -62135596800000L || timestamp > 253402300799999L || timestamp == -1
            ? null : DateTimeOffset.FromUnixTimeMilliseconds(timestamp).LocalDateTime;

    internal void Forget(string id)
    {
        dismissed.Remove(id);
        if (noticeId != id) return;
        notice?.Close();
    }

    internal void Reload(IEnumerable<string> changed)
    {
        foreach (string id in changed) Forget(id);
        lastWrite = DateTime.MinValue;
    }

    private void Check()
    {
        try
        {
            var write = File.GetLastWriteTimeUtc(store);
            if (write != lastWrite)
            {
                lastWrite = write;
                items = (File.Exists(store) ? JsonNode.Parse(File.ReadAllText(store))?["reminders"] as JsonArray : null) ?? new JsonArray();
            }
            if (notice is not null || Blocked?.Invoke() == true || NotificationSettings.IsQuiet(Path.GetDirectoryName(store)!, DateTimeOffset.Now)) return;
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var due = items.OfType<JsonObject>().Where(item => Due(item) >= 0 && Due(item) <= now && !IsDone(item) &&
                !dismissed.Contains(item["id"]?.ToString() ?? "")).OrderBy(Due).FirstOrDefault();
            if (due is not null) Show(due);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        { App.WriteDiagnostic("reminders", error.ToString()); }
    }

    private void Show(JsonObject item)
    {
        string id = item["id"]?.ToString() ?? "";
        if (id.Length == 0) return;
        var window = new NotificationWindow("Напоминание", item["title"]?.ToString() ?? "",
            AsLocalTime(Due(item))?.ToString("d MMMM · HH:mm"), action =>
            {
                if (action == "dismiss") dismissed.Add(id);
                else Update(store, id, action);
            },
            item["noteId"]?.ToString() is { Length: > 0 } linked ? () => OpenNote?.Invoke(linked) : null,
            dueTime: AsLocalTime(Due(item)));
        window.Closed += (_, _) => { notice = null; noticeId = null; Attention?.Invoke(false); };
        notice = window;
        noticeId = id;
        position(window);
        window.Show();
        Attention?.Invoke(true);
        if (NotificationSettings.SoundOn(Path.GetDirectoryName(store)!)) System.Media.SystemSounds.Asterisk.Play();
    }

    internal static void Update(string path, string id, string action)
    {
        if (!File.Exists(path) || JsonNode.Parse(File.ReadAllText(path)) is not JsonObject workspace ||
            workspace["reminders"] is not JsonArray reminders ||
            reminders.OfType<JsonObject>().FirstOrDefault(item => item["id"]?.ToString() == id) is not { } target) return;
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (action.StartsWith("snooze", StringComparison.Ordinal))
        {
            target["scheduled"] ??= Due(target);
            target["due"] = now + NotificationWindow.SnoozeMinutes(action) * 60_000L;
        }
        else if (Next(target, now) is { } next)
        {
            target.Remove("scheduled");
            target["due"] = next;
        }
        else target["done"] = true;
        string temporary = path + ".tmp";
        File.WriteAllText(temporary, workspace.ToJsonString());
        Compatibility.ReplaceFile(temporary, path);
        DataTransfer.SyncFor(path);
    }

    private static long? Next(JsonObject reminder, long now)
    {
        string? repeat = reminder["repeat"]?.ToString();
        long scheduled = reminder["scheduled"]?.GetValue<long>() ?? Due(reminder);
        if (repeat is "daily" or "weekly" && AsLocalTime(scheduled) is { } initial)
        {
            int days = repeat == "daily" ? 1 : 7;
            int steps = Math.Max(1, (DateTime.Now.Date - initial.Date).Days / days);
            DateTime next = initial.AddDays(steps * days);
            while (next <= DateTime.Now) next = next.AddDays(days);
            if (TimeZoneInfo.Local.IsInvalidTime(next)) next = next.AddHours(1);
            return new DateTimeOffset(next).ToUnixTimeMilliseconds();
        }
        string? value = repeat == "custom" ? reminder["repeatMinutes"]?.ToString() : repeat;
        if (!int.TryParse(value, out int minutes) || minutes < 1) return null;
        long interval = minutes * 60_000L;
        long nextUtc = scheduled + interval * Math.Max(1, (now - scheduled) / interval + 1);
        return AsLocalTime(nextUtc) is null ? null : nextUtc;
    }

    public void Dispose()
    {
        timer.Stop();
        notice?.Close();
    }
}
