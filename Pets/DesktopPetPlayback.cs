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

    private void ApplyMotionSettings(JsonNode? workspace, bool modeChanged)
    {
        if (active is null) return;
        var next = DisabledMotions(workspace, active.Id);
        if (!modeChanged && disabledMotions.SetEquals(next)) return;
        disabledMotions = next;
        upcoming.Clear();
        if (pinned is not null && !MotionEnabled(pinned)) pinned = null;
        if (modeChanged || (interactionEnabled && (interaction.Waiting || current is null || !MotionEnabled(current))))
        {
            ResetInteraction();
            PlayNext(showStill: interactionEnabled || !HasEnabledMotion);
        }
        else if (!HasEnabledMotion) elapsed.Stop();
        else if (current is null || sheet is null || !MotionEnabled(current)) PlayNext();
        else if (!paused) elapsed.Start();
    }

    private void UsePet(Pet selected, string folder, JsonNode? workspace = null)
    {
        // Retain the unrounded placement, rather than accumulating HWND pixel
        // rounding every time a different canvas/scale is selected.
        Point? anchor = IsLoaded && active is not null ? standingAnchor ?? GroundAnchor : null;
        active = selected;
        ResetInteraction();
        disabledMotions = DisabledMotions(workspace, selected.Id);
        controls.SetPetName(selected.Name);
        root = folder;
        loadedManifestUtc = File.GetLastWriteTimeUtc(Path.Combine(root, "pet.json"));
        upcoming.Clear();
        unavailable.Clear();
        visibleBounds.Clear();
        renderer.Release();
        current = null;
        sheet = null;
        spareSheet = null;
        displayedFrame = null;
        neutralFrame = null;
        entryFrame = null;
        displayedViewport = null;
        sheetFile = null;
        preloaded = null;
        preloadedFile = null;
        pinned = null;
        idle.ScaleY = 1;
        if (!PlayNext(showStill: interactionEnabled || !HasEnabledMotion) && !(lowMemory && paused) && selected != builtins[0])
        {
            UsePet(builtins[0], Assets);
            return;
        }
        if (sheet is null) return;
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
                var atlas = sheetFile == file && sheet is not null ? sheet : PetAtlas.Read(Path.Combine(root, file));
                var first = ReadCell(atlas, clip, 0);
                result = ReferenceGroundLevel(first, clip.Viewport);
            }
        }
        catch (Exception error) when (FrameError(error))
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
            bool stillOnly = showStill && !HasEnabledMotion;
            var order = active.Animations.Where(clip => !unavailable.Contains(clip) &&
                (stillOnly || (MotionEnabled(clip) && (pinned is null || clip == pinned)))).ToArray();
            for (int index = shuffleMotions && !showStill ? order.Length - 1 : 0; index > 0; index--)
            {
                int swap = random.Next(index + 1);
                (order[index], order[swap]) = (order[swap], order[index]);
            }
            if (!showStill && !firstReaction && !shuffleMotions && pinned is null && current is not null)
            {
                int index = Array.IndexOf(order, current);
                if (index >= 0) order = order.Skip(index + 1).Concat(order.Take(index + 1)).ToArray();
            }
            if (!showStill && !firstReaction && shuffleMotions && order.Length > 1 && order[0] == current)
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
                // Snapshot the outgoing pose before reusing the display buffer.
                entryFrame = !showStill && !lowMemory && changedPose && outgoing is not null
                    ? PetFrames.Present(DetachBitmap(outgoing), outgoingViewport) : null;
                if (changedPose) neutralFrame = null;
                lastFrame = -1;
                elapsed.Restart();
                animationOffset = 0;
                if (paused || showStill) elapsed.Stop();
                DrawFrame(0);
                if (showStill)
                {
                    upcoming.Clear();
                    if (interactionEnabled) WaitForActivity(afterMotion: false);
                }
                else
                {
                    firstReaction = false;
                    interaction.Stop();
                    timer.Interval = FrameInterval;
                    PreloadSheet(first.Next ?? NextClipFile());
                }
                return true;
            }
            catch (OutOfMemoryException)
            {
                ReduceMemory(pause: true);
                return false;
            }
            catch (Exception error) when (FrameError(error)) { RejectMotion(next, 0, error); }
        }
        elapsed.Stop();
        return false;
    }

    private PetAtlas GetSheet(string file)
    {
        if (sheetFile == file && sheet is not null) return sheet;
        // The worker never waits on the dispatcher. At a clip boundary reuse
        // its result instead of decoding a second copy of the same large PNG.
        bool matches = preloadedFile == file;
        var pending = preloaded;
        preloaded = null;
        preloadedFile = null;
        PetAtlas? ready = null;
        try { ready = pending?.GetAwaiter().GetResult(); }
        catch (OutOfMemoryException) { ReduceMemory(pause: false); }
        var previous = sheet?.Pixels;
        // The visible frame has its own pixels. In low-memory mode decode
        // directly into the current buffer, with no background reader.
        if (lowMemory) { sheet = null; sheetFile = null; }
        var next = matches && ready is not null ? ready :
            PetAtlas.Read(Path.Combine(root, file), lowMemory ? previous : ready?.Pixels ?? spareSheet);
        spareSheet = lowMemory ? null : previous;
        return next;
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
        if (lowMemory || file is null || file == sheetFile)
        {
            preloaded = null;
            preloadedFile = null;
            return;
        }
        if (preloadedFile == file) return;
        string path = Path.Combine(root, file);
        preloadedFile = file;
        var reuse = spareSheet;
        spareSheet = null;
        preloaded = Task.Run<PetAtlas?>(() =>
        {
            try { return PetAtlas.Read(path, reuse); }
            catch (Exception error) when (FrameError(error))
            { return null; }
        });
    }

    // A reaction only needs sheets from the current clip, never the next clip.
    private string? NextClipFile() => interactionEnabled ? null : upcoming.FirstOrDefault()?.Locate(0).File;

    private void ResetInteraction()
    {
        interaction.Stop();
        timer.Interval = FrameInterval;
        firstReaction = interactionEnabled;
        restingFrame = null;
        restingViewport = null;
        restingImage = null;
        idle.ScaleY = 1;
    }

    private void WaitForActivity(bool afterMotion)
    {
        elapsed.Reset();
        animationOffset = 0;
        idle.ScaleY = 1;
        entryFrame = null;
        if (!afterMotion)
        {
            // Keep the first presentation independent of the reusable frame
            // buffer. It is also the resting pose for pets without a neutral PNG.
            restingFrame = displayedFrame;
            restingViewport = displayedViewport;
            restingImage = sprite.Source;
            renderer.Release();
        }
        else if (restingImage is not null)
        {
            displayedFrame = restingFrame;
            displayedViewport = restingViewport;
            sprite.Source = restingImage;
        }
        var sample = SessionActivity.Read();
        interaction.Wait(SessionActivity.Now, sample, afterMotion);
        timer.Interval = RestInterval;
    }

    private void ObserveActivity(uint now, uint? input)
    {
        if (!interactionEnabled || paused || dragging || !HasEnabledMotion || !interaction.Accept(now, input)) return;
        if (!PlayNext() && !paused) WaitForActivity(afterMotion: true);
    }

    private void RenderFrame()
    {
        if (interaction.Waiting)
        {
            if (!paused && !dragging && HasEnabledMotion)
            {
                var sample = SessionActivity.Read();
                ObserveActivity(SessionActivity.Now, sample);
            }
            return;
        }
        if (current is null || !elapsed.IsRunning) return;

        if (current.FrameCount == 1)
        {
            if (interactionEnabled)
            {
                // A one-frame pet gets a single small motion, never an idle loop.
                double progress = AnimationSeconds / 1.1;
                if (progress >= 1) AdvanceMotion();
                else if (SystemParameters.ClientAreaAnimation) idle.ScaleY = 1 + .035 * Math.Sin(progress * Math.PI);
            }
            else if (active?.Animations.Length == 1)
                idle.ScaleY = 1 + .012 * Math.Pow(Math.Sin(AnimationSeconds * Math.PI / 4.4), 2);
            else if (AnimationSeconds >= 1d / current.Fps) AdvanceMotion();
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
            AdvanceMotion();
            return;
        }
        // Show every source frame in sequence, including after delayed loads.
        ShowFrame(Math.Min(frame, Math.Max(0, lastFrame + 1)));
    }

    private void AdvanceMotion()
    {
        if (interactionEnabled)
        {
            WaitForActivity(afterMotion: true);
            return;
        }
        if (!PlayNext() && !paused && active != builtins[0]) UsePet(builtins[0], Assets);
    }

    private static bool FrameError(Exception error) => error is IOException or InvalidDataException
        or NotSupportedException or ArgumentException or FormatException or InvalidOperationException
        or UnauthorizedAccessException or System.Runtime.InteropServices.COMException;

    private void RejectMotion(AnimationClip clip, int index, Exception error)
    {
        if (!unavailable.Add(clip)) return;
        if (pinned == clip) pinned = null;
        PlaybackDiagnostic("pet-frame",
            $"pet={active?.Id} clip={clip.Name} frame={index} sheet={sheetFile} error={error.GetType().Name}: {error.Message}");
    }

    private void ReduceMemory(bool pause)
    {
        int frame = lastFrame;
        lowMemory = true;
        spareSheet = null;
        preloaded = null;
        preloadedFile = null;
        entryFrame = null;
        renderer.Release();
        if (pause)
        {
            elapsed.Stop();
            paused = true;
            sheet = null;
            neutralFrame = null;
            sheetFile = null;
            lastFrame = -1;
        }
        // Only handle allocation failure inside the player, never swallow a
        // process-wide exception. Even writing a log can run out of memory.
        try { PlaybackDiagnostic("pet-memory", $"pet={active?.Id} frame={frame} paused={pause}"); }
        catch (OutOfMemoryException) { }
    }

    private void ShowFrame(int index)
    {
        if (current is null) return;
        try { DrawFrame(index); }
        catch (OutOfMemoryException) { ReduceMemory(pause: true); }
        catch (Exception error) when (FrameError(error))
        {
            RejectMotion(current, index, error);
            AdvanceMotion();
        }
    }

    private void DrawFrame(int index)
    {
        if (index == lastFrame || current is null || sheet is null) return;
        if ((uint)index >= (uint)current.FrameCount) throw new InvalidDataException("Неверный номер кадра.");

        if (CurrentNeutral is { } neutral && (index == 0 || index == current.FrameCount - 1))
        {
            neutralFrame ??= ReadSheet(Path.Combine(root, neutral.File));
            displayedFrame = neutralFrame;
            displayedViewport = neutral.Viewport;
            PresentFrame(index);
            return;
        }

        var part = current.Locate(index);
        bool changedSheet = sheetFile != part.File;
        if (changedSheet)
        {
            if (preloadedFile == part.File && preloaded?.IsCompleted == false) return;
            sheet = GetSheet(part.File);
            sheetFile = part.File;
        }
        displayedFrame = ReadCell(sheet, current, part.Index);
        displayedViewport = current.Viewport;
        PresentFrame(index);
        if (changedSheet) PreloadSheet(part.Next ?? NextClipFile());
    }

    private BitmapSource ReadCell(PetAtlas atlas, AnimationClip clip, int index) =>
        clip.FrameWidth <= 0 || clip.FrameHeight <= 0
            ? renderer.ReadFrame(atlas, 0, 1, atlas.Width, atlas.Height)
            : renderer.ReadFrame(atlas, index, clip.Columns, clip.FrameWidth, clip.FrameHeight);

    private void PresentFrame(int index)
    {
        if (displayedFrame is null || current is null) return;
        ImageSource presentation = PetFrames.Present(displayedFrame, displayedViewport);
        if (!lowMemory && CurrentNeutral is { BlendFrames: > 0 } pose && neutralFrame is not null)
        {
            var dpi = Compatibility.GetDpi(sprite);
            var pixels = new Size(Math.Max(1, sprite.ActualWidth > 0 ? sprite.ActualWidth : Width) * dpi.DpiScaleX,
                Math.Max(1, sprite.ActualHeight > 0 ? sprite.ActualHeight : Height) * dpi.DpiScaleY);
            int entrySpan = Math.Min(pose.BlendFrames, (current.FrameCount - 1) / 2);
            ImageSource reference = entryFrame is not null && index < entrySpan
                ? entryFrame : PetFrames.Present(neutralFrame, pose.Viewport);
            try
            {
                presentation = renderer.Transition(presentation, reference,
                    index, current.FrameCount, pose.BlendFrames, pixels, RenderOptions.GetBitmapScalingMode(sprite));
            }
            catch (OutOfMemoryException)
            {
                // The native frame is already available. Keep showing it
                // without the optional crossfade and speculative next sheet.
                ReduceMemory(pause: false);
            }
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
