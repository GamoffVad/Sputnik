using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Sputnik;

internal static class StickyNoteContent
{
    private static readonly string ImageCache = Path.Combine(Path.GetTempPath(), "Sputnik-note-images-" + Guid.NewGuid().ToString("N"));
    internal static void ClearImageCache()
    {
        string target = Path.GetFullPath(ImageCache);
        string parent = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!string.Equals(Path.GetDirectoryName(target), parent, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Недопустимая папка временных изображений.");
        if (Directory.Exists(target)) Directory.Delete(target, true);
    }
    internal sealed record BlockData(string Kind, InlineData[]? Inlines = null, BlockData[][]? Items = null, bool Numbered = false, int Columns = 0,
#if NET40
        [property: Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
#else
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        double[]? ColumnWidths = null);
    internal sealed record InlineData(string Kind, string? Text = null, bool Bold = false, bool Italic = false,
        bool Underline = false, bool Strike = false, bool Checked = false, byte[]? Png = null, bool Mono = false, double? Size = null, double? Width = null);

    private static readonly FontFamily CodeFont = new("Cascadia Mono, Consolas, Courier New");
    private static readonly string[] MonoNames = ["consolas", "courier", "cascadia", "mono", "menlo", "monaco", "lucida console", "fira code", "source code"];

    internal static bool IsMono(object? value)
    {
        if (value is not FontFamily family) return false;
        family = NoteTextGrid.NativeFamily(family);
        return MonoNames.Any(name => (family.Source ?? "").Split(',')[0].Contains(name, StringComparison.OrdinalIgnoreCase));
    }

    public static BlockData[] Read(BlockCollection blocks) => MergeCode(blocks.SelectMany<Block, BlockData>(block => block switch
    {
        Paragraph paragraph => [ReadParagraph(paragraph)],
        List list => [new("list", Items: list.ListItems.Select(item => Read(item.Blocks)).ToArray(),
            Numbered: list.MarkerStyle == TextMarkerStyle.Decimal)],
        Table table => [ReadTable(table)],
        Section section => Read(section.Blocks),
        _ => [],
    }).ToArray());

    private static BlockData ReadParagraph(Paragraph paragraph)
    {
        bool code = IsMono(NoteTextGrid.OriginalFontFamily(paragraph));
        var inlines = ReadInlines(paragraph.Inlines).ToArray();
        return code ? new("code", inlines.Select(inline => inline with { Mono = false }).ToArray()) : new("text", inlines);
    }

    // Consecutive monospace paragraphs (pasted code arrives line by line) form one code block.
    private static BlockData[] MergeCode(BlockData[] blocks)
    {
        var result = new List<BlockData>();
        foreach (var block in blocks)
        {
            if (block.Kind == "code" && result.Count > 0 && result[^1].Kind == "code")
                result[^1] = result[^1] with { Inlines = [.. result[^1].Inlines ?? [], new InlineData("line"), .. block.Inlines ?? []] };
            else result.Add(block);
        }
        return result.ToArray();
    }

    internal static TableCell? CellAt(TextPointer? position)
    {
        for (var element = position?.Parent as TextElement; element is not null; element = element.Parent as TextElement)
            if (element is TableCell cell) return cell;
        return null;
    }

    internal static BlockData ReadTable(Table table)
    {
        BlockData[] Empty() => [new("text", [])];
        var rows = table.RowGroups.SelectMany(group => group.Rows)
            .Select(row => row.Cells.Select(cell => Read(cell.Blocks) is { Length: > 0 } content ? content : Empty()).ToArray()).ToArray();
        int columns = Math.Max(1, rows.Select(row => row.Length).DefaultIfEmpty(1).Max());
        var cells = rows.SelectMany(row => row.Concat(Enumerable.Range(0, columns - row.Length).Select(_ => Empty()))).ToArray();
        var widths = table.Columns.Select(column => column.Width.Value).ToArray();
        return new("table", Items: cells, Columns: columns,
            ColumnWidths: NoteTable.ValidWidths(widths, columns) ? widths : null);
    }

    private static IEnumerable<InlineData> ReadInlines(InlineCollection inlines, bool mono = false, double? size = null)
    {
        foreach (Inline inline in inlines)
        {
            switch (inline)
            {
                case Run run:
                    yield return new("run", run.Text, run.FontWeight >= FontWeights.Bold,
                        run.FontStyle == FontStyles.Italic,
                        run.TextDecorations.Any(d => d.Location == TextDecorationLocation.Underline),
                        run.TextDecorations.Any(d => d.Location == TextDecorationLocation.Strikethrough),
                        Mono: mono || IsMono(run.ReadLocalValue(TextElement.FontFamilyProperty)),
                        Size: run.ReadLocalValue(TextElement.FontSizeProperty) is double own ? own : size);
                    break;
                case Span span:
                    foreach (var child in ReadInlines(span.Inlines, mono || IsMono(span.ReadLocalValue(TextElement.FontFamilyProperty)),
                        span.ReadLocalValue(TextElement.FontSizeProperty) is double spanSize ? spanSize : size)) yield return child;
                    break;
                case LineBreak:
                    yield return new("line");
                    break;
                case InlineUIContainer marker when CheckIn(marker) is { } check:
                    yield return new("check", Checked: check.IsChecked == true);
                    break;
                case Floater { Blocks.FirstBlock: BlockUIContainer block } when EmbeddedImage(block.Child) is { } image:
                    yield return ReadImage(image);
                    break;
                case InlineUIContainer { Child: Image image }:
                    yield return ReadImage(image);
                    break;
            }
        }
    }

    public static void Write(BlockCollection blocks, IEnumerable<BlockData> content, Func<bool, CheckBox> makeCheck)
    {
        foreach (var block in content)
        {
            if (block.Kind == "list" && block.Items is not null)
            {
                var list = new List { MarkerStyle = block.Numbered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc, Margin = new Thickness(0), Padding = new Thickness(23, 0, 0, 0) };
                foreach (var item in block.Items)
                {
                    var listItem = new ListItem();
                    Write(listItem.Blocks, item, makeCheck);
                    list.ListItems.Add(listItem);
                }
                blocks.Add(list);
                continue;
            }

            if (block.Kind == "table" && block.Items is { Length: > 0 } && block.Columns > 0)
            {
                blocks.Add(WriteTable(block, makeCheck));
                continue;
            }

            var paragraph = new Paragraph();
            bool code = block.Kind == "code";
            if (code)
            {
                paragraph.FontFamily = CodeFont;
                paragraph.FontSize = 13;
                paragraph.Padding = new Thickness(7, 5, 7, 5);
                paragraph.Margin = new Thickness(0, 2, 0, 5);
                paragraph.SetResourceReference(TextElement.BackgroundProperty, "ThemeField");
            }
            foreach (var inline in block.Inlines ?? [])
            {
                switch (inline.Kind)
                {
                    case "line": paragraph.Inlines.Add(new LineBreak()); break;
                    case "check": paragraph.Inlines.Add(CheckInline(makeCheck(inline.Checked))); break;
                    case "image" when inline.Png is not null: paragraph.Inlines.Add(ImageInline(inline.Png, null, inline.Width)); break;
                    case "run":
                        var run = new Run(inline.Text ?? "")
                        {
                            FontWeight = inline.Bold ? FontWeights.Bold : FontWeights.Normal,
                            FontStyle = inline.Italic ? FontStyles.Italic : FontStyles.Normal,
                        };
                        if (inline.Size is { } runSize) run.FontSize = Compatibility.Clamp(runSize, 8, 48);
                        if (inline.Mono && !code)
                        {
                            run.FontFamily = CodeFont;
                            run.SetResourceReference(TextElement.BackgroundProperty, "ThemeField");
                        }
                        if (inline.Underline || inline.Strike)
                        {
                            var decorations = new TextDecorationCollection();
                            if (inline.Underline) decorations.Add(TextDecorations.Underline);
                            if (inline.Strike) decorations.Add(TextDecorations.Strikethrough);
                            run.TextDecorations = decorations;
                        }
                        paragraph.Inlines.Add(run);
                        break;
                }
            }
            blocks.Add(paragraph);
        }
    }

    internal static Table WriteTable(BlockData block, Func<bool, CheckBox> makeCheck)
    {
        var cells = block.Items!;
        int columns = block.Columns;
        var table = new Table { CellSpacing = 0, FontSize = 13, Margin = new Thickness(0, 3, 0, 6), BorderThickness = new Thickness(1, 1, 0, 0) };
        table.SetResourceReference(Block.BorderBrushProperty, "ThemeEdge");
        foreach (double weight in new NoteTable(block).Widths)
            table.Columns.Add(new TableColumn { Width = new GridLength(weight, GridUnitType.Star) });
        var group = new TableRowGroup();
        for (int start = 0; start < cells.Length; start += columns)
        {
            var row = new TableRow();
            for (int column = 0; column < columns && start + column < cells.Length; column++)
            {
                var cell = new TableCell { Padding = new Thickness(5, 3, 5, 3), BorderThickness = new Thickness(0, 0, 1, 1) };
                cell.SetResourceReference(Block.BorderBrushProperty, "ThemeEdge");
                cell.SetResourceReference(TextElement.BackgroundProperty, start == 0 ? "ThemeCellHead" : "ThemeCell");
                Write(cell.Blocks, cells[start + column], makeCheck);
                if (cell.Blocks.Count == 0) cell.Blocks.Add(new Paragraph());
                foreach (var paragraph in cell.Blocks.OfType<Paragraph>())
                {
                    paragraph.Margin = new Thickness(0);
                    paragraph.LineHeight = double.NaN;
                    paragraph.LineStackingStrategy = LineStackingStrategy.MaxHeight;
                }
                row.Cells.Add(cell);
            }
            group.Rows.Add(row);
        }
        table.RowGroups.Add(group);
        return table;
    }

    public static byte[] ToPng(BitmapSource source)
    {
        int longest = Math.Max(source.PixelWidth, source.PixelHeight);
        if (longest > 1200)
        {
            double scale = 1200d / longest;
            source = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var buffer = new MemoryStream();
        encoder.Save(buffer);
        return buffer.ToArray();
    }

    private static Image CreateImage(byte[] png, double? width)
    {
        // WPF's restricted undo reader accepts standard Image/BitmapImage with
        // a URI, but cannot round-trip private decoders, streams or custom UI.
        // The PNG remains embedded in the note; this process-local file only
        // supplies a stable image URI for WPF's internal undo snapshots.
        Directory.CreateDirectory(ImageCache);
        using var hash = System.Security.Cryptography.SHA256.Create();
        string file = Path.Combine(ImageCache, BitConverter.ToString(hash.ComputeHash(png)).Replace("-", "") + ".png");
        if (!File.Exists(file)) File.WriteAllBytes(file, png);
        var bitmap = new BitmapImage();
        bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.UriSource = new Uri(file, UriKind.Absolute); bitmap.EndInit(); bitmap.Freeze();
        var image = new Image { Source = bitmap, Tag = png, Stretch = Stretch.Uniform };
        double scale = Math.Min(1, Math.Min(220d / bitmap.PixelWidth, 145d / bitmap.PixelHeight));
        image.Width = bitmap.PixelWidth * scale;
        image.Height = bitmap.PixelHeight * scale;
        if (width is { } custom)
        {
            image.Width = custom > 0 && !double.IsInfinity(custom) ? custom : image.Width;
            image.Height = image.Width * bitmap.PixelHeight / bitmap.PixelWidth;
        }
        System.Windows.Automation.AutomationProperties.SetName(image, "Изображение в заметке");
        return image;
    }

    public static Floater ImageInline(byte[] png, TextPointer? position = null, double? width = null)
    {
        var image = CreateImage(png, width);
        var block = new BlockUIContainer(image) { Margin = new Thickness(0), Padding = new Thickness(0), Tag = png };
        var floater = position is null ? new Floater(block) : new Floater(block, position);
        floater.HorizontalAlignment = HorizontalAlignment.Left;
        floater.Width = image.Width;
        floater.Padding = new Thickness(0);
        floater.Margin = new Thickness(0, 0, 8, 0);
        return floater;
    }

    internal static Image? EmbeddedImage(object? element) => element switch
    {
        Image image => image,
        Grid { Children.Count: 1 } grid => grid.Children[0] as Image,
        _ => null
    };

    internal static InlineUIContainer CheckInline(CheckBox check) =>
        new(check) { Tag = check.IsChecked == true, BaselineAlignment = BaselineAlignment.TextBottom };

    internal static CheckBox? CheckIn(InlineUIContainer marker) => marker.Child switch
    {
        CheckBox check => check,
        Grid { Children.Count: 1 } host => host.Children[0] as CheckBox,
        _ => null
    };

    internal static void RestoreControls(FlowDocument document, Func<bool, CheckBox> makeCheck, Action<CheckBox> reconnect)
    {
        // Some framework versions restore embedded UI as an empty Grid. The
        // surrounding text element retained the data. Repopulate only the visual
        // host, leaving the document and its undo/redo stacks untouched.
        for (TextPointer? p = document.ContentStart; p is not null; p = p.GetNextContextPosition(LogicalDirection.Forward))
        {
            if (p.GetPointerContext(LogicalDirection.Forward) != TextPointerContext.EmbeddedElement) continue;
            if (p.Parent is BlockUIContainer { Tag: byte[] png, Parent: Floater floater, Child: Grid { Children.Count: 0 } picture })
                picture.Children.Add(CreateImage(png, floater.Width));
            else if (p.Parent is InlineUIContainer { Tag: bool value } marker)
            {
                if (marker.Child is Grid { Children.Count: 0 } host) host.Children.Add(makeCheck(value));
                else if (CheckIn(marker) is { } check) reconnect(check);
            }
        }
    }

    private static InlineData ReadImage(Image image) =>
        new("image", Png: ImagePng(image), Width: !double.IsNaN(image.Width) && !double.IsInfinity(image.Width) ? image.Width : null);

    private static byte[] ImagePng(Image image)
    {
        if (image.Tag is byte[] png) return png;
        // The restricted undo reader drops arbitrary Tag arrays. Recover the
        // original payload from our own URI, so autosave/export retain it.
        byte[] restored = image.Source is BitmapImage { UriSource.IsFile: true } bitmap &&
            bitmap.UriSource.LocalPath.StartsWith(ImageCache + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? File.ReadAllBytes(bitmap.UriSource.LocalPath) : ToPng((BitmapSource)image.Source);
        image.Tag = restored;
        return restored;
    }
}
