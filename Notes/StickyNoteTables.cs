using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using static Sputnik.StickyNoteContent;

namespace Sputnik;

internal sealed partial class StickyNoteWindow
{
    private sealed record TableTarget(Table Table, CellRange Area, bool WholeCells = false)
    {
        internal TableRowCollection Rows => Table.RowGroups[0].Rows;
        internal int Columns => Rows[0].Cells.Count;
        internal NoteTable Read() => new(ReadTable(Table));
    }

    private static TableTarget? TargetAt(TableCell? cell)
    {
        if (cell?.Parent is not TableRow row || row.Parent is not TableRowGroup group ||
            group.Parent is not Table { RowGroups.Count: 1 } table || row.Cells.Count != group.Rows[0].Cells.Count) return null;
        return new(table, new(group.Rows.IndexOf(row), row.Cells.IndexOf(cell)));
    }

    private TableTarget? CurrentTable()
    {
        var selection = editor.Selection;
        var cell = CellAt(selection.Start);
        var target = TargetAt(cell);
        if (target is null || selection.IsEmpty) return target;
        var end = CellAt(selection.End);
        if (end == cell) return target;
        // A WPF cell selection ends at the *next* cell's insertion point, or
        // inside TableRow after its last cell. The endpoint is not part of it.
        var lastRow = (end?.Parent ?? selection.End.Parent) as TableRow;
        if (lastRow?.Parent != target.Table.RowGroups[0]) return null;
        int bottom = target.Rows.IndexOf(lastRow!) + 1;
        int right = end is null ? lastRow!.Cells.Count : lastRow!.Cells.IndexOf(end);
        var start = target.Area;
        if (right <= start.Column || bottom <= start.Row || right > target.Columns) return null;
        return new(target.Table, new(start.Row, start.Column, bottom - start.Row, right - start.Column), true);
    }

    private void FocusCell(Table table, int row, int column)
    {
        var rows = table.RowGroups[0].Rows;
        var cells = rows[Math.Min(row, rows.Count - 1)].Cells;
        var cell = cells[Math.Min(column, cells.Count - 1)];
        editor.CaretPosition = cell.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
    }

    // Only the affected table changes. A single undo unit restores the table,
    // its column collection and the caret, without replacing the document.
    private void ReplaceTable(TableTarget target, BlockData block, int row, int column)
    {
        var current = target.Table;
        if (current.Parent is null) return;
        var next = WriteTable(block, Check);
        next.FontSize = noteFontSize * .9;
        editor.BeginChange();
        try
        {
            current.SiblingBlocks.InsertBefore(current, next);
            current.SiblingBlocks.Remove(current);
            FocusCell(next, row, column);
        }
        finally { editor.EndChange(); }
    }

    private void InsertTable(int rows, int columns)
    {
        if (CellAt(editor.Selection.Start) is not null || CellAt(editor.Selection.End) is not null) return;
        InsertPastedBlocks([NoteTable.Create(rows, columns)], focusTable: true);
    }

    private void LeaveTable(Table table, bool delete = false)
    {
        editor.BeginChange();
        try
        {
            if (table.NextBlock is not Paragraph next)
            {
                next = new Paragraph();
                table.SiblingBlocks.InsertAfter(table, next);
            }
            editor.CaretPosition = next.ContentStart;
            if (delete) table.SiblingBlocks.Remove(table);
        }
        finally { editor.EndChange(); }
    }

    private bool HandleTableKey(Key key, ModifierKeys modifiers)
    {
        if (key == Key.Escape && columnDrag is not null)
        {
            EndColumnDrag(false);
            return true;
        }
        if (key is not (Key.Tab or Key.Enter or Key.Delete or Key.Back) || CurrentTable() is not { } target) return false;
        var area = target.Area;
        if (key == Key.Enter && modifiers == ModifierKeys.Control)
        {
            LeaveTable(target.Table);
            return true;
        }
        if (key is Key.Delete or Key.Back && modifiers == ModifierKeys.None && target.WholeCells)
        {
            ReplaceTable(target, target.Read().Clear(area), area.Row, area.Column);
            return true;
        }
        if (key != Key.Tab || modifiers is not (ModifierKeys.None or ModifierKeys.Shift)) return false;
        bool back = modifiers == ModifierKeys.Shift;
        int columns = target.Columns, rows = target.Rows.Count;
        int index = back ? area.Row * columns + area.Column - 1 : (area.Bottom - 1) * columns + area.Right;
        if (index < 0)
        {
            if (target.Table.PreviousBlock is Paragraph previous) editor.CaretPosition = previous.ContentEnd;
            else FocusCell(target.Table, 0, 0);
        }
        else if (index < rows * columns) FocusCell(target.Table, index / columns, index % columns);
        else if (NoteTable.Fits(rows + 1, columns)) ReplaceTable(target, target.Read().InsertRow(rows), rows, 0);
        else LeaveTable(target.Table);
        return true;
    }

    private const string TableIcon = "M2 2H16V16H2Z M2 7H16 M8 7V16";
    private const string RowIcon = "M2 4H16V14H2Z M2 9H16";
    private const string ColumnIcon = "M3 3H15V15H3Z M9 3V15";

    private void AttachTableTools(UniformGrid toolbar)
    {
        var menu = new ContextMenu { Placement = PlacementMode.Top };
        menu.SetResourceReference(StyleProperty, "SputnikContextMenu");
        void ShowCommands()
        {
            if (CurrentTable() is not { } target) return;
            menu.Items.Clear();
            AddTableCommands(menu.Items, target);
            menu.IsOpen = true;
        }
        var button = Button(Glyph(TableIcon, "Link"), "Таблица", ShowCommands, 28);
        button.Width = double.NaN;
        button.ToolTip = "Таблица — строки, столбцы и ширина\nПотяните границу между столбцами, чтобы изменить ширину";
        menu.PlacementTarget = button;
        toolbar.Children.Add(button);
        void Update() => button.Visibility = CurrentTable() is null ? Visibility.Collapsed : Visibility.Visible;
        editor.SelectionChanged += (_, _) => Update();
        editor.TextChanged += (_, _) => Update();
        Update();

        editor.PreviewMouseRightButtonDown += (_, e) =>
        {
            var point = editor.GetPositionFromPoint(e.GetPosition(editor), true);
            if (point is null || !editor.Selection.IsEmpty && editor.Selection.Contains(point)) return;
            if (CellAt(point) is not null || CurrentTable() is not null)
                editor.CaretPosition = point;
        };
        CommandManager.AddPreviewCanExecuteHandler(editor, (_, e) =>
        {
            if (e.Command != ApplicationCommands.Copy || !editor.Selection.IsEmpty || CurrentTable() is null) return;
            e.CanExecute = true;
            e.Handled = true;
        });
        CommandManager.AddPreviewExecutedHandler(editor, TableClipboardCommand);
        AttachColumnDrag();
        Closing += (_, _) => { menu.IsOpen = false; EndColumnDrag(false); };
    }

    private MenuItem TableMenuItem()
    {
        if (CurrentTable() is { } target)
        {
            var item = Item("Таблица", null, icon: MenuGlyph(TableIcon, true));
            AddTableCommands(item.Items, target);
            return item;
        }
        var insert = Item("Вставить таблицу", null, enabled: CellAt(editor.Selection.Start) is null && CellAt(editor.Selection.End) is null,
            icon: MenuGlyph(TableIcon));
        foreach (var (rows, columns) in new[] { (2, 2), (3, 2), (3, 3), (4, 3), (4, 4) })
            insert.Items.Add(Item($"{columns} столбца × {rows} строки", () => InsertTable(rows, columns)));
        return insert;
    }

    private void AddTableCommands(ItemCollection items, TableTarget target)
    {
        var area = target.Area;
        int rows = target.Rows.Count, columns = target.Columns;
        bool canRow = NoteTable.Fits(rows + 1, columns), canColumn = NoteTable.Fits(rows, columns + 1);
        void AddRow(int at) => ReplaceTable(target, target.Read().InsertRow(at), at, area.Column);
        void AddColumn(int at) => ReplaceTable(target, target.Read().InsertColumn(at), area.Row, at);
        void Apply(BlockData block) => ReplaceTable(target, block, area.Row, area.Column);

        items.Add(Item("Вставить строку выше", () => AddRow(area.Row), enabled: canRow, icon: MenuGlyph("M2 9H16V15H2Z M6 5H12 M9 2V8")));
        items.Add(Item("Вставить строку ниже", () => AddRow(area.Bottom), enabled: canRow, icon: MenuGlyph("M2 2H16V8H2Z M6 12H12 M9 9V15")));
        items.Add(Item("Вставить столбец слева", () => AddColumn(area.Column), enabled: canColumn, icon: MenuGlyph("M9 2H15V16H9Z M2 9H8 M5 6V12")));
        items.Add(Item("Вставить столбец справа", () => AddColumn(area.Right), enabled: canColumn, icon: MenuGlyph("M2 2H8V16H2Z M9 9H15 M12 6V12")));
        items.Add(Divider());
        items.Add(Item("Выровнять столбцы", () => Apply(target.Read().Equalize()), enabled: columns > 1, icon: MenuGlyph(ColumnIcon)));
        items.Add(Item("Подобрать ширину", () => Apply(target.Read().AutoFit()), enabled: columns > 1,
            icon: MenuGlyph("M1 3V15 M17 3V15 M4 9H14 M7 6L4 9L7 12 M11 6L14 9L11 12")));
        var copy = Item("Копировать", null, icon: MenuGlyph("M5 5H15V15H5Z M2 12V2H12"));
        copy.Items.Add(Item(target.WholeCells ? "Выделенные ячейки" : "Ячейку", () => CopyCells(target, area)));
        copy.Items.Add(Item(area.Rows > 1 ? "Строки" : "Строку", () => CopyCells(target, new(area.Row, 0, area.Rows, columns)), icon: MenuGlyph(RowIcon)));
        copy.Items.Add(Item(area.Columns > 1 ? "Столбцы" : "Столбец", () => CopyCells(target, new(0, area.Column, rows, area.Columns)), icon: MenuGlyph(ColumnIcon)));
        copy.Items.Add(Item("Всю таблицу", () => CopyCells(target, new(0, 0, rows, columns)), icon: MenuGlyph(TableIcon)));
        items.Add(copy);
        items.Add(Item("Вставить из буфера", () => ApplicationCommands.Paste.Execute(null, editor), "Ctrl+V",
            icon: MenuGlyph("M4 3H12V14H4Z M6 3V1.5H10V3 M6.5 7H9.5 M6.5 10H9.5")));
        var remove = Item("Удалить", null, icon: MenuGlyph("M3 5H15 M7 5V2H11V5 M5 5L6 16H12L13 5"));
        remove.Items.Add(Item(area.Rows > 1 ? "Строки" : "Строку", () => Apply(target.Read().DeleteRows(area.Row, area.Rows)),
            enabled: area.Rows < rows, icon: MenuGlyph(RowIcon)));
        remove.Items.Add(Item(area.Columns > 1 ? "Столбцы" : "Столбец", () => Apply(target.Read().DeleteColumns(area.Column, area.Columns)),
            enabled: area.Columns < columns, icon: MenuGlyph(ColumnIcon)));
        remove.Items.Add(Item("Всю таблицу", () => LeaveTable(target.Table, true), icon: MenuGlyph(TableIcon)));
        items.Add(remove);
        items.Add(Divider());
        items.Add(Item("Выйти из таблицы", () => LeaveTable(target.Table), "Ctrl+Enter", icon: MenuGlyph("M15 4V12H3 M7 8L3 12L7 16")));
    }
}
