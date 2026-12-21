using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Sputnik;

// Keep the large decoded pixels out of WPF's image cache. The player hands
// the previous buffer to the worker only after copying the last visible cell.
internal sealed class PetAtlas
{
    internal readonly int Width, Height;
    internal readonly double DpiX, DpiY;
    internal readonly byte[] Pixels;

    private PetAtlas(BitmapSource bitmap, byte[]? reuse)
    {
        Width = bitmap.PixelWidth;
        Height = bitmap.PixelHeight;
        DpiX = bitmap.DpiX;
        DpiY = bitmap.DpiY;
        PetPackages.ValidateImageSize(Width, Height);
        int length = checked(Width * Height * 4);
        Pixels = reuse is not null && reuse.Length >= length ? reuse : new byte[BufferSize(length)];
        if (bitmap.Format != PixelFormats.Bgra32)
            bitmap = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        bitmap.CopyPixels(Pixels, Width * 4, 0);
    }

    // Similar large sheets should fit in the same pair of buffers regardless
    // of playback order. Otherwise the first 112.5 -> 118.7 MiB change can
    // leave two superseded arrays on the large object heap until the next GC.
    internal static int BufferSize(int length)
    {
        const int step = 8 * 1024 * 1024;
        if (length < 8 * step) return length;
        return Math.Min(PetPackages.MaximumImagePixels * 4, (length + step - 1) / step * step);
    }

    internal static PetAtlas Read(string path, byte[]? reuse = null)
    {
        using var stream = File.OpenRead(path);
        var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None);
        return new PetAtlas(decoder.Frames[0], reuse);
    }
}
