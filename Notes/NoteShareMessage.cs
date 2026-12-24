using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Sputnik;

internal sealed class NoteShareMessage
{
    private readonly StringBuilder text = new();
    private readonly StringBuilder html = new();
    private readonly List<(int Offset, int Length, string Style)> tags = [];
    public string Text => text.ToString();
    public bool HasFormatting { get; private set; }

    // Only the part of the note inside this range is shared; null means the whole document.
    private readonly TextRange? selection;

    public NoteShareMessage(FlowDocument document, TextRange? selection = null)
    {
        this.selection = selection is { IsEmpty: false } ? selection : null;
        WriteBlocks(document.Blocks);
    }

    private bool Overlaps(TextElement element) => selection is null ||
        (element.ContentStart.CompareTo(selection.End) < 0 && element.ContentEnd.CompareTo(selection.Start) > 0);

    private void WriteBlocks(BlockCollection blocks, string indent = "")
    {
        bool first = true;
        foreach (Block block in blocks)
        {
            if (!Overlaps(block)) continue;
            if (!first) text.Append('\n');
            first = false;
            switch (block)
            {
                case Paragraph paragraph:
                    html.Append("<div>");
                    if (paragraph.Inlines.Count == 0) html.Append("<br>");
                    WriteInlines(paragraph.Inlines, false, false);
                    html.Append("</div>");
                    break;
                case Section section:
                    WriteBlocks(section.Blocks, indent);
                    break;
                case List list:
                    HasFormatting = true;
                    bool numbered = list.MarkerStyle == TextMarkerStyle.Decimal;
                    int index = list.StartIndex;
                    html.Append(numbered ? $"<ol start=\"{index}\">" : "<ul>");
                    bool firstItem = true;
                    foreach (var item in list.ListItems)
                    {
                        if (!Overlaps(item)) { index++; continue; }
                        if (!firstItem) text.Append('\n');
                        firstItem = false;
                        text.Append(indent).Append(numbered ? $"{index++}. " : "• ");
                        html.Append("<li>");
                        WriteBlocks(item.Blocks, indent + "  ");
                        html.Append("</li>");
                    }
                    html.Append(numbered ? "</ol>" : "</ul>");
                    break;
                case Table table:
                    HasFormatting = true;
                    html.Append("<table>");
                    bool firstRow = true;
                    foreach (var row in table.RowGroups.SelectMany(group => group.Rows).Where(Overlaps))
                    {
                        if (!firstRow) text.Append('\n');
                        firstRow = false;
                        html.Append("<tr>");
                        foreach (var cell in row.Cells)
                        {
                            if (cell != row.Cells[0]) text.Append(" | ");
                            html.Append("<td>");
                            WriteBlocks(cell.Blocks);
                            html.Append("</td>");
                        }
                        html.Append("</tr>");
                    }
                    html.Append("</table>");
                    break;
            }
        }
    }

    private void WriteInlines(InlineCollection inlines, bool underline, bool strike)
    {
        foreach (Inline inline in inlines)
        {
            if (!Overlaps(inline) && inline is not LineBreak) continue;
            if (inline is LineBreak && selection is not null &&
                (inline.ElementStart.CompareTo(selection.Start) < 0 || inline.ElementEnd.CompareTo(selection.End) > 0)) continue;
            bool under = underline || inline.TextDecorations?.Any(d => d.Location == TextDecorationLocation.Underline) == true;
            bool crossed = strike || inline.TextDecorations?.Any(d => d.Location == TextDecorationLocation.Strikethrough) == true;
            switch (inline)
            {
                case Span span:
                    WriteInlines(span.Inlines, under, crossed);
                    break;
                case LineBreak:
                    text.Append('\n');
                    html.Append("<br>");
                    break;
                case InlineUIContainer container when StickyNoteContent.CheckIn(container) is { } check:
                    string marker = check.IsChecked == true ? "[x] " : "[ ] ";
                    text.Append(marker);
                    html.Append(marker);
                    break;
                case Run run when run.Text.Length > 0:
                    string value = ClippedText(run).Replace("\r\n", "\n").Replace('\r', '\n');
                    if (value.Length == 0) break;
                    string fragment = WebUtility.HtmlEncode(value).Replace("\n", "<br>");
                    var styles = new List<string>();
                    void Apply(bool enabled, string tag, string telegram)
                    {
                        if (!enabled) return;
                        fragment = $"<{tag}>{fragment}</{tag}>";
                        styles.Add(telegram);
                    }
                    Apply(run.FontWeight >= FontWeights.Bold, "b", "**");
                    Apply(run.FontStyle == FontStyles.Italic || run.FontStyle == FontStyles.Oblique, "i", "__");
                    Apply(under, "u", "^^");
                    Apply(crossed, "s", "~~");
                    Apply(StickyNoteContent.IsMono(run.FontFamily), "code", "`");
                    if (styles.Count != 0)
                    {
                        HasFormatting = true;
                        tags.Add((text.Length, value.Length, string.Join("\\", styles)));
                    }
                    text.Append(value);
                    html.Append(fragment);
                    break;
            }
        }
    }

    private string ClippedText(Run run)
    {
        if (selection is null) return run.Text;
        var start = run.ContentStart.CompareTo(selection.Start) < 0 ? selection.Start : run.ContentStart;
        var end = run.ContentEnd.CompareTo(selection.End) > 0 ? selection.End : run.ContentEnd;
        return start.CompareTo(end) >= 0 ? "" : new TextRange(start, end).Text;
    }

    public DataObject ClipboardData() => BuildClipboard(Text.Replace("\n", "\r\n"), true);

    internal DataObject TableClipboardData(string tsv) => BuildClipboard(tsv, false);

    private DataObject BuildClipboard(string plainText, bool withTags)
    {
        var data = new DataObject();
        data.SetText(plainText, TextDataFormat.UnicodeText);
        // CF_HTML offsets count UTF-8 bytes from the beginning of the header.
        const string header = "Version:1.0\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
        const string before = "<html><body><!--StartFragment-->";
        const string after = "<!--EndFragment--></body></html>";
        int start = string.Format(CultureInfo.InvariantCulture, header, 0, 0, 0, 0).Length;
        int fragmentStart = start + before.Length;
        string fragment = html.ToString();
        int fragmentEnd = fragmentStart + Encoding.UTF8.GetByteCount(fragment);
        string offsets = string.Format(CultureInfo.InvariantCulture, header, start, fragmentEnd + after.Length, fragmentStart, fragmentEnd);
        data.SetData(DataFormats.Html, new MemoryStream(Encoding.UTF8.GetBytes(offsets + before + fragment + after + "\0")), false);
        if (withTags && tags.Count > 0)
        {
            // Telegram Desktop reads LF text and UTF-16 ranges in Qt 5.1 QDataStream format.
            var stream = new MemoryStream();
            void WriteInt(int number)
            {
                stream.WriteByte((byte)(number >> 24));
                stream.WriteByte((byte)(number >> 16));
                stream.WriteByte((byte)(number >> 8));
                stream.WriteByte((byte)number);
            }
            WriteInt(tags.Count);
            foreach (var tag in tags)
            {
                WriteInt(tag.Offset);
                WriteInt(tag.Length);
                byte[] name = Encoding.BigEndianUnicode.GetBytes(tag.Style);
                WriteInt(name.Length);
                stream.Write(name, 0, name.Length);
            }
            stream.Position = 0;
            data.SetData("application/x-td-field-text", new MemoryStream(Encoding.UTF8.GetBytes(Text)), false);
            data.SetData("application/x-td-field-tags", stream, false);
        }
        return data;
    }
}
