using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Sputnik;

internal sealed record PetViewport(double X, double Y, double Width, double Height)
{
    public Rect Bounds => new(X, Y, Width, Height);
}

internal static class PetFrames
{
    internal static ImageBrush PortraitMask(BitmapSource thumbnail)
    {
        var portrait = new FormatConvertedBitmap(PortraitBounds(thumbnail), PixelFormats.Bgra32, null, 0);
        int stride = portrait.PixelWidth * 4;
        var pixels = new byte[stride * portrait.PixelHeight];
        portrait.CopyPixels(pixels, stride, 0);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            double luminance = (.2126 * pixels[i + 2] + .7152 * pixels[i + 1] + .0722 * pixels[i]) / 255;
            // Shadows carry more ink. Keep a faint outline even on white fur.
            pixels[i + 3] = (byte)Math.Round(pixels[i + 3] * (1 - .85 * luminance));
            pixels[i] = pixels[i + 1] = pixels[i + 2] = 255;
        }
        var mask = BitmapSource.Create(portrait.PixelWidth, portrait.PixelHeight, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        var brush = new ImageBrush(mask) { Stretch = Stretch.Uniform, AlignmentX = AlignmentX.Right, AlignmentY = AlignmentY.Bottom };
        brush.Freeze();
        return brush;
    }

    internal static BitmapSource PortraitBounds(BitmapSource source)
    {
        BitmapSource bitmap = source.Format == PixelFormats.Bgra32 || source.Format == PixelFormats.Pbgra32
            ? source : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int width = bitmap.PixelWidth, height = bitmap.PixelHeight, stride = width * 4;
        var pixels = new byte[stride * height]; bitmap.CopyPixels(pixels, stride, 0);
        int left = width, right = -1, top = height, bottom = -1;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
            if (pixels[y * stride + x * 4 + 3] > 8)
            { left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y); }
        if (right < left) return DesktopPetWindow.DetachBitmap(source);
        left = Math.Max(0, left - 4); top = Math.Max(0, top - 4);
        right = Math.Min(width - 1, right + 4); bottom = Math.Min(height - 1, bottom + 4);
        var result = new CroppedBitmap(bitmap, new Int32Rect(left, top, right - left + 1, bottom - top + 1));
        result.Freeze(); return DesktopPetWindow.DetachBitmap(result);
    }

    public static ImageSource Present(BitmapSource frame, PetViewport? viewport)
    {
        if (viewport is null) return frame;
        var bounds = viewport.Bounds;
        var drawing = new DrawingGroup { ClipGeometry = new RectangleGeometry(bounds) };
        drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(bounds)));
        drawing.Children.Add(new ImageDrawing(frame, new Rect(0, 0, frame.PixelWidth, frame.PixelHeight)));
        drawing.Freeze();
        var image = new DrawingImage(drawing); image.Freeze(); return image;
    }

    public static ImageSource Transition(ImageSource frame, ImageSource neutral, int index, int count, int frames, Size pixels, BitmapScalingMode scaling)
    {
        int span = Math.Min(frames, (count - 1) / 2);
        if (span <= 0) return frame;
        double amount = Math.Min(1, Math.Min(index, count - 1 - index) / (double)span);
        // Ease into and out of the shared pose. A linear mix changes the entire
        // silhouette and shadow immediately on the frame next to a clip boundary.
        if (span >= 6) amount = amount * amount * (3 - 2 * amount);
        int width = Math.Max(1, (int)Math.Ceiling(pixels.Width)), height = Math.Max(1, (int)Math.Ceiling(pixels.Height));
        byte[] Render(ImageSource source)
        {
            var visual = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(visual, scaling);
            double scale = Math.Min(width / source.Width, height / source.Height);
            double w = source.Width * scale, h = source.Height * scale;
            using (var dc = visual.RenderOpen()) dc.DrawImage(source, new Rect((width - w) / 2, (height - h) / 2, w, h));
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
            var data = new byte[width * height * 4]; bitmap.CopyPixels(data, width * 4, 0); return data;
        }
        // Use the same rasterization for endpoints, blends and the main action.
        // Switching between a native DrawingImage and a screen-sized bitmap
        // changes edge filtering at non-native sizes, especially on white.
        byte[] after = Render(amount <= 0 ? neutral : frame);
        if (amount is > 0 and < 1)
        {
            byte[] before = Render(neutral); int mix = (int)Math.Round(amount * 256);
            for (int i = 0; i < after.Length; i++) after[i] = (byte)((before[i] * (256 - mix) + after[i] * mix + 128) >> 8);
        }
        var result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, after, width * 4);
        result.Freeze(); return result;
    }
}
