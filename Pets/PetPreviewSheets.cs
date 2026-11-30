using System.IO;
using System.Windows.Media.Imaging;

namespace Sputnik;

// The import preview uses the same full-resolution images as playback, but
// retains only the currently displayed sheet and one look-ahead sheet.
internal sealed class PetPreviewSheets : IDisposable
{
    private readonly string[] paths;
    private BitmapSource? current;
    private int currentIndex;
    private Task<BitmapSource>? next;
    private int nextIndex = -1;
    private bool disposed;

    private PetPreviewSheets(string[] paths, BitmapSource first)
    {
        this.paths = paths;
        current = first;
    }

    internal static async Task<PetPreviewSheets> Open(string[] paths)
    {
        if (paths.Length == 0) throw new InvalidDataException("Нет PNG-листов анимации.");
        return new PetPreviewSheets(paths, await Task.Run(() => DesktopPetWindow.ReadSheet(paths[0])).ConfigureAwait(false));
    }

    internal bool TryGet(int index, out BitmapSource? bitmap)
    {
        bitmap = null;
        if (disposed) return false;
        if (index != currentIndex)
        {
            if (nextIndex != index) Preload(index);
            if (next?.IsCompleted != true) return false;
            current = next.GetAwaiter().GetResult();
            currentIndex = index;
            next = null;
            nextIndex = -1;
        }
        bitmap = current;
        if (paths.Length > 1) Preload((index + 1) % paths.Length);
        return bitmap is not null;
    }

    private void Preload(int index)
    {
        if (disposed || nextIndex == index || currentIndex == index) return;
        string path = paths[index];
        nextIndex = index;
        next = Task.Run(() => DesktopPetWindow.ReadSheet(path));
    }

    public void Dispose()
    {
        disposed = true;
        current = null;
        next = null;
        nextIndex = -1;
    }
}
