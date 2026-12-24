using System.Windows;
using System.Windows.Media;

namespace Sputnik;

internal sealed record PetTheme(string Accent, string Surface, string Background);

internal static class ThemePalette
{
    private static readonly PetTheme Default = new("#76c9ff", "#202328", "#191c20");
    private static PetTheme? current;
    // Segoe UI is available from Windows 7. Preserve saved font choices,
    // including the bundled copy of Inter on machines without that font.
    internal const string DefaultFont = "Segoe UI";
    private const string BundledFont = "Inter";
    private static FontFamily Family(string font) =>
        font == BundledFont && !Fonts.SystemFontFamilies.Any(f => f.Source == BundledFont)
            ? new FontFamily(new Uri("pack://application:,,,/Sputnik;component/Fonts/"), "./#Inter") : new FontFamily(font);
    private static readonly Lazy<string[]> FontNames = new(() =>
        Fonts.SystemFontFamilies.Select(font => font.Source).Append(BundledFont)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToArray());

    static ThemePalette() => Apply(null);

    public static string[] InstalledFonts => FontNames.Value;

    public static void ApplyFont(string? font)
    {
        font ??= DefaultFont;
        if (Application.Current?.Resources is not { } resources ||
            (resources["ThemeFont"] is FontFamily applied && resources["ThemeFontName"] as string == font)) return;
        resources["ThemeFontName"] = font;
        resources["ThemeFont"] = Family(font);
    }

    public static void UseTheme(this FrameworkElement element, DependencyProperty property, string role) =>
        element.SetResourceReference(property, "Theme" +
            (role == "Accent" && property == System.Windows.Documents.TextElement.ForegroundProperty ? "Link" : role));

    public static void Apply(PetTheme? theme)
    {
        theme ??= Default;
        if (current == theme || Application.Current?.Resources is not { } resources) return;
        current = theme;
        Fill(resources, theme);
        if (!resources.Contains("ThemeFont")) ApplyFont(null);
    }

    public static void Fill(ResourceDictionary resources, PetTheme theme)
    {
        var surface = Parse(theme.Surface);
        var background = Parse(theme.Background);
        var accent = Parse(theme.Accent);
        var maximumInk = ContrastInk(surface);
        bool light = maximumInk == Colors.Black;
        var ink = Readable(Mix(surface, maximumInk, light ? .88 : .95), surface);
        var accentInk = ContrastInk(accent);
        Color Layer(double amount)
        {
            var candidate = light ? Mix(surface, Colors.White, amount * 8) : Mix(surface, Colors.White, amount);
            return Contrast(ink, candidate) >= 4.5 ? candidate : surface;
        }
        var field = Layer(.052);
        var raised = Layer(.088);
        var muted = Readable(Mix(surface, ink, light ? .72 : .73), surface, field, raised);
        var link = Readable(accent, surface, field, raised);
        void Put(string role, Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            resources["Theme" + role] = brush;
        }
        Put("Surface", surface);
        Put("Background", background);
        Put("Accent", accent);
        Put("Ink", ink);
        Put("Muted", muted);
        Put("Link", link);
        Put("Focus", Readable(accent, surface, field));
        Put("Edge", Mix(surface, ink, light ? .22 : .24));
        Put("Line", Mix(surface, ink, light ? .15 : .14));
        Put("Stroke", Mix(surface, ink, .12));
        Put("Field", field);
        Put("Raised", raised);
        Put("Header", Layer(.023));
        Put("Selected", Mix(surface, link, light ? .10 : .14));
        Put("Scroll", Mix(surface, ink, .42));
        // The notebook ruling must not compete with cell borders or cross the text.
        Put("Cell", surface);
        Put("CellHead", Mix(surface, ink, .08));
        Put("Hover", Mix(surface, link, light ? .08 : .12));
        Put("AccentInk", accentInk);
        Put("AccentHover", Mix(accent, accentInk, .12));
        resources["ThemeOrb"] = new RadialGradientBrush(Mix(surface, accent, .33), surface) { GradientOrigin = new Point(.29, .24) };
        resources["ThemeOrbRim"] = new LinearGradientBrush(
            Mix(surface, accent, .45), Mix(surface, accent, .10), new Point(.1, 0), new Point(.85, 1));
        resources["ThemeOrbRimFocus"] = new LinearGradientBrush(
            Mix(surface, accent, .72), Mix(surface, accent, .30), new Point(.1, 0), new Point(.85, 1));
        WindowMaterial.Refresh();
    }

    private static Color Parse(string color) => (Color)ColorConverter.ConvertFromString(color);

    private static Color Mix(Color first, Color second, double ratio)
    {
        byte Blend(byte a, byte b) => (byte)Math.Round(a + (b - a) * ratio);
        return Color.FromRgb(Blend(first.R, second.R), Blend(first.G, second.G), Blend(first.B, second.B));
    }

    internal static Color Readable(Color preferred, Color surface, params Color[] otherFills)
    {
        Color ink = ContrastInk(surface);
        for (int step = 0; step < 20; step++)
        {
            var candidate = Mix(preferred, ink, step / 20d);
            if (Contrast(candidate, surface) >= 4.5 && otherFills.All(fill => Contrast(candidate, fill) >= 4.5))
                return candidate;
        }
        return ink;
    }

    internal static double Contrast(Color a, Color b)
    {
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
    }

    private static Color ContrastInk(Color color) => Luminance(color) > .179 ? Colors.Black : Colors.White;

    private static double Luminance(Color color)
    {
        static double Linear(byte channel)
        {
            double value = channel / 255d;
            return value <= .04045 ? value / 12.92 : Math.Pow((value + .055) / 1.055, 2.4);
        }
        return .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
    }
}
