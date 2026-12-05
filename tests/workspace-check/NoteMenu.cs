using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

// Right-click menu of a note and sharing of the selected fragment only.
partial class Check
{
    static void NoteMenu(string data)
    {
        var assembly = typeof(Sputnik.App).Assembly;
        var type = assembly.GetType("Sputnik.StickyNotes")!;
        var notes = Activator.CreateInstance(type, data, new Action<Window>(w => w.ShowActivated = false), new Action(() => { }))!;
        type.GetMethod("Create", Flags)!.Invoke(notes, null);
        var note = Application.Current.Windows.Cast<Window>().Last(w => w.GetType().Name == "StickyNoteWindow");
        Layout(note);
        {
            var shot = new System.Windows.Media.Imaging.RenderTargetBitmap((int)note.ActualWidth, (int)note.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            shot.Render(note);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(shot));
            System.IO.Directory.CreateDirectory("artifacts/workspace-check");
            using var f = System.IO.File.Create("artifacts/workspace-check/note-header.png"); enc.Save(f);
        }
        try
        {
            var editor = Find<RichTextBox>(note).Single();
            editor.Document.Blocks.Clear();
            var first = new Paragraph(new Run("Первая строка заметки"));
            var second = new Paragraph(new Run("Вторая ") { FontWeight = FontWeights.Bold });
            second.Inlines.Add(new Run("строка ссылка"));
            editor.Document.Blocks.Add(first);
            editor.Document.Blocks.Add(second);
            Layout(note);

            string Shared()
            {
                var message = note.GetType().GetMethod("CurrentShareMessage", Flags)!.Invoke(note, null)!;
                return (string)message.GetType().GetProperty("Text")!.GetValue(message)!;
            }

            Assert(Shared() == "Первая строка заметки\nВторая строка ссылка", "Without a selection the whole note is shared: " + Shared());
            var run = (Run)first.Inlines.FirstInline!;
            editor.Selection.Select(run.ContentStart.GetPositionAtOffset(7)!, run.ContentStart.GetPositionAtOffset(13)!);
            Assert(Shared() == "строка", "A selection inside one run shares only that text: " + Shared());
            editor.Selection.Select(run.ContentStart.GetPositionAtOffset(7)!, ((Run)second.Inlines.FirstInline!).ContentStart.GetPositionAtOffset(3)!);
            Assert(Shared() == "строка заметки\nВто", "A selection across paragraphs shares only the covered text: " + Shared());
            editor.SelectAll();
            Assert(Shared() == "Первая строка заметки\nВторая строка ссылка", "Select all shares everything: " + Shared());

            editor.Selection.Select(run.ContentStart.GetPositionAtOffset(7)!, run.ContentStart.GetPositionAtOffset(13)!);
            var menu = editor.ContextMenu!;
            note.GetType().GetMethod("Populate", Flags)!.Invoke(note, [menu]);
            var headers = menu.Items.OfType<MenuItem>().Select(i => i.Header?.ToString()).ToArray();
            Assert(headers.Contains("Поделиться выделенным") && headers.Contains("Стиль текста") && headers.Contains("Цвет заметки"),
                "Context menu entries: " + string.Join(", ", headers));
            var share = menu.Items.OfType<MenuItem>().Single(i => i.Header?.ToString() == "Поделиться выделенным");
            Assert(share.IsEnabled && share.Items.OfType<MenuItem>().Count() >= 3, "Share submenu lists the channels");
            editor.Selection.Select(editor.Document.ContentEnd, editor.Document.ContentEnd);
            note.GetType().GetMethod("Populate", Flags)!.Invoke(note, [menu]);
            Assert(menu.Items.OfType<MenuItem>().Any(i => i.Header?.ToString() == "Поделиться заметкой"), "Without selection the entry shares the note");

            // Show the real popup (with a submenu) and capture the screen for visual review.
            editor.Selection.Select(run.ContentStart.GetPositionAtOffset(7)!, run.ContentStart.GetPositionAtOffset(13)!);
            note.Left = 200; note.Top = 150;
            note.Activate();
            note.GetType().GetMethod("Populate", Flags)!.Invoke(note, [menu]);
            menu.PlacementTarget = editor;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Relative;
            menu.HorizontalOffset = 40; menu.VerticalOffset = 40;
            menu.IsOpen = true;
            var share2 = menu.Items.OfType<MenuItem>().Single(i => i.Header?.ToString() == "Стиль текста");
            Pump(); share2.IsSubmenuOpen = true; Pump();
            var popup = (System.Windows.Controls.Primitives.Popup)share2.Template.FindName("PART_Popup", share2);
            var colorItem = menu.Items.OfType<MenuItem>().Single(i => i.Header?.ToString() == "Цвет заметки");
            colorItem.IsSubmenuOpen = true; Pump();
            var colorPopup = (System.Windows.Controls.Primitives.Popup)colorItem.Template.FindName("PART_Popup", colorItem);
            FrameworkElement[] parts = [menu, (FrameworkElement)popup.Child, (FrameworkElement)colorPopup.Child];
            double width = parts.Sum(p => p.ActualWidth + 12), height = parts.Max(p => p.ActualHeight) + 12;
            var shot = new DrawingVisual();
            using (var dc = shot.RenderOpen())
            {
                dc.DrawRectangle((Brush)Application.Current.Resources["ThemeBackground"], null, new Rect(0, 0, width, height));
                double x = 6;
                foreach (var part in parts)
                {
                    dc.DrawRectangle(new VisualBrush(part) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top },
                        null, new Rect(x, 6, part.ActualWidth, part.ActualHeight));
                    x += part.ActualWidth + 12;
                }
            }
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)width, (int)height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(shot);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            System.IO.Directory.CreateDirectory("artifacts/workspace-check");
            using (var file = System.IO.File.Create("artifacts/workspace-check/note-context-menu.png")) png.Save(file);
            menu.IsOpen = false;
            Console.WriteLine("Note menu: selection-only sharing and context menu entries passed.");
        }
        finally { note.Close(); }
    }

    static void Pump()
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        System.Threading.Thread.Sleep(300);
    }
}
