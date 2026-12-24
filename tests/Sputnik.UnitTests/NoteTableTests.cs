using System.Text.Json;
using Xunit;
using static Sputnik.StickyNoteContent;

namespace Sputnik.UnitTests;

public class NoteTableTests
{
    private static BlockData Sample(string text = "A\tB\tC\n1\t2\t3\n4\t5\t6") => StickyNotePaste.Cells(text, null)!;

    [Fact]
    public void TabularClipboard_RoundTripsWhitespaceQuotesLineBreaksAndEmptyCells()
    {
        const string input = "  a  \t\"b\tc\"\t\r\n\"two\nlines\"\t\"\"\"quoted\"\"\"\tпроверка";
        var data = new NoteTable(Sample(input+"\r\n"));
        Assert.Equal(2, data.Rows);
        Assert.Equal(3, data.Columns);
        Assert.Equal(input, data.ToTsv());
        Assert.Equal("b\tc", data[0,1][0].Inlines![0].Text);
        Assert.Equal("line", data[1,0][0].Inlines![1].Kind);
    }

    [Fact]
    public void InCellPaste_RecognizesSingleRowsAndSpreadsheetColumnsButKeepsPlainTextIntact()
    {
        Assert.Equal(3, Sample("A\tB\tC").Columns);
        Assert.Equal(1, StickyNotePaste.Cells("A\r\nB\r\n","<table><tr><td>A</td></tr></table>")!.Columns);
        Assert.Null(StickyNotePaste.Cells("one\ntwo",null));
        Assert.Null(StickyNotePaste.Cells("multi\nline\ttext",null));
        Assert.Null(StickyNotePaste.Detect("A\tB\tC",null));
    }

    [Fact]
    public void MarkdownTable_KeepsStylesAndEscapedVerticalBars()
    {
        var pasted = Sample("| Имя | Адрес |\n|---|---|\n| Один \\| два | \u0060https://example.com/\u0060 |");
        var data = new NoteTable(pasted);
        Assert.Equal(2,data.Columns);
        Assert.True(data[0,0][0].Inlines![0].Bold);
        Assert.Equal("Один | два", data[1,0][0].Inlines![0].Text);
        Assert.True(data[1,1][0].Inlines![0].Mono);
    }

    [Fact]
    public void ColumnWidth_BoundsLongLinksAndKeepsUnchangedNeighbours()
    {
        var data = new NoteTable(Sample("Название\tАдрес\t№\nКороткое описание\t" + new string('x', 5000) + "\t1"));
        double[] auto = data.AutoWidths();
        Assert.True(auto[1] <= 3 * auto[0]);
        var moved = data.MoveBoundary(0,.63);
        Assert.Equal(auto[0]+auto[1], moved.ColumnWidths![0]+moved.ColumnWidths[1], 6);
        Assert.Equal(auto[2],moved.ColumnWidths[2]);
        Assert.True(data.MoveBoundary(0,-100).ColumnWidths![0]>0);
        Assert.True(data.MoveBoundary(0,100).ColumnWidths![1]>0);
        Assert.Equal(auto,new NoteTable(moved).AutoFit().ColumnWidths);
        Assert.Equal([1d,1d,1d],data.Equalize().ColumnWidths!);
    }

    [Fact]
    public void EditStructure_LeavesOriginalCellsAndWidthsUnchanged()
    {
        var initial = Sample() with {ColumnWidths = [10,20,30]};
        var table = new NoteTable(initial);
        var expanded = new NoteTable(new NoteTable(table.InsertColumn(1)).InsertRow(2));
        Assert.Equal("A\t\tB\tC\r\n1\t\t2\t3\r\n\t\t\t\r\n4\t\t5\t6",expanded.ToTsv());
        var restored = new NoteTable(new NoteTable(expanded.DeleteRows(2,1)).DeleteColumns(1,1));
        Assert.Equal(table.ToTsv(), restored.ToTsv());
        Assert.Equal(initial.ColumnWidths, restored.Widths);
        Assert.Same(initial.Items![4], restored[1,1]);
        var area = new CellRange(0,1,2,2);
        Assert.Equal("B\tC\r\n2\t3",new NoteTable(table.Copy(area)).ToTsv());
        Assert.Equal("A\t\t\r\n1\t\t\r\n4\t5\t6",new NoteTable(table.Clear(area)).ToTsv());
        Assert.Equal("A\tB\tC\r\n1\t2\t3\r\n4\t5\t6",table.ToTsv());
    }

    [Fact]
    public void Paste_ExtendsOnlyNeededRowsAndColumnsOrRejectsEntireOperation()
    {
        var target = new NoteTable(Sample());
        var source = new NoteTable(Sample("a\tb\r\nc\td"));
        var result = new NoteTable(target.Paste(2,2,source)!);
        Assert.Equal("A\tB\tC\t\r\n1\t2\t3\t\r\n4\t5\ta\tb\r\n\t\tc\td",result.ToTsv());
        Assert.Same(target[0,0],result[0,0]);
        Assert.Same(source[0,0],result[2,2]);
        var full = new NoteTable(NoteTable.Create(100,30));
        Assert.Null(full.Paste(0,29,source));
        Assert.Null(full.Paste(99,0,source));
        Assert.True(NoteTable.Fits(100,30));
        Assert.False(NoteTable.Fits(101,30));
        Assert.False(NoteTable.Fits(1,31));
        Assert.False(NoteTable.Fits(0,2));
    }

    [Fact]
    public void NoteFormat_SupportsOldContentAndRejectsBadWidths()
    {
        var old = Sample();
        var serialized = JsonSerializer.Serialize(old);
        Assert.DoesNotContain("ColumnWidths",serialized);
        Assert.Null(JsonSerializer.Deserialize<BlockData>(serialized)!.ColumnWidths);
        void Validate(BlockData data) => DataTransfer.Validate("notes",
            JsonSerializer.SerializeToNode(new[]{new StickyNotes.Note("qa",[data])})!);
        Validate(old);
        Validate(old with { ColumnWidths = [1,2.5,4] });
        Assert.Throws<InvalidOperationException>(()=>Validate(old with { ColumnWidths = [1,2] }));
        Assert.Throws<InvalidOperationException>(()=>Validate(old with { ColumnWidths = [1,0,3] }));
        Assert.False(NoteTable.ValidWidths([double.PositiveInfinity,2,3],3));
        Assert.False(NoteTable.ValidWidths([double.NaN,2,3],3));
    }
}
