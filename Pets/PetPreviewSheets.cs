using System.IO;

namespace Sputnik;

// The import preview uses the same full-resolution images as playback, but
// retains only the currently displayed sheet and one look-ahead sheet.
internal sealed class PetPreviewSheets : IDisposable
{
    private readonly string[] paths;
    private PetAtlas? current;
    private int currentIndex;
    private Task<PetAtlas>? next;
    private int nextIndex = -1;
    private bool disposed;

    private PetPreviewSheets(string[] paths, PetAtlas first)
    {
        this.paths = paths;
        current = first;
    }

    internal static async Task<PetPreviewSheets> Open(string[] paths)
    {
        if (paths.Length == 0) throw new InvalidDataException("Нет PNG-листов анимации.");
        return new PetPreviewSheets(paths, await Task.Run(() => PetAtlas.Read(paths[0])).ConfigureAwait(false));
    }

    internal bool TryGet(int index, out PetAtlas? bitmap)
    {
        bitmap = null;
        if (disposed) return false;
        byte[]? reuse = null;
        if (index != currentIndex)
        {
            if (nextIndex != index) Preload(index);
            if (next?.IsCompleted != true) return false;
            reuse = current?.Pixels;
            current = next.GetAwaiter().GetResult();
            currentIndex = index;
            next = null;
            nextIndex = -1;
        }
        bitmap = current;
        if (paths.Length > 1) Preload((index + 1) % paths.Length, reuse);
        return bitmap is not null;
    }

    private void Preload(int index, byte[]? reuse = null)
    {
        if (disposed || nextIndex == index || currentIndex == index) return;
        string path = paths[index];
        nextIndex = index;
        next = Task.Run(() => PetAtlas.Read(path, reuse));
    }

    public void Dispose()
    {
        disposed = true;
        current = null;
        next = null;
        nextIndex = -1;
    }
}
