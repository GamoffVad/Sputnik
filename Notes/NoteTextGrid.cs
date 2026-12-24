using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace Sputnik;

// Normalize paragraph metrics to the paper's baseline grid without scaling glyphs.
// Oversized text can use several grid rows while its first baseline stays in place.
internal sealed class NoteTextGrid(RichTextBox editor)
{
    internal const double Baseline = NoteRuling.LineSpacing - 2;
    private sealed record FamilySource(FontFamily Family, bool Inherited);
    private static readonly object FamilyKey = new(), HeightKey = new(), StackingKey = new();
    private static readonly ConditionalWeakTable<FontFamily, FamilySource> Families = new();
    private readonly Dictionary<(FontFamily Source, double Size, double Height, bool Inherited), FontFamily> cache = new();
    private DispatcherOperation? pending;
    private bool enabled, updating;

    internal static object OriginalFontFamily(Paragraph paragraph)
    {
        object value = paragraph.ReadLocalValue(TextElement.FontFamilyProperty);
        return value is FontFamily family && Families.TryGetValue(family, out var source)
            ? source.Inherited ? DependencyProperty.UnsetValue : source.Family : value;
    }

    internal static FontFamily NativeFamily(FontFamily family) =>
        Families.TryGetValue(family, out var source) ? source.Family : family;

    // A local font or height change is a document edit in WPF. Layout must
    // not add an undo step after each paste or destroy the redo history.
    internal static void ApplyTo(Style style)
    {
        style.Setters.Add(new Setter(TextElement.FontFamilyProperty, new DynamicResourceExtension(FamilyKey)));
        style.Setters.Add(new Setter(Block.LineHeightProperty, new DynamicResourceExtension(HeightKey)));
        style.Setters.Add(new Setter(Block.LineStackingStrategyProperty, new DynamicResourceExtension(StackingKey)));
    }

    internal void SetEnabled(bool value) { enabled = value; Refresh(); }
    internal void Schedule()
    {
        if (updating || pending?.Status == DispatcherOperationStatus.Pending) return;
        pending = editor.Dispatcher.BeginInvoke(DispatcherPriority.DataBind, new Action(Refresh));
    }

    internal void Refresh()
    {
        if (updating || !enabled) return;
        updating = true;
        try
        {
            var paragraphs = new List<Paragraph>();
            for (TextPointer? point = editor.Document.ContentStart; point is not null;
                point = point.GetNextContextPosition(LogicalDirection.Forward))
                if (point.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.ElementStart &&
                    point.GetAdjacentElement(LogicalDirection.Forward) is Paragraph paragraph) paragraphs.Add(paragraph);
            foreach (var paragraph in paragraphs)
            {
                // Cell padding and borders are independent of the notebook ruling.
                if (StickyNoteContent.CellAt(paragraph.ContentStart) is not null) continue;
                object original = OriginalFontFamily(paragraph);
                var source = original is FontFamily own ? NativeFamily(own) :
                    NativeFamily(paragraph.Parent is TextElement parent ? parent.FontFamily : editor.Document.FontFamily);
                double height = paragraph.FontSize * source.LineSpacing;
                bool image = false;
                for (TextPointer? point = paragraph.ContentStart; point is not null && point.CompareTo(paragraph.ContentEnd) < 0;
                    point = point.GetNextContextPosition(LogicalDirection.Forward))
                {
                    if (point.GetPointerContext(LogicalDirection.Forward) != TextPointerContext.ElementStart) continue;
                    object element = point.GetAdjacentElement(LogicalDirection.Forward);
                    if (element is Run run)
                    {
                        var family = ReferenceEquals(run.FontFamily, paragraph.FontFamily) ? source : NativeFamily(run.FontFamily);
                        height = Math.Max(height, run.FontSize * family.LineSpacing);
                    }
                    else if (element is Floater or Figure or InlineUIContainer { Child: Image }) image = true;
                }
                if (image)
                {
                    if (paragraph.Resources.Contains(FamilyKey))
                    {
                        paragraph.Resources.Remove(FamilyKey);
                        paragraph.Resources.Remove(HeightKey);
                        paragraph.Resources.Remove(StackingKey);
                    }
                    continue;
                }
                double rows = Math.Max(1, Math.Ceiling(Math.Round(height, 6) / NoteRuling.LineSpacing));
                double lineHeight = rows * NoteRuling.LineSpacing;
                bool inherited = original == DependencyProperty.UnsetValue;
                var key = (source, paragraph.FontSize, lineHeight, inherited);
                if (!cache.TryGetValue(key, out var normalized))
                {
                    normalized = new FontFamily { Baseline = Baseline / paragraph.FontSize, LineSpacing = lineHeight / paragraph.FontSize };
                    string target = source.Source ?? string.Join(",", source.FamilyMaps.Select(map => map.Target));
                    if (string.IsNullOrEmpty(target)) target = "Segoe UI";
                    normalized.FamilyMaps.Add(new FontFamilyMap { Target = target });
                    foreach (var name in source.FamilyNames) normalized.FamilyNames[name.Key] = name.Value;
                    if (normalized.FamilyNames.Count == 0) normalized.FamilyNames[XmlLanguage.GetLanguage("en-US")] = target;
                    Families.Add(normalized, new FamilySource(source, inherited));
                    cache.Add(key, normalized);
                }
                var resources = paragraph.Resources;
                if (!ReferenceEquals(resources[FamilyKey], normalized)) resources[FamilyKey] = normalized;
                if (!Equals(resources[HeightKey], lineHeight)) resources[HeightKey] = lineHeight;
                if (!resources.Contains(StackingKey)) resources[StackingKey] = LineStackingStrategy.BlockLineHeight;
            }
        }
        finally { updating = false; }
    }
}
