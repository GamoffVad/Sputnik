using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Sputnik;

internal sealed partial class DesktopPetWindow
{
    private void SelectFromStore(string desired, JsonNode? workspace)
    {
        Pet? selected = builtins.FirstOrDefault(pet => pet.Id == desired);
        string folder = Assets;
        if (selected is null && desired.Length is > 0 and < 50 &&
            desired.All(character => character is '-' or >= '0' and <= '9' or >= 'A' and <= 'Z' or >= 'a' and <= 'z'))
        {
            folder = Path.Combine(App.DataDirectory, "pets", desired);
            try
            {
                selected = JsonSerializer.Deserialize<Pet>(System.IO.File.ReadAllText(Path.Combine(folder, "pet.json")), Json);
            }
            catch (Exception error) when (error is IOException or JsonException) { }
        }

        UsePet(selected ?? builtins.FirstOrDefault(pet => pet.Id == "klyaksa") ?? builtins[0],
            selected is null ? Assets : folder, workspace);
    }

    private static JsonNode? ReadWorkspace()
    {
        try
        {
            string path = Path.Combine(App.DataDirectory, "workspace.json");
            return JsonNode.Parse(System.IO.File.ReadAllText(path));
        }
        catch (Exception error) when (error is IOException or JsonException)
        {
            return null;
        }
    }

    private static HashSet<string> DisabledMotions(JsonNode? workspace, string id) =>
        new((workspace?["disabledMotions"] as JsonObject)?[id] is JsonArray items
            ? items.OfType<JsonValue>().Select(item => item.TryGetValue<string>(out var name) ? name : "").Where(name => name.Length > 0)
            : [], StringComparer.Ordinal);

    private void ApplyMotionSettings(JsonNode? workspace)
    {
        if (active is null) return;
        var next = DisabledMotions(workspace, active.Id);
        if (disabledMotions.SetEquals(next)) return;
        disabledMotions = next;
        upcoming.Clear();
        if (pinned is not null && !MotionEnabled(pinned)) pinned = null;
        if (!HasEnabledMotion) elapsed.Stop();
        else if (current is null || !MotionEnabled(current)) PlayNext();
        else if (!paused) elapsed.Start();
    }

    private void UsePet(Pet selected, string folder, JsonNode? workspace = null)
    {
        // Retain the unrounded placement, rather than accumulating HWND pixel
        // rounding every time a different canvas/scale is selected.
        Point? anchor = IsLoaded && active is not null ? standingAnchor ?? GroundAnchor : null;
        active = selected;
        disabledMotions = DisabledMotions(workspace, selected.Id);
        controls.SetPetName(selected.Name);
        root = folder;
        loadedManifestUtc = File.GetLastWriteTimeUtc(Path.Combine(root, "pet.json"));
        upcoming.Clear();
        unavailable.Clear();
        visibleBounds.Clear();
        current = null;
        sheet = null;
        displayedFrame = null;
        neutralFrame = null;
        entryFrame = null;
        displayedViewport = null;
        sheetFile = null;
        preloaded = null;
        preloadedFile = null;
        pinned = null;
        idle.ScaleY = 1;
        if (!PlayNext() && !(!HasEnabledMotion && PlayNext(showStill: true)) && selected.Id != "hudi" && selected != builtins[0])
        {
            UsePet(builtins[0], Assets);
            return;
        }
        if ((neutralFrame ?? displayedFrame) is { } frame)
        {
            double scale = Math.Min(1, 224d / Math.Max(frame.PixelWidth, frame.PixelHeight));
            var thumbnail = scale < 1 ? new TransformedBitmap(frame, new ScaleTransform(scale, scale)) : frame;
            Application.Current.Resources[StickyNoteWindow.PetPortraitMaskKey] = PetFrames.PortraitMask(thumbnail);
        }
        groundLevel = ReferenceGround(selected);
        if (anchor is { } fixedAnchor)
        {
            standingAnchor = fixedAnchor;
            restingOrigin = new Point(fixedAnchor.X - Width / 2, fixedAnchor.Y - Height * groundLevel);
            PositionAtRest();
        }
    }

    private double ReferenceGround(Pet selected)
    {
        var clip = current ?? selected.Animations.FirstOrDefault();
        string key = Path.GetFullPath(root) + "|" + selected.Id + "|" + clip?.Name + "|" + loadedManifestUtc.Ticks;
        if (groundLevels.TryGetValue(key, out double cached)) return cached;
        double result = 1;
        try
        {
            // Pick one resting reference for the whole pet. Never follow the
            // animated bounds: jumping, bowing and cloth movement remain natural.
            var neutral = clip?.Neutral ?? selected.Neutral;
            if (neutral is not null)
                result = ReferenceGroundLevel(neutralFrame ?? ReadSheet(Path.Combine(root, neutral.File)), neutral.Viewport);
            else if (clip is not null)
            {
                string file = clip.Locate(0).File;
                var bitmap = sheetFile == file && sheet is not null ? sheet : ReadSheet(Path.Combine(root, file));
                BitmapSource first = clip.FrameWidth > 0 && clip.FrameHeight > 0
                    ? new CroppedBitmap(bitmap, new Int32Rect(0, 0, clip.FrameWidth, clip.FrameHeight)) : bitmap;
                result = ReferenceGroundLevel(first, clip.Viewport);
            }
        }
        catch (Exception error) when (error is IOException or NotSupportedException or ArgumentException or InvalidOperationException)
        { App.WriteDiagnostic("pet-ground", selected.Id + ": " + error.Message); }
        groundLevels[key] = result;
        return result;
    }

    internal static double ReferenceGroundLevel(BitmapSource source, PetViewport? viewport)
    {
        BitmapSource frame = source.Format == PixelFormats.Bgra32 || source.Format == PixelFormats.Pbgra32
            ? source : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int width = frame.PixelWidth, height = frame.PixelHeight, stride = width * 4;
        var pixels = new byte[stride * height]; frame.CopyPixels(pixels, stride, 0);
        // Ignore a soft contact shadow and isolated specks below the feet.
        int minimum = Math.Max(1, (int)Math.Ceiling(width * .01)), bottom = -1;
        foreach (int opacity in new[] { 192, 64 })
        {
            for (int y = height - 1; y >= 0; y--)
            {
                int count = 0;
                for (int x = 0; x < width; x++)
                    if (pixels[y * stride + x * 4 + 3] >= opacity && ++count >= minimum) break;
                if (count >= minimum) { bottom = y + 1; break; }
            }
            if (bottom >= 0) break;
        }
        if (bottom < 0) return 1;
        var canvas = viewport?.Bounds ?? new Rect(0, 0, width, height);
        double scale = 1 / Math.Max(canvas.Width, canvas.Height);
        return Compatibility.Clamp((1 - canvas.Height * scale) / 2 + (bottom - canvas.Y) * scale, 0, 1);
    }

    private bool PlayNext(bool showStill = false)
    {
        if (active is null) return false;
        if (upcoming.Count == 0)
        {
            var order = active.Animations.Where(clip => !unavailable.Contains(clip) &&
                (showStill || (MotionEnabled(clip) && (pinned is null || clip == pinned)))).ToArray();
            for (int index = shuffleMotions ? order.Length - 1 : 0; index > 0; index--)
            {
                int swap = random.Next(index + 1);
                (order[index], order[swap]) = (order[swap], order[index]);
            }
            if (!shuffleMotions && pinned is null && current is not null)
            {
                int index = Array.IndexOf(order, current);
                if (index >= 0) order = order.Skip(index + 1).Concat(order.Take(index + 1)).ToArray();
            }
            if (shuffleMotions && order.Length > 1 && order[0] == current)
            {
                int swap = random.Next(1, order.Length);
                (order[0], order[swap]) = (order[swap], order[0]);
            }

            foreach (var clip in order) upcoming.Enqueue(clip);
        }

        while (upcoming.Count != 0)
        {
            var next = upcoming.Dequeue();
            try
            {
                var first = next.Locate(0);
                sheet = GetSheet(first.File);
                sheetFile = first.File;
                var previousPose = CurrentNeutral;
                var outgoing = current is null ? null : displayedFrame;
                var outgoingViewport = displayedViewport;
                current = next;
                bool changedPose = previousPose?.File != CurrentNeutral?.File || previousPose?.Viewport != CurrentNeutral?.Viewport;
                // A CroppedBitmap keeps its entire atlas alive. A transition
                // only needs this one frame, with the original viewport.
                entryFrame = changedPose && outgoing is not null
                    ? PetFrames.Present(DetachBitmap(outgoing), outgoingViewport) : null;
                if (changedPose) neutralFrame = null;
                lastFrame = -1;
                elapsed.Restart();
                animationOffset = 0;
                if (paused || showStill) elapsed.Stop();
                ShowFrame(0);
                if (showStill) upcoming.Clear();
                else PreloadSheet(first.Next ?? upcoming.FirstOrDefault()?.Locate(0).File);
                return true;
            }
            catch (Exception error) when (error is IOException or NotSupportedException or ArgumentException or FormatException or InvalidOperationException)
            {
                unavailable.Add(next);
            }
        }
        return false;
    }

    private BitmapSource GetSheet(string file)
    {
        if (sheetFile == file && sheet is not null) return sheet;
        var bitmap = preloadedFile == file && preloaded?.Status == TaskStatus.RanToCompletion
            ? preloaded.Result : null;
        bitmap ??= ReadSheet(Path.Combine(root, file));
        if (preloadedFile == file)
        {
            preloaded = null;
            preloadedFile = null;
        }
        // Both bundled and imported atlases can be large. Reuse the current
        // sheet for pinned loops, but retain no historical decoded atlases.
        return bitmap;
    }

    internal static BitmapSource DetachBitmap(BitmapSource source)
    {
        int stride = (source.PixelWidth * source.Format.BitsPerPixel + 7) / 8;
        var pixels = new byte[stride * source.PixelHeight];
        source.CopyPixels(pixels, stride, 0);
        var copy = BitmapSource.Create(source.PixelWidth, source.PixelHeight, source.DpiX, source.DpiY,
            source.Format, source.Palette, pixels, stride);
        copy.Freeze();
        return copy;
    }

    internal static BitmapSource ReadSheet(string file)
    {
        using var stream = System.IO.File.OpenRead(file);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    private void PreloadSheet(string? file)
    {
        if (file is null || file == sheetFile)
        {
            preloaded = null;
            preloadedFile = null;
            return;
        }
        if (preloadedFile == file) return;
        string path = Path.Combine(root, file);
        preloadedFile = file;
        preloaded = Task.Run<BitmapSource?>(() =>
        {
            try { return ReadSheet(path); }
            catch (Exception error) when (error is IOException or NotSupportedException or ArgumentException or FormatException or InvalidOperationException)
            { return null; }
        });
    }

    private void RenderFrame()
    {
        if (current is null || !elapsed.IsRunning) return;

        if (current.FrameCount == 1)
        {
            if (active?.Animations.Length == 1)
                idle.ScaleY = 1 + .012 * Math.Pow(Math.Sin(AnimationSeconds * Math.PI / 4.4), 2);
            else if (AnimationSeconds >= 1d / current.Fps && !PlayNext())
                UsePet(builtins[0], Assets);
            return;
        }

        int frame = (int)(AnimationSeconds * current.Fps);
        if (frame >= current.FrameCount)
        {
            // A slow sheet load or a busy UI must not silently skip the rest
            // of a clip when the wall clock moves past its nominal duration.
            if (lastFrame < current.FrameCount - 1)
            {
                ShowFrame(Math.Max(0, lastFrame + 1));
                return;
            }
            if (!PlayNext() && active?.Id != "hudi")
                UsePet(builtins[0], Assets);
            return;
        }
        // Show every source frame in sequence, including after delayed loads.
        ShowFrame(Math.Min(frame, Math.Max(0, lastFrame + 1)));
    }

    private void ShowFrame(int index)
    {
        if (index == lastFrame || current is null || sheet is null) return;

        if (CurrentNeutral is { } neutral && (index == 0 || index == current.FrameCount - 1))
        {
            neutralFrame ??= ReadSheet(Path.Combine(root, neutral.File));
            displayedFrame = neutralFrame;
            displayedViewport = neutral.Viewport;
            PresentFrame(index);
            return;
        }

        var part = current.Locate(index);
        if (sheetFile != part.File)
        {
            if (preloadedFile == part.File && preloaded?.IsCompleted == false) return;
            try
            {
                sheet = GetSheet(part.File);
                sheetFile = part.File;
            }
            catch (Exception error) when (error is IOException or NotSupportedException or ArgumentException or FormatException or InvalidOperationException)
            {
                unavailable.Add(current);
                if (!PlayNext() && active?.Id != "hudi") UsePet(builtins[0], Assets);
                return;
            }
            PreloadSheet(part.Next ?? upcoming.FirstOrDefault()?.Locate(0).File);
        }
        if (current.FrameWidth <= 0 || current.FrameHeight <= 0)
            displayedFrame = sheet;
        else
        {
            int x = part.Index % current.Columns * current.FrameWidth;
            int y = part.Index / current.Columns * current.FrameHeight;
            var frame = new CroppedBitmap(sheet, new Int32Rect(x, y, current.FrameWidth, current.FrameHeight));
            frame.Freeze();
            displayedFrame = frame;
        }
        displayedViewport = current.Viewport;
        PresentFrame(index);
    }

    private void PresentFrame(int index)
    {
        if (displayedFrame is null || current is null) return;
        ImageSource presentation = PetFrames.Present(displayedFrame, displayedViewport);
        if (CurrentNeutral is { BlendFrames: > 0 } pose && neutralFrame is not null)
        {
            var dpi = VisualTreeHelper.GetDpi(sprite);
            var pixels = new Size(Math.Max(1, sprite.ActualWidth > 0 ? sprite.ActualWidth : Width) * dpi.DpiScaleX,
                Math.Max(1, sprite.ActualHeight > 0 ? sprite.ActualHeight : Height) * dpi.DpiScaleY);
            int entrySpan = Math.Min(pose.BlendFrames, (current.FrameCount - 1) / 2);
            ImageSource reference = entryFrame is not null && index < entrySpan
                ? entryFrame : PetFrames.Present(neutralFrame, pose.Viewport);
            presentation = PetFrames.Transition(presentation, reference,
                index, current.FrameCount, pose.BlendFrames, pixels, RenderOptions.GetBitmapScalingMode(sprite));
            if (presentation is BitmapSource combined && !ReferenceEquals(combined, displayedFrame))
            {
                displayedFrame = combined;
                displayedViewport = null;
            }
        }
        sprite.Source = presentation;
        lastFrame = index;
    }
}
