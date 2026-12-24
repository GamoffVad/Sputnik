#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using Sputnik;
using static Sputnik.StickyNoteContent;

static partial class Checks
{
    static void CheckTables(string output)
    {
        const string example = "| Назначение | Ссылка |\n|---|---|\n| Универсальная подписка для двух программ | `https://example.com/items/main` |\n| Ещё одна подписка | `https://example.com/items/second` |";
        var sample = StickyNotePaste.Detect(example, null)!;
        BlockData[]? saved = null;
        StickyNoteWindow Open(BlockData[] blocks, string? color = "purple", bool ruled = true)
        {
            var window = new StickyNoteWindow(blocks, ()=>{}, value=>saved=value, ()=>{}, color, _=>{}, false,_=>{},
                ()=>[], ()=>{},ruled:ruled, fontSize:16){Width=634, Height=297};
            Outside(window);
            window.Show();
            Layout(window);
            return window;
        }
        var note = Open(sample);
        RichTextBox Editor() => Field<RichTextBox>(note,"editor");
        Table Table() => Editor().Document.Blocks.OfType<Table>().Single();
        TableRowCollection Rows() => Table().RowGroups[0].Rows;
        TableCell Cell(int r,int c) => Rows()[r].Cells[c];
        TextPointer Start(int r,int c) => Cell(r,c).ContentStart.GetInsertionPosition(LogicalDirection.Forward);
        string Value(int r,int c) => new TextRange(Cell(r,c).ContentStart,Cell(r,c).ContentEnd).Text.TrimEnd('\r','\n');
        void Go(int r,int c) { Editor().CaretPosition = Start(r,c); Layout(note); }
        bool IsAt(int r,int c) => CellAt(Editor().CaretPosition)==Cell(r,c);
        Button Toolbar() => Find<Button>(note).Single(b => AutomationProperties.GetName(b)=="Таблица");
        void KeyPress(Key key, ModifierKeys mods = ModifierKeys.None)
        {
            Check((bool)Call(note,"HandleTableKey",key,mods)!, "Table did not handle "+key);
            Layout(note);
        }
        MenuItem GetCommand(params string[] labels)
        {
            var root = (MenuItem)Call(note,"TableMenuItem")!;
            foreach (string label in labels) root = root.Items.OfType<MenuItem>().Single(b => (string)b.Header==label);
            return root;
        }
        void Command(params string[] labels)
        {
            var item = GetCommand(labels);
            Check(item.IsEnabled,"Table action disabled: "+labels.Last());
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Layout(note);
        }
        string Model() => JsonSerializer.Serialize(Read(Editor().Document.Blocks));
        void UndoTo(string before)
        {
            string after = Model();
            Check(after!=before && Editor().Undo(), "Undo expected after table operation");
            Layout(note);
            Check(Model()==before, "Undo content mismatch: "+Model());
            Check(Editor().Redo(), "Redo missing after table operation");
            Layout(note);
            Check(Model()==after, "Redo changed table data");
        }
        double Divider(int row=0) => Start(row,1).GetCharacterRect(LogicalDirection.Forward).Left - Cell(row,1).Padding.Left;
        object Boundary(int row=0, double offset=0)
        {
            var position = Start(row,1).GetCharacterRect(LogicalDirection.Forward);
            return Call(note,"ColumnAt",new Point(Divider(row)+offset, position.Top+4)) ??
                throw new InvalidOperationException($"Divider hit test failed at {position}, offset {offset}, note {note.Width}");
        }
        try
        {
            Go(1,0);
            Check(Toolbar().IsVisible, "Missing contextual table tool");
            Check(ApplicationCommands.Copy.CanExecute(null,Editor()), "Ctrl+C should copy the current cell at a caret");
            Call(note,"Populate",Editor().ContextMenu);
            Check(Editor().ContextMenu.Items.OfType<MenuItem>().Any(item=>item.Header as string=="Таблица"),
                "Cell context menu is missing table actions");
            Capture(note,Path.Combine(output,"table"));
            Render(note,Path.Combine(output,"table-detail"),1.5);
            Check(note.PaperMargin.ActualWidth==24 && note.PaperMargin.HoleCenters().All(point =>
                point.X == 12 && point.Y + NotePaperMargin.HoleRadius < note.PaperMargin.ActualHeight),
                "Perforation must be centered in the wider margin");
            var menu = new ContextMenu();
            menu.SetResourceReference(FrameworkElement.StyleProperty,"SputnikContextMenu");
            Call(note,"AddTableCommands",menu.Items,Call(note,"CurrentTable"));
            menu.Measure(new Size(400,600)); menu.Arrange(new Rect(menu.DesiredSize)); menu.UpdateLayout();
            Render(menu,Path.Combine(output,"table-menu"));
            string initial = Model();
            double x = Divider();
            Check(x>220 && x<320,"Long link dominates automatic sizing");
            Check(Call(note,"ColumnAt", new Point(x,1)) is null, "Resize cursor above table");
            Boundary(1,-4); Boundary(1,4);
            Call(note,"MoveColumn",Boundary(),x+44);
            Layout(note);
            Check(Math.Abs(Divider()-x-44)<2, $"Resize should move the divider by 44 DIPs, actual {Divider()-x}");
            note.Flush();
            UndoTo(initial);
            note.Flush();
            string resized = Model();
            Check(JsonSerializer.Serialize(saved)==resized,"Widths were not saved");
            note.Close();
            note = Open(JsonSerializer.Deserialize<BlockData[]>(resized)!);
            Go(0,0);
            Check(Model()==resized && Math.Abs(Divider()-x-44)<2, "Width lost on reopen");
            note.Width=note.MinWidth;
            Capture(note,Path.Combine(output,"table-small"));
            Check(Divider()>100 && Divider()<175 && Toolbar().ActualWidth>=24, "Narrow note should reflow the table");
            Boundary();
            note.Width=634;
            Layout(note);
            Command("Выровнять столбцы");
            Check(Table().Columns[0].Width==Table().Columns[1].Width,"Equal column command failed");
            Command("Подобрать ширину");
            Check(Model()==initial,"Auto fit must recompute from cells");
            Console.WriteLine("PASS column hit box, drag, saved proportions on reopen and compact reflow, undo/redo, automatic sizing");

            Go(0,0);
            KeyPress(Key.Tab); Check(IsAt(0,1),"Tab lost target");
            KeyPress(Key.Tab); Check(IsAt(1,0),"Tab should wrap");
            KeyPress(Key.Tab,ModifierKeys.Shift); Check(IsAt(0,1),"Shift+Tab should wrap back");
            Go(2,1); KeyPress(Key.Tab);
            Check(IsAt(3,0) && Rows().Count==4,"Last Tab must append one row");
            UndoTo(initial);
            Go(3,0); Command("Удалить","Строку");
            Check(Model()==initial,"Delete row");
            Go(1,1); Command("Вставить строку выше");
            Check(IsAt(1,1) && Value(1,0)=="" && Value(2,1).EndsWith("/main"),"Insert above");
            Command("Удалить","Строку");
            Go(1,0); Command("Вставить строку ниже");
            Check(IsAt(2,0) && Value(2,0)=="","Insert below");
            Command("Удалить","Строку");
            Go(1,1); Command("Вставить столбец слева");
            Check(IsAt(1,1) && Value(1,1)=="" && Value(1,2).EndsWith("/main"),"Insert left");
            Command("Удалить","Столбец");
            Go(1,0); Command("Вставить столбец справа");
            Check(IsAt(1,1) && Value(1,1)=="" && Value(1,2).EndsWith("/main"),"Insert right");
            Command("Удалить","Столбец");
            Check(Model()==initial,"Insert/delete did not preserve the table");
            Go(1,1);
            var prior = Value(1,0);
            Paste(Editor(), new DataObject(DataFormats.UnicodeText,"A\tB\r\nC\tD\r\nE\tF\r\n"));
            Layout(note);
            Check(Value(1,0)==prior && Value(0,1)=="Ссылка" && Value(3,2)=="F" && Value(1,1)=="A" &&
                Value(0,2)=="" && Table().Columns.Count==3 && Rows().Count==4,"Paste must expand only the affected rectangle");
            UndoTo(initial);
            var grown = Model();
            Editor().Selection.Select(Start(1,1),Cell(2,2).ContentEnd.GetInsertionPosition(LogicalDirection.Backward));
            Call(note,"Populate",Editor().ContextMenu);
            var selected = Call(note,"CurrentTable")!;
            Check((CellRange)selected.GetType().GetProperty("Area",Flags)!.GetValue(selected,null)! == new CellRange(1,1,2,2),
                "WPF selection rectangle was misread");
            Call(note,"PasteSelection",selected,new DataObject(DataFormats.UnicodeText,"Новое"));
            Layout(note);
            Check(Value(1,1)=="Новое" && Value(2,2)=="Новое" && Value(3,1)=="E" && Value(1,0)==prior,"Fill selected rectangle");
            UndoTo(grown);
            Editor().Selection.Select(Start(1,0),Cell(2,1).ContentEnd.GetInsertionPosition(LogicalDirection.Backward));
            var range = Call(note,"CurrentTable")!;
            Check((CellRange)range.GetType().GetProperty("Area",Flags)!.GetValue(range,null)! == new CellRange(1,0,2,2), "Selection should exclude next unselected column");
            KeyPress(Key.Delete);
            Check(Value(1,0)=="" && Value(2,1)=="" && Value(2,2)=="Новое" && Value(3,1)=="E","Delete must clear only selected cells");
            Console.WriteLine("PASS Tab, Shift+Tab, append, four insertion directions, row/column deletion, rectangular paste/clear, undo/redo");

            var transfer = NoteTableClipboard.Create(ReadTable(Table()));
            Check(transfer.GetText().Contains("Назначение\tСсылка") && transfer.GetDataPresent(DataFormats.Html), "Missing spreadsheet text or HTML");
            Check(JsonSerializer.Serialize(NoteTableClipboard.Read(transfer))==JsonSerializer.Serialize(ReadTable(Table())), "Rich clipboard copy mismatch");
            var snapshot = Model();
            Go(0,0);
            KeyPress(Key.Enter,ModifierKeys.Control);
            Check(!Toolbar().IsVisible && CellAt(Editor().CaretPosition) is null, "Ctrl+Enter must leave table and hide tool");
            note.Close();
            note = Open([],null,false);
            Check(!Toolbar().IsVisible,"Table tool leaked into empty note");
            Paste(Editor(),transfer);
            Layout(note);
            Check(JsonSerializer.Serialize(new[]{ReadTable(Table())})==snapshot,"Cross-note paste changed data");
            Go(0,0);
            Capture(note,Path.Combine(output,"table-dark"));
            string previous = Model();
            Command("Удалить","Всю таблицу");
            Check(!Editor().Document.Blocks.OfType<Table>().Any() && !Toolbar().IsVisible,"Table deletion");
            UndoTo(previous);
            Command("2 столбца × 2 строки");
            Check(Rows().Count==2 && IsAt(0,0) && Toolbar().IsVisible,"New table insertion");
            Go(0,0); Command("Удалить","Строку"); Command("Удалить","Столбец");
            Check(!GetCommand("Удалить","Строку").IsEnabled && !GetCommand("Удалить","Столбец").IsEnabled, "Should protect final row/column");
            Console.WriteLine("PASS table clipboard, lossless paste between notes, Ctrl+Enter, toolbar, table insertion/deletion and final-cell guards");
            note.Close();
            var png = ((MemoryStream)Picture().GetData("PNG")!).ToArray();
            var rich = NoteTable.Create(2,2);
            rich.Items![0] = [new("text",[new("run","Формат",Bold:true,Italic:true,Underline:true,Size:18)])];
            rich.Items[1] = [new("text",[new("image",Png:png,Width:44)])];
            rich.Items[2] = [new("list",Items:[[new("text",[new("run","Один")])]],Numbered:true)];
            rich.Items[3] = [new("text",[new("check",Checked:true),new("run","Проверено")])];
            note=Open([rich]);
            Go(0,0);
            var richBefore=Model();
            Command("Вставить столбец справа");
            UndoTo(richBefore);
            Check(ReadTable(Table()).Items![2][0].Inlines![0].Png!.SequenceEqual(png),"Column insertion altered image");
            Go(0,1);
            Command("Удалить","Столбец");
            Check(Model()==richBefore,"Insert/delete column damaged formatted values");
            var richTransfer = NoteTableClipboard.Create(ReadTable(Table()));
            Check(JsonSerializer.Serialize(new[]{NoteTableClipboard.Read(richTransfer)})==richBefore, "Copy lost complex cell contents");
            Go(1,1);
            var checkbox = CheckIn((InlineUIContainer)((Paragraph)Cell(1,1).Blocks.FirstBlock!).Inlines.FirstInline!)!;
            note.Flush();
            checkbox.IsChecked=false;
            note.Flush();
            Check(saved![0].Items![3][0].Inlines![0].Checked==false,"Restored checkbox did not save");
            Console.WriteLine("PASS rich table undo with image, check mark, list, local formatting, cross-note copy");
            note.Close();
            var large = StickyNotePaste.Cells(string.Join("\n",Enumerable.Range(1,32).Select(i=>$"Строка {i}\tЗначение {i}")),null)!;
            note=Open([large]);
            Go(31,1);
            Editor().ScrollToEnd();
            Layout(note);
            Check(Editor().VerticalOffset>0,"Large table did not scroll");
            double old=Divider(31);
            Call(note,"MoveColumn",Boundary(31),old+24);
            Layout(note);
            Check(Math.Abs(Divider(31)-old-24)<2 && IsAt(31,0), "Cannot resize a scrolled table");
            Go(31,1);
            KeyPress(Key.Tab);
            Check(IsAt(32,0) && Rows().Count==33,"Final row creation in long table");
            Console.WriteLine("PASS bottom-of-table hit testing, resize and navigation after scrolling");
        }
        finally { note.Close(); }
    }
}
