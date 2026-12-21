using System.IO;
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
        var image = new DrawingImage(drawing);
        // Freezing a DrawingImage also freezes its source. Live frames are
        // written again on the next tick, on this same dispatcher.
        if (frame.IsFrozen) image.Freeze();
        return image;
    }
}

// Each player (including the import preview) owns one of these. No bitmap is
// shared across dispatchers, and buffers never reference a decoded atlas.
internal sealed class PetFrameRenderer
{
    private WriteableBitmap? cell;
    private RenderTargetBitmap? raster;
    private WriteableBitmap? blend;
    private byte[]? before, after;

    internal BitmapSource ReadFrame(PetAtlas atlas, int index, int columns, int width, int height)
    {
        // Validate the sheet-local index before multiplication. An installed
        // sheet can be changed or replaced after the package was validated.
        if (index < 0 || columns <= 0 || width <= 0 || height <= 0 ||
            index % columns >= atlas.Width / width || index / columns >= atlas.Height / height)
            throw new InvalidDataException($"Кадр {index} ({width}×{height}, столбцов {columns}) вне листа {atlas.Width}×{atlas.Height}.");

        var area = new Int32Rect(index % columns * width, index / columns * height, width, height);
        if (cell is null || cell.PixelWidth != width || cell.PixelHeight != height ||
            cell.DpiX != atlas.DpiX || cell.DpiY != atlas.DpiY || cell.IsFrozen)
            cell = new WriteableBitmap(width, height, atlas.DpiX, atlas.DpiY, PixelFormats.Bgra32, null);

        // Copy just this rectangle. Creating a WIC crop for every frame also
        // kept the entire sheet alive while WPF was displaying the old frame.
        cell.WritePixels(area, atlas.Pixels, atlas.Width * 4, 0, 0);
        return cell;
    }

    internal ImageSource Transition(ImageSource frame, ImageSource neutral, int index, int count, int frames, Size pixels, BitmapScalingMode scaling)
    {
        int span = Math.Min(frames, (count - 1) / 2);
        if (span <= 0) return frame;
        double amount = Math.Min(1, Math.Min(index, count - 1 - index) / (double)span);
        // Ease into and out of the shared pose. A linear mix changes the entire
        // silhouette and shadow immediately on the frame next to a clip boundary.
        if (span >= 6) amount = amount * amount * (3 - 2 * amount);
        // Never create a display surface larger than the maximum native frame
        // on high-DPI monitors. Preserve the aspect ratio when scaling down.
        double limit = Math.Min(1, 2048 / Math.Max(pixels.Width, pixels.Height));
        int width = Math.Max(1, (int)Math.Ceiling(pixels.Width * limit));
        int height = Math.Max(1, (int)Math.Ceiling(pixels.Height * limit));
        if (raster is null || raster.PixelWidth != width || raster.PixelHeight != height)
        {
            raster = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            before = after = null;
            blend = null;
        }
        void Render(ImageSource source)
        {
            var visual = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(visual, scaling);
            double scale = Math.Min(width / source.Width, height / source.Height);
            double w = source.Width * scale, h = source.Height * scale;
            using (var dc = visual.RenderOpen()) dc.DrawImage(source, new Rect((width - w) / 2, (height - h) / 2, w, h));
            raster.Clear();
            raster.Render(visual);
        }
        // Use the same rasterization for endpoints, blends and the main action.
        // Switching between a native DrawingImage and a screen-sized bitmap
        // changes edge filtering at non-native sizes, especially on white.
        Render(amount <= 0 ? neutral : frame);
        if (amount <= 0 || amount >= 1) return raster;

        int stride = width * 4;
        after ??= new byte[stride * height];
        before ??= new byte[stride * height];
        blend ??= new WriteableBitmap(width, height, 96, 96, PixelFormats.Pbgra32, null);
        raster.CopyPixels(after, stride, 0);
        Render(neutral);
        raster.CopyPixels(before, stride, 0);
        int mix = (int)Math.Round(amount * 256);
        for (int i = 0; i < after.Length; i++) after[i] = (byte)((before[i] * (256 - mix) + after[i] * mix + 128) >> 8);
        blend.WritePixels(new Int32Rect(0, 0, width, height), after, stride, 0);
        return blend;
    }

    internal void Release()
    {
        cell = blend = null;
        raster = null;
        before = after = null;
    }
}
