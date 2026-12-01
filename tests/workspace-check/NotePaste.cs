using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

partial class Check
{
    static void NotePaste(string data)
    {
        var type = typeof(Sputnik.App).Assembly.GetType("Sputnik.StickyNotes")!;
        var notes = Activator.CreateInstance(type, data, new Action<Window>(w => w.ShowActivated = false), new Action(() => { }))!;
        var create = type.GetMethod("Create", Flags)!;
        Window CreateNote()
        {
            create.Invoke(notes, null);
            var note = Application.Current.Windows.Cast<Window>().Last(w => w.GetType().Name == "StickyNoteWindow");
            Layout(note);
            return note;
        }

        var source = CreateNote();
        var destination = CreateNote();
        try
        {
            var sourceEditor = Find<RichTextBox>(source).Single();
            var destinationEditor = Find<RichTextBox>(destination).Single();
            const BindingFlags staticMethods = BindingFlags.Static | BindingFlags.NonPublic;
            var wpf = typeof(RichTextBox).Assembly;
            var getEditor = wpf.GetType("System.Windows.Documents.TextEditor")!.GetMethod("_GetTextEditor", staticMethods)!;
            var copyPaste = wpf.GetType("System.Windows.Documents.TextEditorCopyPaste")!;
            var copy = copyPaste.GetMethod("_CreateDataObject", staticMethods)!;
            var paste = copyPaste.GetMethod("_DoPaste", staticMethods)!;
            // Use the WPF copy and paste pipeline with a local data object so the desktop clipboard is untouched.
            void Paste(IDataObject payload)
            {
                destinationEditor.SelectAll();
                paste.Invoke(null, [getEditor.Invoke(null, [destinationEditor]), payload, false]);
            }
            string Text() => new TextRange(destinationEditor.Document.ContentStart, destinationEditor.Document.ContentEnd).Text;

            const string sample = "Текст из заметки";
            sourceEditor.Selection.Text = sample;
            Layout(source);
            sourceEditor.SelectAll();
            sourceEditor.Selection.ApplyPropertyValue(TextElement.FontWeightProperty, FontWeights.Bold);
            var copied = (IDataObject)copy.Invoke(null, [getEditor.Invoke(null, [sourceEditor]), false])!;
            Assert(copied.GetDataPresent(DataFormats.Xaml, false), "Copy fixture must include WPF XAML");
            Paste(copied);
            Assert(Text().TrimEnd() == sample, "Text copied from a ruled note should paste successfully");

            var richText = new DataObject(DataFormats.Xaml,
                "<Span xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">Formatted</Span>");
            richText.SetData(DataFormats.Rtf, @"{\rtf1\ansi \b Formatted\b0}");
            Paste(richText);
            Assert(Text().TrimEnd() == "Formatted", "RTF text should paste successfully");
            Assert(Equals(destinationEditor.Selection.GetPropertyValue(TextElement.FontWeightProperty), FontWeights.Bold),
                "RTF text should keep bold formatting");

            using var package = new System.IO.MemoryStream();
            var packagedText = new DataObject(DataFormats.XamlPackage, package);
            packagedText.SetData(DataFormats.UnicodeText, "Первая строка\r\nВторая строка");
            Paste(packagedText);
            Assert(Text().TrimEnd() == "Первая строка\r\nВторая строка", "Unicode fallback should preserve line breaks");

            Paste(new DataObject(DataFormats.UnicodeText, "Имя\tЧисло\r\nА\t1"));
            Assert(destinationEditor.Document.Blocks.OfType<Table>().Single().RowGroups[0].Rows.Count == 2,
                "Tab-separated text should still paste as a table");
            Console.WriteLine("Note paste: ruled notes, rich text, Unicode fallback and tables passed.");
        }
        finally
        {
            source.Close();
            destination.Close();
        }
    }
}
