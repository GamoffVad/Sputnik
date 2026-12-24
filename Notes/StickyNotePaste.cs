using System.Text;
using System.Text.RegularExpressions;

namespace Sputnik;

// Recognises tables and code on the clipboard so a note can store them as
// structured blocks instead of flattening everything into plain paragraphs.
internal static class StickyNotePaste
{
    internal const int MaxChars = 100_000;

    private static readonly Regex HtmlTable = new(@"<table[\s>]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex HtmlPre = new(@"<pre[\s>]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex FirstTag = new(@"^\s*<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex MonoFont = new(@"font-family\s*:[^;>]*(consolas|courier|mono|menlo|monaco|cascadia)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Strong = new(
        @"[;{}]\s*$|=>|->|::|[=!]==?|&&|\|\||^\s*(//|#include|#!|import |from \S+ import |def |class |function |public |private |return\b|var |let |const |if\s*\(|for\s*\(|while\s*\(|</?\w+|<\?)",
        RegexOptions.Compiled);

    internal static StickyNoteContent.BlockData[]? Detect(string? text, string? html)
    {
        if (text is null || string.IsNullOrWhiteSpace(text) || text.Length > MaxChars) return null;
        text = text.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n');
        string fragment = html is null ? "" : Fragment(html);
        bool htmlTable = HtmlTable.IsMatch(fragment);
        if (!htmlTable && HasMarkdown(text) && Markdown(text) is { Length: > 0 } markdown) return markdown;
        if (!htmlTable && (HtmlPre.IsMatch(fragment) || FirstTag.Match(fragment) is { Success: true } tag && MonoFont.IsMatch(tag.Value)))
            return [Code(text)];
        if (ParseTable(text, htmlTable) is { } table) return [table];
        return LooksLikeCode(text) ? [Code(text)] : null;
    }

    // Inside a table a single spreadsheet row or column is useful too.
    // Plain multiline prose stays in one cell unless the source marks it as a table.
    internal static StickyNoteContent.BlockData? Cells(string? text, string? html)
    {
        if (string.IsNullOrEmpty(text) || text!.Length > MaxChars) return null;
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        if (text.EndsWith("\n", StringComparison.Ordinal)) text = text[..^1];
        bool spreadsheet = html is not null && HtmlTable.IsMatch(Fragment(html));
        if (!spreadsheet && MdSeparator.IsMatch(text) && Markdown(text) is [{ Kind: "table" } markdown]) return markdown;
        if (!spreadsheet && !text.Contains('\t')) return null;
        return ParseTable(text, spreadsheet, inCell: true);
    }

    private static readonly Regex MdSeparator = new(@"^\s*\|?\s*:?-{3,}:?\s*(\|\s*:?-{3,}:?\s*)+\|?\s*$", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex MdInline = new(@"``.+?``|`[^`\n]+`|\*\*[^*\n]+\*\*|__[^_\n]+__|~~[^~\n]+~~|(?<![\*\w])\*[^*\s][^*\n]*\*(?![\*\w])|\[[^\]\n]+\]\([^)\s]+\)", RegexOptions.Compiled);
    private static readonly Regex MdBullet = new(@"^\s*[-*+]\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex MdNumber = new(@"^\s*\d+[.)]\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex MdHeading = new(@"^\s{0,3}#{1,6}\s+(.*?)\s*#*\s*$", RegexOptions.Compiled);

    private static bool HasMarkdown(string text) => MdSeparator.IsMatch(text) || text.Contains("```", StringComparison.Ordinal);

    private static StickyNoteContent.InlineData[] MdInlines(string text, bool bold = false)
    {
        var result = new List<StickyNoteContent.InlineData>();
        int position = 0;
        void Plain(string value) { if (value.Length > 0) result.Add(new("run", value, bold)); }
        foreach (Match match in MdInline.Matches(text))
        {
            Plain(text[position..match.Index]);
            string token = match.Value;
            if (token.StartsWith("``")) result.Add(new("run", token[2..^2].Trim(), bold, Mono: true));
            else if (token.StartsWith("`", StringComparison.Ordinal)) result.Add(new("run", token[1..^1], bold, Mono: true));
            else if (token.StartsWith("**") || token.StartsWith("__")) result.Add(new("run", token[2..^2], true));
            else if (token.StartsWith("~~")) result.Add(new("run", token[2..^2], bold, Strike: true));
            else if (token.StartsWith("[", StringComparison.Ordinal)) Plain(token[1..token.IndexOf("](", StringComparison.Ordinal)] + " (" + token[(token.IndexOf("](", StringComparison.Ordinal) + 2)..^1] + ")");
            else result.Add(new("run", token[1..^1], bold, true));
            position = match.Index + match.Length;
        }
        Plain(text[position..]);
        return result.ToArray();
    }

    private static List<string> MdRow(string line)
    {
        line = line.Trim();
        if (line.StartsWith("|", StringComparison.Ordinal)) line = line[1..];
        if (line.EndsWith("|", StringComparison.Ordinal) && !line.EndsWith("\\|")) line = line[..^1];
        return Regex.Split(line, @"(?<!\\)\|").Select(cell => cell.Trim().Replace("\\|", "|")).ToList();
    }

    private static StickyNoteContent.BlockData[] Markdown(string text)
    {
        var lines = text.Split('\n');
        var result = new List<StickyNoteContent.BlockData>();
        for (int index = 0; index < lines.Length; index++)
        {
            string line = lines[index];
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                var body = new List<string>();
                for (index++; index < lines.Length && !lines[index].TrimStart().StartsWith("```", StringComparison.Ordinal); index++) body.Add(lines[index]);
                if (body.Count > 0) result.Add(Code(string.Join("\n", body)));
            }
            else if (line.Contains('|') && index + 1 < lines.Length && MdSeparator.IsMatch(lines[index + 1]))
            {
                var rows = new List<List<string>> { MdRow(line) };
                int columns = rows[0].Count;
                for (index += 2; index < lines.Length && lines[index].Contains('|') && lines[index].Trim().Length > 0; index++) rows.Add(MdRow(lines[index]));
                index--;
                if (!NoteTable.Fits(rows.Count, columns)) return [];
                var cells = rows.SelectMany((row, number) => Enumerable.Range(0, columns)
                    .Select(column => new[] { new StickyNoteContent.BlockData("text", MdInlines(column < row.Count ? row[column] : "", number == 0)) })).ToArray();
                result.Add(new("table", Items: cells, Columns: columns));
            }
            else if (MdBullet.IsMatch(line) || MdNumber.IsMatch(line))
            {
                bool numbered = MdNumber.IsMatch(line);
                var items = new List<StickyNoteContent.BlockData[]>();
                for (; index < lines.Length && (numbered ? MdNumber : MdBullet).Match(lines[index]) is { Success: true } item; index++)
                    items.Add([new("text", MdInlines(item.Groups[1].Value))]);
                index--;
                result.Add(new("list", Items: items.ToArray(), Numbered: numbered));
            }
            else if (MdHeading.Match(line) is { Success: true } heading) result.Add(new("text", MdInlines(heading.Groups[1].Value, true)));
            else if (line.Trim().Length > 0) result.Add(new("text", MdInlines(line.Trim())));
            else if (result.Count > 0 && result[^1].Kind == "text" && index + 1 < lines.Length && lines[index + 1].Trim().Length > 0)
                result.Add(new("text", []));
        }
        return result.ToArray();
    }

    private static string Fragment(string html)
    {
        const string start = "<!--StartFragment-->", end = "<!--EndFragment-->";
        int from = html.IndexOf(start, StringComparison.Ordinal), to = html.IndexOf(end, StringComparison.Ordinal);
        return from >= 0 && to > from ? html[(from + start.Length)..to] : html;
    }

    internal static StickyNoteContent.InlineData[] Inlines(string text)
    {
        var result = new List<StickyNoteContent.InlineData>();
        foreach (string line in text.Split('\n'))
        {
            if (result.Count > 0) result.Add(new("line"));
            result.Add(new("run", line));
        }
        return result.ToArray();
    }

    private static StickyNoteContent.BlockData Code(string text) =>
        new("code", Inlines(text.Replace("\t", "    ")));

    private static StickyNoteContent.BlockData? ParseTable(string text, bool lenient, bool inCell = false)
    {
        var rows = ParseTsv(text);
        int columns = rows.Max(row => row.Count);
        if (!NoteTable.Fits(rows.Count, columns)) return null;
        if (columns < 2 && !(inCell && lenient && rows.Count > 1)) return null;
        if (!lenient && ((!inCell && rows.Count < 2) || rows.Any(row => row.Count != columns))) return null;
        var cells = rows.SelectMany(row => row.Concat(Enumerable.Repeat("", columns - row.Count)))
            .Select(value => new[] { new StickyNoteContent.BlockData("text", Inlines(value)) }).ToArray();
        return new("table", Items: cells, Columns: columns);
    }

    // Tab-separated values as Excel, Sheets and browsers put them on the clipboard.
    private static List<List<string>> ParseTsv(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        int index = 0;
        while (true)
        {
            string value;
            if (index < text.Length && text[index] == '"' && TryQuoted(text, index, out value, out int next)) index = next;
            else
            {
                int end = index;
                while (end < text.Length && text[end] != '\t' && text[end] != '\n') end++;
                value = text[index..end];
                index = end;
            }
            row.Add(value);
            if (index >= text.Length) { rows.Add(row); return rows; }
            if (text[index++] == '\t') continue;
            rows.Add(row);
            row = [];
        }
    }

    private static bool TryQuoted(string text, int start, out string value, out int next)
    {
        var builder = new StringBuilder();
        for (int index = start + 1; index < text.Length; index++)
        {
            if (text[index] != '"') { builder.Append(text[index]); continue; }
            if (index + 1 < text.Length && text[index + 1] == '"') { builder.Append('"'); index++; continue; }
            if (index + 1 == text.Length || text[index + 1] is '\t' or '\n')
            {
                value = builder.ToString();
                next = index + 1;
                return true;
            }
            break;
        }
        value = "";
        next = start;
        return false;
    }

    private static bool LooksLikeCode(string text)
    {
        var lines = text.Split('\n').Where(line => line.Trim().Length > 0).ToArray();
        if (lines.Length < 2) return false;
        int strong = lines.Count(line => Strong.IsMatch(line));
        int indented = lines.Count(line => line.StartsWith("  ") || line.StartsWith("\t", StringComparison.Ordinal));
        return strong * 2 >= lines.Length || strong >= 1 && indented * 2 >= lines.Length;
    }
}
