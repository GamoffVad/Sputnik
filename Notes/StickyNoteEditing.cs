using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace Sputnik;

internal sealed partial class StickyNoteWindow
{
    private readonly List<(AdornerLayer Layer, ImageResizeAdorner Adorner)> imageHandles = [];

    private void UpdateImageHandles()
    {
        foreach (var (layer, adorner) in imageHandles) layer.Remove(adorner);
        imageHandles.Clear();
        foreach (var image in ImagesInSelection().Take(4))
        {
            if (AdornerLayer.GetAdornerLayer(image) is not { } layer) continue;
            var adorner = new ImageResizeAdorner(image, Changed, () => editor.ActualWidth - editor.Padding.Left - editor.Padding.Right - 2);
            layer.Add(adorner);
            imageHandles.Add((layer, adorner));
        }
    }

    private IEnumerable<Image> ImagesInSelection()
    {
        var selection = editor.Selection;
        if (selection.IsEmpty) yield break;
        for (TextPointer? point = selection.Start; point is not null && point.CompareTo(selection.End) < 0;
            point = point.GetNextContextPosition(LogicalDirection.Forward))
        {
            if (point.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.EmbeddedElement &&
                StickyNoteContent.EmbeddedImage(point.GetAdjacentElement(LogicalDirection.Forward)) is { } image)
                yield return image;
        }
    }

    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff"];

    // A copied picture (screenshot, "copy image" in a browser) or a copied image file.
    private static BitmapSource? ClipboardImage(IDataObject data)
    {
        try
        {
            if (data.GetDataPresent("PNG") && data.GetData("PNG") is Stream png)
                return BitmapFrame.Create(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            if (data.GetDataPresent(DataFormats.Bitmap) && data.GetData(DataFormats.Bitmap) is BitmapSource bitmap) return bitmap;
            if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files &&
                ImageExtensions.Contains(System.IO.Path.GetExtension(files[0]), StringComparer.OrdinalIgnoreCase))
            {
                using var stream = File.OpenRead(files[0]);
                return BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            }
        }
        catch (Exception error) when (error is System.Runtime.InteropServices.ExternalException or IOException or NotSupportedException
            or FileFormatException or ArgumentException or UnauthorizedAccessException) { }
        return null;
    }

    private void TryInsertImage(BitmapSource source)
    {
        try
        {
            var png = StickyNoteContent.ToPng(source);
            editor.BeginChange();
            try
            {
                editor.Selection.Text = "";
                var inserted = StickyNoteContent.ImageInline(png, editor.CaretPosition);
                editor.CaretPosition = inserted.ElementEnd.GetInsertionPosition(LogicalDirection.Forward);
            }
            finally { editor.EndChange(); }
        }
        catch (Exception error) when (error is IOException or NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException)
        {
            MessageBox.Show(this, "Изображение не удалось вставить.", "Спутник");
        }
    }

    private static string? ReadClipboardText(IDataObject data, string format)
    {
        try
        {
            object? value = data.GetData(format);
            if (format == DataFormats.Html && value is MemoryStream { Length: <= 4_000_000 } stream)
                return System.Text.Encoding.UTF8.GetString(stream.ToArray());
            return value as string;
        }
        catch (System.Runtime.InteropServices.ExternalException) { return null; }
    }

    private void OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        var data = e.DataObject;
        var target = CurrentTable();
        if (NoteTableClipboard.Read(data) is { } ownTable)
        {
            e.CancelCommand();
            if (target is not null) PasteCells(target, ownTable);
            else InsertPastedBlocks([ownTable]);
            return;
        }
        string? text = ReadClipboardText(data, DataFormats.UnicodeText) ?? ReadClipboardText(data, DataFormats.Text);
        string? html = ReadClipboardText(data, DataFormats.Html);
        if (target is not null && StickyNotePaste.Cells(text, html) is { } cells)
        {
            e.CancelCommand();
            PasteCells(target, cells);
            return;
        }
        if (string.IsNullOrWhiteSpace(text) && ClipboardImage(data) is { } picture)
        {
            e.CancelCommand();
            TryInsertImage(picture);
            return;
        }

        if (target is null && StickyNoteContent.CellAt(editor.CaretPosition) is null && StickyNotePaste.Detect(text, html) is { } pasted)
        {
            e.CancelCommand();
            InsertPastedBlocks(pasted);
            return;
        }

        // WPF can fail to reload composite fonts in clipboard XAML. Its RTF export can also
        // turn the font's name into visible text, so use the Unicode copy for those fragments.
        if (e.FormatToApply != DataFormats.Xaml && e.FormatToApply != DataFormats.XamlPackage) return;
        bool compositeFont = text is { Length: > 0 } &&
            ReadClipboardText(data, DataFormats.Xaml)?.Contains("<FontFamily.FamilyMaps>", StringComparison.Ordinal) == true;
        if (!compositeFont && ReadClipboardText(data, DataFormats.Rtf) is { Length: > 0 } rtf)
            e.DataObject = new DataObject(DataFormats.Rtf, rtf);
        else if (text is { Length: > 0 })
            e.DataObject = new DataObject(DataFormats.UnicodeText, text);
        else e.CancelCommand();
    }

    private void InsertPastedBlocks(StickyNoteContent.BlockData[] pasted, bool focusTable = false)
    {
        var scratch = new FlowDocument();
        StickyNoteContent.Write(scratch.Blocks, pasted, Check);
        ScaleIn(scratch.Blocks);
        var created = scratch.Blocks.ToList();
        if (created.Count == 0) return;
        scratch.Blocks.Clear();
        editor.BeginChange();
        try
        {
            editor.Selection.Text = "";
            var pointer = editor.CaretPosition;
            var after = pointer.Paragraph;
            if (after is null)
            {
                after = new Paragraph();
                editor.Document.Blocks.Add(after);
            }
            else if (pointer.CompareTo(after.ContentStart.GetInsertionPosition(LogicalDirection.Forward)) > 0)
                after = pointer.InsertParagraphBreak().Paragraph!;
            foreach (var block in created) after.SiblingBlocks.InsertBefore(after, block);
            if (focusTable && created[0] is Table table) FocusCell(table, 0, 0);
            else editor.CaretPosition = after.ContentStart;
        }
        finally { editor.EndChange(); }
    }

    // Scale new blocks before attaching them to the editor so paste is a single undo step.
    private void ScaleBlocks() => ScaleIn(editor.Document.Blocks);

    private void ScaleIn(BlockCollection blocks)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case Table table: table.FontSize = noteFontSize * .9; break;
                case Paragraph paragraph when StickyNoteContent.IsMono(NoteTextGrid.OriginalFontFamily(paragraph)):
                    paragraph.FontSize = noteFontSize * .87; break;
                case List list: foreach (var item in list.ListItems) ScaleIn(item.Blocks); break;
                case Section section: ScaleIn(section.Blocks); break;
            }
        }
    }

    private void EditorKey(object sender, KeyEventArgs e)
    {
        if (HandleTableKey(e.Key, Keyboard.Modifiers)) { e.Handled = true; return; }
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && editor.Selection.IsEmpty &&
            editor.CaretPosition.Paragraph is { Inlines.FirstInline: InlineUIContainer first } paragraph && StickyNoteContent.CheckIn(first) is not null)
        {
            e.Handled = true;
            if (string.IsNullOrWhiteSpace(new TextRange(first.ElementEnd, paragraph.ContentEnd).Text))
            {
                paragraph.Inlines.Remove(first);
                return;
            }
            var start = first.ElementEnd.GetInsertionPosition(LogicalDirection.Forward);
            var split = editor.CaretPosition.CompareTo(start) < 0 ? start : editor.CaretPosition;
            var next = split.InsertParagraphBreak();
            if (next.Paragraph is { } target)
            {
                var marker = InsertCheck(target);
                editor.CaretPosition = marker.ElementEnd.GetInsertionPosition(LogicalDirection.Forward);
            }
        }
    }

    private void ToggleCheck()
    {
        if (editor.Selection.Start.Paragraph is not { } start) return;
        var paragraphs = new List<Paragraph> { start };
        if (!editor.Selection.IsEmpty)
        {
            for (TextPointer? point = start.ElementEnd; point is not null && point.CompareTo(editor.Selection.End) < 0;
                point = point.GetNextContextPosition(LogicalDirection.Forward))
            {
                if (point.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.ElementStart &&
                    point.GetAdjacentElement(LogicalDirection.Forward) is Paragraph paragraph)
                    paragraphs.Add(paragraph);
            }
        }
        static bool HasCheck(Paragraph p) => p.Inlines.FirstInline is InlineUIContainer marker && StickyNoteContent.CheckIn(marker) is not null;
        if (paragraphs.All(HasCheck))
        {
            foreach (var paragraph in paragraphs) paragraph.Inlines.Remove(paragraph.Inlines.FirstInline!);
            return;
        }
        foreach (var paragraph in paragraphs)
        {
            if (HasCheck(paragraph)) continue;
            var marker = InsertCheck(paragraph);
            if (editor.Selection.IsEmpty) editor.CaretPosition = marker.ElementEnd.GetInsertionPosition(LogicalDirection.Forward);
        }
    }

    private InlineUIContainer InsertCheck(Paragraph paragraph)
    {
        var marker = StickyNoteContent.CheckInline(Check(false));
        if (paragraph.Inlines.FirstInline is { } first) paragraph.Inlines.InsertBefore(first, marker);
        else paragraph.Inlines.Add(marker);
        return marker;
    }

    private CheckBox Check(bool value)
    {
        var check = new CheckBox { IsChecked = value, Width = 17, Height = 17, MinHeight = 0, Margin = new Thickness(0, 0, 7, 0), Cursor = Cursors.Hand };
        AutomationProperties.SetName(check, "Отметить пункт");
        var box = new FrameworkElementFactory(typeof(Border), "Box");
        box.SetResourceReference(Border.BackgroundProperty, "ThemeSurface");
        box.SetResourceReference(Border.BorderBrushProperty, "ThemeAccent");
        box.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        box.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        // A font glyph carries asymmetric ascent/descent whitespace. A vector
        // tick stays centred in the box regardless of the selected note font.
        var mark = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path), "Mark");
        mark.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M0 4L3 7L9 0"));
        mark.SetResourceReference(Shape.StrokeProperty, "ThemeAccentInk");
        mark.SetValue(WidthProperty, 9d);
        mark.SetValue(HeightProperty, 7d);
        mark.SetValue(Shape.StretchProperty, Stretch.Fill);
        mark.SetValue(Shape.StrokeThicknessProperty, 1.45d);
        mark.SetValue(Shape.StrokeStartLineCapProperty, PenLineCap.Round);
        mark.SetValue(Shape.StrokeEndLineCapProperty, PenLineCap.Round);
        mark.SetValue(Shape.StrokeLineJoinProperty, PenLineJoin.Round);
        mark.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        mark.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        mark.SetValue(VisibilityProperty, Visibility.Hidden);
        box.AppendChild(mark);
        var template = new ControlTemplate(typeof(CheckBox)) { VisualTree = box };
        var state = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        state.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("ThemeAccent"), "Box"));
        state.Setters.Add(new Setter(VisibilityProperty, Visibility.Visible, "Mark"));
        template.Triggers.Add(state);
        var focus = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
        focus.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(2), "Box"));
        template.Triggers.Add(focus);
        check.Template = template;
        ConnectCheck(check);
        return check;
    }

    private void ConnectCheck(CheckBox check)
    {
        check.Checked -= CheckChanged;
        check.Unchecked -= CheckChanged;
        check.Checked += CheckChanged;
        check.Unchecked += CheckChanged;
    }

    private void CheckChanged(object sender, RoutedEventArgs args)
    {
        var check = (CheckBox)sender;
        var marker = check.Parent is Grid host ? host.Parent as InlineUIContainer : check.Parent as InlineUIContainer;
        if (marker is not null) marker.Tag = check.IsChecked == true;
        Changed();
    }

    private void Strike()
    {
        var selection = editor.Selection;
        var current = selection.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection;
        var next = new TextDecorationCollection(current?.Where(d => d.Location != TextDecorationLocation.Strikethrough) ?? []);
        if (current?.Any(d => d.Location == TextDecorationLocation.Strikethrough) != true) next.Add(TextDecorations.Strikethrough);
        selection.ApplyPropertyValue(Inline.TextDecorationsProperty, next);
    }

    private void InsertImage()
    {
        var picker = new OpenFileDialog { Filter = "Изображения|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff" };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            using var stream = File.OpenRead(picker.FileName);
            var image = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            TryInsertImage(image);
        }
        catch (Exception error) when (error is IOException or NotSupportedException or FileFormatException or ArgumentException)
        {
            MessageBox.Show(this, "Изображение не удалось открыть.", "Спутник");
        }
    }

    private void Changed()
    {
        dirty = true;
        RefreshPlaceholder();
        autosave.Stop();
        autosave.Start();
    }

    private void RefreshPlaceholder() => placeholder.Visibility =
        editor.Document.Blocks.FirstBlock is Paragraph { Inlines.Count: 0 } && editor.Document.Blocks.Count == 1
            ? Visibility.Visible : Visibility.Collapsed;

    internal void Flush()
    {
        autosave.Stop();
        if (!dirty || deleted) return;
        save(StickyNoteContent.Read(editor.Document.Blocks));
        dirty = false;
    }

    private static FrameworkElement Glyph(string data, string role = "Ink")
    {
        var path = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(data), StrokeThickness = 1, Stretch = Stretch.Uniform,
            Width = 17, Height = 17, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        };
        path.UseTheme(Shape.StrokeProperty, role);
        return path;
    }

    private static Button Button(object symbol, string title, Action click, double width = 43, bool header = false)
    {
        if (header && symbol is System.Windows.Shapes.Path icon) icon.Width = icon.Height = 12;
        var button = new Button { Content = symbol, Width = width, MinHeight = 24, Height = header ? 25 : width >= 80 ? 26 : 27, Padding = new Thickness(0),
            FontSize = symbol is string { Length: 1 } ? 16 : 12.5, Cursor = Cursors.Hand, ToolTip = title };
        AutomationProperties.SetName(button, title);
        button.UseTheme(Control.ForegroundProperty, "Ink");
        var fill = new FrameworkElementFactory(typeof(Border), "Fill");
        fill.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        fill.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        fill.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        fill.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        fill.AppendChild(presenter);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = fill };
        foreach (var property in new[] { IsMouseOverProperty, IsKeyboardFocusedProperty })
        {
            var highlight = new Trigger { Property = property, Value = true };
            highlight.Setters.Add(new Setter(Border.BackgroundProperty,
                new DynamicResourceExtension("ThemeHover"), "Fill"));
            template.Triggers.Add(highlight);
        }
        var focused = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
        focused.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("ThemeFocus"), "Fill"));
        template.Triggers.Add(focused);
        var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(OpacityProperty, .65, "Fill"));
        template.Triggers.Add(pressed);
        button.Template = template;
        button.Click += (_, _) => click();
        return button;
    }
}
