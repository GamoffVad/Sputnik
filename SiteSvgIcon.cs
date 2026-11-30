using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using SharpVectors.Converters;
using SharpVectors.Renderers.Wpf;

namespace Sputnik;

internal static class SiteSvgIcon
{
    internal static BitmapSource? Decode(byte[] bytes)
    {
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1048576 };
            using var stream = new MemoryStream(bytes);
            using var xml = XmlReader.Create(stream, settings);
            var document = new XmlDocument { XmlResolver = null };
            document.Load(xml);
            if (document.DocumentElement?.LocalName != "svg") return null;
            // Favicons are self-contained graphics. Do not let embedded resources read files or make requests.
            var elements = document.GetElementsByTagName("*").Cast<XmlElement>().ToArray();
            if (elements.Length > 10000) return null;
            foreach (var element in elements)
            {
                if (element.LocalName is "script" or "foreignObject" or "image" or "feImage")
                { element.ParentNode?.RemoveChild(element); continue; }
                foreach (XmlAttribute attribute in element.Attributes.Cast<XmlAttribute>().ToArray())
                    if ((attribute.LocalName is "href" or "src") && !attribute.Value.TrimStart().StartsWith("#", StringComparison.Ordinal) ||
                        attribute.LocalName == "base" || ExternalCss(attribute.Value)) element.Attributes.Remove(attribute);
                if (element.LocalName == "style" && ExternalCss(element.InnerText)) element.InnerText = "";
            }
            using var sanitizedText = new StringReader(document.OuterXml);
            using var sanitizedXml = XmlReader.Create(sanitizedText, settings);
            using var reader = new FileSvgReader(new WpfDrawingSettings { IncludeRuntime = false });
            var drawing = reader.Read(sanitizedXml);
            if (drawing is null || drawing.Bounds.IsEmpty || drawing.Bounds.Width <= 0 || drawing.Bounds.Height <= 0) return null;
            const int size = 192;
            double scale = Math.Min(size / drawing.Bounds.Width, size / drawing.Bounds.Height);
            double width = drawing.Bounds.Width * scale, height = drawing.Bounds.Height * scale;
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
                context.DrawImage(new DrawingImage(drawing), new Rect((size - width) / 2, (size - height) / 2, width, height));
            var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual); bitmap.Freeze();
            return bitmap;
        }
        catch (Exception error) when (error is XmlException or ArgumentException or InvalidOperationException or NotSupportedException or IOException)
        { return null; }
    }

    private static bool ExternalCss(string value)
    {
        if (value.IndexOf("@import", StringComparison.OrdinalIgnoreCase) >= 0) return true;
        foreach (Match match in Regex.Matches(value, """url\(\s*(?:"([^"]*)"|'([^']*)'|([^)]*))\s*\)""", RegexOptions.IgnoreCase))
            if (!match.Groups.Cast<Group>().Skip(1).First(group => group.Success).Value.Trim().StartsWith("#", StringComparison.Ordinal)) return true;
        return false;
    }
}
