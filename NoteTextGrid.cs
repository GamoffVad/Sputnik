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
    private sealed class Original
    {
        public readonly object Family, Height, Stacking;
        public FontFamily? Applied;
        public Original(Paragraph paragraph)
        {
            Family = OriginalFontFamily(paragraph);
            bool copiedGrid = paragraph.ReadLocalValue(TextElement.FontFamilyProperty) is FontFamily family && Families.TryGetValue(family, out _);
            Height = copiedGrid ? DependencyProperty.UnsetValue : paragraph.ReadLocalValue(Block.LineHeightProperty);
            Stacking = copiedGrid ? DependencyProperty.UnsetValue : paragraph.ReadLocalValue(Block.LineStackingStrategyProperty);
        }
    }
    private static readonly ConditionalWeakTable<Paragraph, Original> Originals = new();
    private static readonly ConditionalWeakTable<FontFamily, FamilySource> Families = new();
    private readonly Dictionary<(FontFamily Source, double Size, double Height, bool Inherited), FontFamily> cache = new();
    private DispatcherOperation? pending;
    private bool enabled, updating;

    internal static object OriginalFontFamily(Paragraph paragraph)
    {
        if (Originals.TryGetValue(paragraph, out var original)) return original.Family;
        object value = paragraph.ReadLocalValue(TextElement.FontFamilyProperty);
        return value is FontFamily family && Families.TryGetValue(family, out var source)
            ? source.Inherited ? DependencyProperty.UnsetValue : source.Family : value;
    }

    internal static FontFamily NativeFamily(FontFamily family) =>
        Families.TryGetValue(family, out var source) ? source.Family : family;

    internal void SetEnabled(bool value) { enabled = value; Refresh(); }
    internal void Schedule()
    {
        if (updating || pending?.Status == DispatcherOperationStatus.Pending) return;
        pending = editor.Dispatcher.BeginInvoke(DispatcherPriority.DataBind, new Action(Refresh));
    }

    internal void Refresh()
    {
        if (updating) return;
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
                if (!enabled)
                {
                    if (Originals.TryGetValue(paragraph, out var saved)) Restore(paragraph, saved);
                    continue;
                }
                var original = Originals.GetValue(paragraph, p => new Original(p));
                var source = original.Family is FontFamily own ? NativeFamily(own) :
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
                        var family = ReferenceEquals(run.FontFamily, original.Applied) ? source : NativeFamily(run.FontFamily);
                        height = Math.Max(height, run.FontSize * family.LineSpacing);
                    }
                    else if (element is Floater or Figure or InlineUIContainer { Child: Image }) image = true;
                }
                if (image)
                {
                    Restore(paragraph, original);
                    paragraph.LineStackingStrategy = LineStackingStrategy.MaxHeight;
                    continue;
                }
                double rows = Math.Max(1, Math.Ceiling(Math.Round(height, 6) / NoteRuling.LineSpacing));
                double lineHeight = rows * NoteRuling.LineSpacing;
                bool inherited = original.Family == DependencyProperty.UnsetValue;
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
                original.Applied = normalized;
                if (!ReferenceEquals(paragraph.FontFamily, normalized)) paragraph.FontFamily = normalized;
                if (paragraph.LineHeight != lineHeight) paragraph.LineHeight = lineHeight;
                if (paragraph.LineStackingStrategy != LineStackingStrategy.BlockLineHeight)
                    paragraph.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            }
        }
        finally { updating = false; }
    }

    private static void Restore(Paragraph paragraph, Original original)
    {
        void Set(DependencyProperty property, object value)
        {
            if (value == DependencyProperty.UnsetValue) paragraph.ClearValue(property);
            else paragraph.SetValue(property, value);
        }
        Set(TextElement.FontFamilyProperty, original.Family);
        Set(Block.LineHeightProperty, original.Height);
        Set(Block.LineStackingStrategyProperty, original.Stacking);
        original.Applied = null;
    }
}
