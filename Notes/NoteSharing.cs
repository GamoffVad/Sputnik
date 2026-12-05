using System.Diagnostics;
using System.ComponentModel;
using System.IO;
using System.Text.Json;

namespace Sputnik;

internal sealed class NoteSharing(string directory)
{
    internal sealed record Channel(string Name, string Template);

    private string FilePath => Path.Combine(directory, "note-channels.json");
    private const string Telegram = "https://t.me/share/url?url=%E2%80%8B&text={text}";
    private const string Max = "https://web.max.ru/:share?text={text}";
    private static readonly Channel[] Defaults =
    [
        new("Почта", "mailto:?subject={title}&body={text}"),
        new("Telegram", Telegram),
        new("MAX", Max),
    ];

    public Channel[] Load() => File.Exists(FilePath)
        ? (JsonSerializer.Deserialize<Channel[]>(File.ReadAllText(FilePath)) ?? []).Select(CurrentTemplate).ToArray()
        : Defaults;

    private static Channel CurrentTemplate(Channel channel) => channel.Template switch
    {
        "https://t.me/share/url?url=&text={text}" => channel with { Template = Telegram },
        "https://max.ru/:share?text={text}" => channel with { Template = Max },
        _ => channel,
    };

    public void Save(Channel[] channels)
    {
        Validate(channels);
        string temporary = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(channels));
            Compatibility.ReplaceFile(temporary, FilePath);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
        DataTransfer.SyncFor(FilePath);
    }

    internal static void Validate(Channel[] channels)
    {
        if (channels is null) throw new InvalidOperationException("Проверьте список каналов.");
        if (channels.Length > 30) throw new InvalidOperationException("Можно сохранить до 30 каналов.");
        foreach (var channel in channels)
        {
            if (channel is null || channel.Name is not { Length: >= 1 and <= 40 } || channel.Template is null || channel.Template.Length > 1800)
                throw new InvalidOperationException("Проверьте название и адрес канала.");
            BuildUri(channel, "Заметка", "Текст");
        }
    }

    public static string Text(System.Windows.Documents.FlowDocument document) => new NoteShareMessage(document).Text;

    public static void Open(Channel channel, NoteShareMessage message)
    {
        if (string.IsNullOrWhiteSpace(message.Text)) throw new InvalidOperationException("Добавьте текст в заметку.");
        // The plain text always goes into the link, so the message is filled in whatever the messenger does with the clipboard.
        var (target, fallback) = Targets(channel, message.Text.Trim());
        if (message.HasFormatting)
        {
            // A formatted copy (Telegram tags, HTML) is also placed on the clipboard: Ctrl+V in the message replaces the plain text.
            try { System.Windows.Clipboard.SetDataObject(message.ClipboardData(), true); }
            catch (System.Runtime.InteropServices.ExternalException error)
            {
                throw new InvalidOperationException("Буфер обмена занят. Попробуйте поделиться заметкой ещё раз.", error);
            }
        }
        try { Launch(target); }
        catch (Win32Exception error) when (fallback is not null && error.NativeErrorCode is (1155 or 2 or 3))
        {
            Launch(fallback);
        }
    }

    internal static (string Primary, string? Fallback) Targets(Channel channel, string text)
    {
        string target = BuildUri(CurrentTemplate(channel), "Заметка из «Спутника»", text);
        var uri = new Uri(target);
        if (uri.Host.Equals("t.me", StringComparison.OrdinalIgnoreCase) && uri.AbsolutePath.TrimEnd('/') == "/share/url")
        {
            // Telegram Desktop rejects an empty url parameter before opening the recipient picker.
            string query = uri.Query.Replace("url=&", "url=%E2%80%8B&");
            return ("tg://msg_url" + query, uri.GetLeftPart(UriPartial.Path) + query);
        }
        return (target, null);
    }

    private static void Launch(string target) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });

    internal static string BuildUri(Channel channel, string title, string text)
    {
        if (!channel.Template.Contains("{text}"))
            throw new InvalidOperationException("Добавьте {text} в параметр текста ссылки.");
        string target = channel.Template.Replace("{title}", Uri.EscapeDataString(title))
            .Replace("{text}", Uri.EscapeDataString(text));
        if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "mailto") || uri.UserInfo.Length != 0 ||
            (uri.Scheme == "https" && channel.Template.IndexOf('?') is var query && (query < 0 || !channel.Template[(query + 1)..].Contains("{text}"))))
            throw new InvalidOperationException("Используйте ссылку HTTPS с параметром текста или адрес mailto.");
        return target;
    }
}
