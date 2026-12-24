using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using static Sputnik.StickyNoteContent;

namespace Sputnik;

internal static class NoteTableClipboard
{
    // TSV for spreadsheets, CF_HTML for other rich editors, and the same
    // validated note format as import for lossless copies between notes.
    private const string Format = "Sputnik.NoteTable.1";

    internal static DataObject Create(BlockData block)
    {
        var document = new FlowDocument();
        Write(document.Blocks, [block], value => new CheckBox { IsChecked = value });
        var data = new NoteShareMessage(document).TableClipboardData(new NoteTable(block).ToTsv());
        var json = JsonSerializer.Serialize(new[] { new StickyNotes.Note("copy", [block]) });
        data.SetData(Format, new MemoryStream(Encoding.UTF8.GetBytes(json)), false);
        return data;
    }

    internal static BlockData? Read(IDataObject data)
    {
        try
        {
            if (!data.GetDataPresent(Format, false) || data.GetData(Format, false) is not MemoryStream stream ||
                stream.Length is <= 0 or > 64_000_000) return null;
            var array = JsonNode.Parse(Encoding.UTF8.GetString(stream.ToArray()).TrimEnd('\0'));
            if (array is not JsonArray { Count: 1 }) return null;
            DataTransfer.Validate("notes", array);
            return array.Deserialize<StickyNotes.Note[]>()![0].Content is [{ Kind: "table" } table] ? table : null;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or ExternalException or IOException
            or ArgumentException or FormatException or NotSupportedException or OverflowException) { return null; }
    }
}

internal sealed partial class StickyNoteWindow
{
    private void TableClipboardCommand(object sender, ExecutedRoutedEventArgs e)
    {
        if (e.Command != ApplicationCommands.Copy && e.Command != ApplicationCommands.Cut && e.Command != ApplicationCommands.Paste) return;
        if (CurrentTable() is not { } target) return;
        // A caret alone copies the cell. An ordinary text selection still
        // uses the rich editor's native clipboard and cut behaviour.
        if (!target.WholeCells && !(editor.Selection.IsEmpty && e.Command == ApplicationCommands.Copy)) return;
        e.Handled = true;
        // WPF suppresses its Pasting event for a rectangular cell selection.
        if (e.Command == ApplicationCommands.Paste)
        {
            try
            {
                if (Clipboard.GetDataObject() is { } data) PasteSelection(target, data);
            }
            catch (ExternalException) { MessageBox.Show(this, "Буфер обмена занят. Повторите вставку.", "Спутник"); }
            return;
        }
        var area = target.Area;
        if (CopyCells(target, area) && e.Command == ApplicationCommands.Cut)
            ReplaceTable(target, target.Read().Clear(area), area.Row, area.Column);
    }

    private void PasteSelection(TableTarget target, IDataObject data)
    {
        string? text = ReadClipboardText(data, DataFormats.UnicodeText) ?? ReadClipboardText(data, DataFormats.Text);
        var source = NoteTableClipboard.Read(data) ?? StickyNotePaste.Cells(text, ReadClipboardText(data, DataFormats.Html));
        if (source is not null) { PasteCells(target, source); return; }
        var area = target.Area;
        if (text is null)
        {
            if (ClipboardImage(data) is { } picture)
            {
                FocusCell(target.Table, area.Row, area.Column);
                TryInsertImage(picture);
            }
            return;
        }
        if (text.Length > StickyNotePaste.MaxChars || text.Length * area.Rows * area.Columns > 1_000_000 || text.Contains('\t'))
        {
            MessageBox.Show(this, "Не удалось распределить данные по ячейкам. Скопируйте меньший прямоугольный фрагмент.", "Спутник");
            return;
        }
        var lines = StickyNotePaste.Inlines(text.Replace("\r\n", "\n").Replace('\r', '\n'));
        ReplaceTable(target, target.Read().Fill(area, [new("text", lines)]), area.Row, area.Column);
    }

    private bool CopyCells(TableTarget target, CellRange area)
    {
        try
        {
            var data = NoteTableClipboard.Create(target.Read().Copy(area));
            Clipboard.SetDataObject(data, true);
            return true;
        }
        catch (Exception error) when (error is ExternalException or IOException or InvalidOperationException or NotSupportedException)
        {
            MessageBox.Show(this, "Не удалось скопировать ячейки. Повторите попытку.", "Спутник");
            return false;
        }
    }

    private void PasteCells(TableTarget target, BlockData source)
    {
        var area = target.Area;
        var result = target.Read().Paste(area.Row, area.Column, new NoteTable(source));
        if (result is null)
        {
            MessageBox.Show(this, $"В таблице может быть до {NoteTable.MaxColumns} столбцов и {NoteTable.MaxCells} ячеек. Выберите меньший фрагмент.", "Спутник");
            return;
        }
        ReplaceTable(target, result, area.Row, area.Column);
    }
}
