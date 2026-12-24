#nullable enable
using System;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Sputnik;
using static Sputnik.StickyNoteContent;

static partial class Checks
{
    // Use the real WPF paste pipeline with a local IDataObject. The user's
    // system clipboard is never read or overwritten by these tests.
    private static void Paste(RichTextBox editor, IDataObject data)
    {
        var type = typeof(RichTextBox).Assembly.GetType("System.Windows.Documents.TextEditorCopyPaste")!;
        var textEditor = typeof(RichTextBox).GetProperty("TextEditor", Flags)!.GetValue(editor,null);
        var apply = type.GetMethod("_DoPaste", BindingFlags.Static | BindingFlags.NonPublic)!;
        editor.BeginChange();
        try { apply.Invoke(null, [textEditor, data, false]); }
        finally { editor.EndChange(); }
    }

    private static DataObject Picture()
    {
        var pixels = new byte[48 * 24 * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 180; pixels[i + 1] = 110; pixels[i + 2] = 45; pixels[i + 3] = 255;
        }
        var image = BitmapSource.Create(48,24,96,96,PixelFormats.Bgra32,null,pixels,48 * 4);
        var data = new DataObject(DataFormats.Bitmap, image);
        data.SetData("PNG", new MemoryStream(ToPng(image)), false);
        return data;
    }

    private static void CheckNoteUndo(string output)
    {
        var cases = new (string Name, DataObject Value, string Kind)[]
        {
            ("text", new(DataFormats.UnicodeText,"Вставленный текст"), "text"),
            ("multiline", new(DataFormats.UnicodeText,"Один\r\nДва\r\nТри"), "text"),
            ("rich", new(DataFormats.Rtf,@"{\rtf1\ansi \b Rich\b0\par Text}"), "text"),
            ("code", new(DataFormats.UnicodeText,"var x = 1;\r\nreturn x;"), "code"),
            ("table", new(DataFormats.UnicodeText,"Имя\tСсылка\r\nПример\thttps://example.com/\r\n"), "table"),
            ("image", Picture(), "image")
        };
        foreach (bool ruled in new[]{ true, false })
        foreach (var (name, value, kind) in cases)
        {
            string id = $"{name}, ruling={ruled}";
            BlockData[]? saved = null;
            var note = new StickyNoteWindow([new("text", [new("run","До фрагмент после",true)])],
                ()=>{}, data=>saved=data, ()=>{},null, _=>{}, false,_=>{},()=>[],()=>{},ruled:ruled);
            Outside(note);
            try
            {
                note.Show(); Layout(note);
                var editor = Field<RichTextBox>(note,"editor");
                string Model() => JsonSerializer.Serialize(Read(editor.Document.Blocks));
                var before = Model();
                var paragraph = (Paragraph)editor.Document.Blocks.FirstBlock!;
                if (ruled) Check(paragraph.LineHeight == NoteRuling.LineSpacing &&
                    paragraph.LineStackingStrategy == LineStackingStrategy.BlockLineHeight, $"Invalid ruling before {id} ({paragraph.LineHeight})");
                var run = (Run)paragraph.Inlines.FirstInline!;
                editor.Selection.Select(run.ContentStart.GetPositionAtOffset(3)!, run.ContentStart.GetPositionAtOffset(11)!);
                Check(!editor.CanUndo,"Undo unexpectedly available in new note: "+id);
                Paste(editor,value);
                Layout(note); note.Flush();
                var after = Model();
                Check(after != before && after.Contains("\"Kind\":\""+kind+"\"") && JsonSerializer.Serialize(saved)==after, "Paste failed for "+id+" "+after);
                if (ruled) Capture(note,Path.Combine(output,"paste-"+name));
                Check(ApplicationCommands.Undo.CanExecute(null,editor),"Missing undo command for "+id);
                ApplicationCommands.Undo.Execute(null,editor);
                Layout(note); note.Flush();
                Check(Model()==before && JsonSerializer.Serialize(saved)==before, "One undo must restore saved selection for "+id+" "+Model());
                Check(!editor.CanUndo && editor.CanRedo, "Spurious undo step or lost redo after "+id);
                ApplicationCommands.Redo.Execute(null,editor);
                Layout(note); note.Flush();
                Check(Model()==after, "Redo must restore paste for "+id+" "+Model()+" expected "+after);
                if(name=="image")
                {
                    var reopened = new FlowDocument();
                    Write(reopened.Blocks, saved!, value=>new CheckBox{IsChecked=value});
                    Check(JsonSerializer.Serialize(Read(reopened.Blocks))==after,"Saved image did not reopen: "+id);
                }
                Check(editor.Undo(),"Second undo missing for "+id);
                Layout(note);
                Check(Model()==before && !editor.CanUndo, "Repeated undo failed for "+id);
                Console.WriteLine("PASS paste and undo/redo/undo: "+id);
            }
            finally { note.Close(); }
        }
        StickyNoteContent.ClearImageCache();
    }
}
