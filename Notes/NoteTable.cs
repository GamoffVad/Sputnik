using static Sputnik.StickyNoteContent;

namespace Sputnik;

// Coordinates are zero-based. The serialized cells are in row-major order.
internal readonly record struct CellRange(int Row, int Column, int Rows = 1, int Columns = 1)
{
    internal int Bottom => Row + Rows;
    internal int Right => Column + Columns;
    internal bool Contains(int row, int column) => row >= Row && row < Bottom && column >= Column && column < Right;
}

internal sealed class NoteTable(BlockData block)
{
    internal const int MaxColumns = 30, MaxCells = 3000;
    internal int Columns => block.Columns;
    internal int Rows => block.Items!.Length / Columns;
    internal CellRange All => new(0, 0, Rows, Columns);
    internal BlockData[] this[int row, int column] => block.Items![row * Columns + column];

    internal static bool Fits(int rows, int columns) =>
        columns is > 0 and <= MaxColumns && rows > 0 && rows <= MaxCells / columns;

    internal static bool ValidWidths(double[]? widths, int columns) =>
        widths?.Length == columns && widths.All(w => w is > 0 and <= 100_000);

    private static BlockData[] Empty() => [new("text", [])];

    private static BlockData Build(int rows, int columns, Func<int, int, BlockData[]> cell, double[]? widths)
    {
        if (!Fits(rows, columns)) throw new ArgumentOutOfRangeException(nameof(rows));
        var cells = new BlockData[rows * columns][];
        for (int i = 0; i < cells.Length; i++) cells[i] = cell(i / columns, i % columns);
        return new("table", Items: cells, Columns: columns, ColumnWidths: widths);
    }

    internal static BlockData Create(int rows, int columns) => Build(rows, columns, (_, _) => Empty(), null);

    // A long address or token should never claim the entire page. Both short labels
    // and ordinary sentences get a useful share, even before the first resize.
    internal double[] AutoWidths()
    {
        var result = Enumerable.Repeat(12d, Columns).ToArray();
        for (int i = 0; i < block.Items!.Length; i++)
        {
            int column = i % Columns;
            if (result[column] >= 36) continue;
            foreach (string line in StickyNotes.Lines(block.Items[i]))
            {
                double width = line.Contains(' ') ? Math.Min(26, line.Length * .85) : line.Length + 1;
                result[column] = Math.Max(result[column], Math.Min(36, width));
            }
        }
        return result;
    }

    internal double[] Widths => ValidWidths(block.ColumnWidths, Columns) ? block.ColumnWidths! : AutoWidths();
    internal BlockData Equalize() => block with { ColumnWidths = Enumerable.Repeat(1d, Columns).ToArray() };
    internal BlockData AutoFit() => block with { ColumnWidths = AutoWidths() };

    // Move one boundary, keeping the neighbouring pair's total and every other
    // column unchanged. Retain the ratios as the note grows or shrinks.
    internal BlockData MoveBoundary(int left, double fraction)
    {
        var widths = (double[])Widths.Clone();
        double pair = widths[left] + widths[left + 1];
        widths[left] = pair * Compatibility.Clamp(fraction, .05, .95);
        widths[left + 1] = pair - widths[left];
        return block with { ColumnWidths = widths };
    }

    internal BlockData InsertRow(int index) => Build(Rows + 1, Columns,
        (r, c) => r == index ? Empty() : this[r < index ? r : r - 1, c], Widths);

    internal BlockData DeleteRows(int index, int count) => Build(Rows - count, Columns,
        (r, c) => this[r < index ? r : r + count, c], Widths);

    internal BlockData InsertColumn(int index)
    {
        var widths = Widths.ToList();
        widths.Insert(index, widths.Average());
        return Build(Rows, Columns + 1, (r, c) => c == index ? Empty() : this[r, c < index ? c : c - 1], widths.ToArray());
    }

    internal BlockData DeleteColumns(int index, int count) => Build(Rows, Columns - count,
        (r, c) => this[r, c < index ? c : c + count], Widths.Where((_, c) => c < index || c >= index + count).ToArray());

    internal BlockData Copy(CellRange area) => Build(area.Rows, area.Columns,
        (r, c) => this[area.Row + r, area.Column + c], Widths.Skip(area.Column).Take(area.Columns).ToArray());

    internal BlockData Clear(CellRange area) => Build(Rows, Columns,
        (r, c) => area.Contains(r, c) ? Empty() : this[r, c], Widths);

    internal BlockData Fill(CellRange area, BlockData[] value) => Build(Rows, Columns,
        (r, c) => area.Contains(r, c) ? value : this[r, c], Widths);

    internal BlockData? Paste(int row, int column, NoteTable source)
    {
        var area = new CellRange(row, column, source.Rows, source.Columns);
        int rows = Math.Max(Rows, area.Bottom), columns = Math.Max(Columns, area.Right);
        if (!Fits(rows, columns)) return null;
        var widths = Widths;
        return Build(rows, columns, (r, c) => area.Contains(r, c)
            ? source[r - row, c - column] : r < Rows && c < Columns ? this[r, c] : Empty(),
            widths.Concat(Enumerable.Repeat(widths.Average(), columns - Columns)).ToArray());
    }

    internal string ToTsv()
    {
        static string Field(BlockData[] blocks)
        {
            string value = string.Join("\n", StickyNotes.Lines(blocks)).Replace("\r\n", "\n").Replace('\r', '\n');
            return value.IndexOfAny(['\t', '\n', '"']) < 0 ? value : "\"" + value.Replace("\"", "\"\"") + "\"";
        }
        return string.Join("\r\n", Enumerable.Range(0, Rows).Select(r =>
            string.Join("\t", Enumerable.Range(0, Columns).Select(c => Field(this[r, c])))));
    }
}
