using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

static class Check
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly Assembly Assembly = typeof(Sputnik.App).Assembly;
    static Type T(string name) => Assembly.GetType("Sputnik." + name)!;
    static object? Call(object target, string name, params object?[] args) =>
        (target as Type ?? target.GetType()).GetMethod(name, Flags)!.Invoke(target is Type ? null : target, args);
    static object? Field(object target, string name) => target.GetType().GetField(name, Flags)!.GetValue(target);
    static byte[] SheetPixels(object target) => (byte[])Field(target, "Pixels")!;
    static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    static byte[] Pixels(BitmapSource source)
    {
        var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var bytes = new byte[source.PixelWidth * source.PixelHeight * 4];
        converted.CopyPixels(bytes, source.PixelWidth * 4, 0); return bytes;
    }
    static BitmapSource Read(string path) => (BitmapSource)Call(T("DesktopPetWindow"), "ReadSheet", path)!;
    static BitmapSource Detach(BitmapSource source) => (BitmapSource)Call(T("DesktopPetWindow"), "DetachBitmap", source)!;
    static void WaitForPreload(object target)
    {
        if (Field(target, target.GetType().Name == "PetPreviewSheets" ? "next" : "preloaded") is Task next)
            next.GetAwaiter().GetResult();
    }
    static BitmapSource? held;
    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference AdvanceFrame(object window, int frame)
    {
        var previous = new WeakReference(Field(window, "sheet"));
        WaitForPreload(window);
        Call(window, "ShowFrame", frame);
        return previous;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference AdvanceClip(object window, int clip)
    {
        var previous = new WeakReference(Field(window, "sheet"));
        Call(window, "SetPlayback", "clip", clip);
        return previous;
    }
    static void AssertCollected(WeakReference previous, string message)
    {
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        Assert(!previous.IsAlive, message);
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static BitmapSource ProfileCrop(string path, bool detached)
    {
        var source = Read(path);
        var crop = new CroppedBitmap(source, new Int32Rect(0, 0, 960, 960)); crop.Freeze();
        return detached ? Detach(crop) : crop;
    }
    // Optional read-only check for an installed pet, including the first
    // and last cells normally replaced by its shared resting pose.
    static void CheckInstalledPet(string directory)
    {
        var metadata = JsonNode.Parse(File.ReadAllText(Path.Combine(directory, "pet.json")))!;
        var renderer = Activator.CreateInstance(T("PetFrameRenderer"))!;
        int sheets = 0, frames = 0, motions = 0;
        byte[]? pixels = null;
        foreach (var clip in metadata["animations"]!.AsArray().OfType<JsonObject>())
        {
            int width = (int)clip["frameWidth"]!, height = (int)clip["frameHeight"]!;
            int columns = (int)clip["columns"]!, count = (int)clip["frameCount"]!;
            var parts = clip["sheets"]?.AsArray().OfType<JsonObject>() ?? new[] { clip };
            int seen = 0;
            foreach (var part in parts)
            {
                string file = (string)part["file"]!;
                Assert(Path.GetFileName(file) == file && file.EndsWith(".png", StringComparison.OrdinalIgnoreCase),
                    "Expected the local PNG name of an installed pet");
                var atlas = Call(T("PetAtlas"), "Read", Path.Combine(directory, file), pixels)!;
                pixels = SheetPixels(atlas);
                int stride = (int)Field(atlas, "Width")! * 4;
                int entries = part["frames"]?.GetValue<int>() ?? count;
                byte[]? actual = null;
                for (int i = 0; i < entries; i++)
                {
                    var cell = (BitmapSource)Call(renderer, "ReadFrame", atlas, i, columns, width, height)!;
                    actual ??= new byte[width * height * 4];
                    cell.CopyPixels(actual, width * 4, 0);
                    int offset = i / columns * height * stride + i % columns * width * 4;
                    for (int row = 0; row < height; row++)
                        if (!actual.AsSpan(row * width * 4, width * 4).SequenceEqual(pixels.AsSpan(offset + row * stride, width * 4)))
                            throw new Exception($"Pixel mismatch in {file}, frame {i}, row {row}");
                    seen++;
                }
                sheets++;
            }
            Assert(seen == count, "Frame count differs from the manifest");
            frames += seen;
            motions++;
        }
        Assert(motions > 0 && frames > 0, "Empty collection");
        Console.WriteLine($"PASS exact BGRA pixels for {motions} motions, {sheets} sheets and {frames} frames, process64={Environment.Is64BitProcess}.");
    }

    [STAThread]
    static void Main(string[] args)
    {
        if (args[0] == "--verify-pet")
        {
            CheckInstalledPet(args[1]);
            return;
        }
        if (args[0] == "--profile")
        {
            held = ProfileCrop(args[2], args[1] == "detached"); Pixels(held);
            // Only the benchmark forces collection, to measure retained native
            // storage. The application never forces GC or trims its working set.
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); Thread.Sleep(400);
            using var process = Process.GetCurrentProcess(); process.Refresh();
            Console.WriteLine($"{args[1]} working={process.WorkingSet64 / 1048576d:F1}MiB private={process.PrivateMemorySize64 / 1048576d:F1}MiB; {held.PixelWidth}x{held.PixelHeight}");
            return;
        }
        string root = Path.GetFullPath(args[0]); Directory.CreateDirectory(root);
        const int width = 24, height = 32;
        var paths = Enumerable.Range(0, 3).Select(i => Path.Combine(root, $"sheet-{i}.png")).ToArray();
        for (int page = 0; page < paths.Length; page++)
        {
            var pixels = new byte[width * 2 * height * 4];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width * 2; x++)
            {
                int at = (y * width * 2 + x) * 4;
                pixels[at] = (byte)(25 + page * 40); pixels[at + 1] = (byte)(10 + x * 3);
                pixels[at + 2] = (byte)(20 + y * 5); pixels[at + 3] = (byte)(x < width ? 128 : 255);
            }
            var image = BitmapSource.Create(width * 2, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 2 * 4);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
            using var file = File.Create(paths[page]); encoder.Save(file);
        }
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Sputnik;component/Components/Controls.xaml") });
        var sheet = Read(paths[0]); var crop = new CroppedBitmap(sheet, new Int32Rect(0, 0, width, height)); crop.Freeze();
        var copy = Detach(crop);
        Assert(copy is not CroppedBitmap && copy is not BitmapImage && copy.IsFrozen && Pixels(copy).SequenceEqual(Pixels(crop)), "Detaching changed native pixels or retained crop source");
        var clip = new JsonObject { ["name"] = "QA", ["frameWidth"] = width, ["frameHeight"] = height, ["columns"] = 2,
            ["frameCount"] = 6, ["fps"] = 24, ["sheets"] = new JsonArray(paths.Select(path => (JsonNode)new JsonObject { ["file"] = Path.GetFileName(path), ["frames"] = 2 }).ToArray()) };
        var metadata = new JsonObject { ["id"] = "qa-memory", ["name"] = "QA memory", ["animations"] = new JsonArray(clip) };
        var portrait = (BitmapSource)Call(T("PetsScreen"), "PetPortrait", metadata, root)!;
        Assert(portrait is not CroppedBitmap && portrait is not BitmapImage && Pixels(portrait).SequenceEqual(Pixels(crop)), "Portrait retains the full atlas or changed alpha");
        var window = (Window)Activator.CreateInstance(T("DesktopPetWindow"), new Action<string>(_ => { }), new Action(() => { }))!;
        try
        {
            ((DispatcherTimer)Field(window, "timer")!).Stop();
            var pet = JsonSerializer.Deserialize(metadata.ToJsonString(), T("DesktopPetWindow").GetNestedType("Pet", BindingFlags.NonPublic)!, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            Call(window, "UsePet", pet, root, null);
            var buffers = new HashSet<byte[]>();
            for (int frame = 0; frame < 6; frame++)
            {
                var previous = AdvanceFrame(window, frame);
                buffers.Add(SheetPixels(Field(window, "sheet")!));
                var expected = new CroppedBitmap(Read(paths[frame / 2]), new Int32Rect((frame % 2) * width, 0, width, height));
                var actual = ((Image)Field(window, "sprite")!).Source as BitmapSource;
                Assert(actual is not null && Pixels(actual).SequenceEqual(Pixels(expected)), "Desktop lost/reordered native frame " + frame);
                if (frame is 2 or 4) AssertCollected(previous, "Historical segmented atlas retained");
            }
            Assert(buffers.Count == 2, "Three successive sheets must alternate between two pixel buffers");
            var renderer = Field(window, "renderer")!;
            var atlas = Field(window, "sheet")!;
            foreach (var invalid in new[] { -1, 2, int.MaxValue })
            {
                try
                {
                    Call(renderer, "ReadFrame", atlas, invalid, 2, width, height);
                    throw new Exception($"Out-of-bounds frame {invalid} was accepted");
                }
                catch (TargetInvocationException error) when (error.InnerException is InvalidDataException) { }
            }
            var firstCell = Call(renderer, "ReadFrame", atlas, 0, 2, width, height)!;
            Assert(ReferenceEquals(firstCell, Call(renderer, "ReadFrame", atlas, 1, 2, width, height)),
                "Per-frame allocations returned to the native frame path");
            // Exercise a nonzero row and column, including the very last pixel
            // in the bottom-right cell. The dimensions change between reads.
            foreach (int index in new[] { 3, 1, 2, 0 })
            {
                var cell = (BitmapSource)Call(renderer, "ReadFrame", atlas, index, 2, width, height / 2)!;
                var area = new Int32Rect(index % 2 * width, index / 2 * (height / 2), width, height / 2);
                Assert(Pixels(cell).SequenceEqual(Pixels(new CroppedBitmap(Read(paths[2]), area))),
                    "Wrong stride or source offset for a multi-row sheet");
            }
            string assets = (string)T("DesktopPetWindow").GetField("Assets", Flags)!.GetValue(null)!;
            string fixture = "qa-memory-" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(Path.Combine(assets, fixture));
            var standalone = new JsonArray();
            for (int page = 0; page < paths.Length; page++)
            {
                File.Copy(paths[page], Path.Combine(assets, fixture, Path.GetFileName(paths[page])));
                standalone.Add(new JsonObject { ["name"] = "Builtin " + page, ["file"] = fixture + "/" + Path.GetFileName(paths[page]),
                    ["frameWidth"] = width, ["frameHeight"] = height, ["columns"] = 2, ["frameCount"] = 2, ["fps"] = 24 });
            }
            var bundled = new JsonObject { ["id"] = "qa-builtin", ["name"] = "QA built-in memory", ["animations"] = standalone };
            var bundledPet = JsonSerializer.Deserialize(bundled.ToJsonString(), T("DesktopPetWindow").GetNestedType("Pet", BindingFlags.NonPublic)!, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            Call(window, "UsePet", bundledPet, assets, null);
            Call(window, "SetPlayback", "clip", 0);
            AssertCollected(AdvanceClip(window, 1), "Historical built-in atlas retained after changing clips");
            AssertCollected(AdvanceClip(window, 2), "Second historical built-in atlas retained");
            var sameSheet = Field(window, "sheet");
            Call(window, "SetPlayback", "clip", 2);
            Assert(ReferenceEquals(sameSheet, Field(window, "sheet")), "Pinned single-sheet loop decoded an identical atlas again");
            Assert(Field(window, "preloaded") is null, "Pinned single-sheet loop retains unused preload");

            var diagnostics = new List<string>();
            window.GetType().GetProperty("PlaybackDiagnostic", Flags)!.SetValue(window,
                new Action<string, string>((stage, _) => diagnostics.Add(stage)));
            // A valid first frame followed by a cell outside the PNG used to
            // escape the dispatcher tick as CroppedBitmap.ArgumentException.
            Call(window, "SetShufflePreference", false);
            standalone[0]!["frameCount"] = 3;
            var malformed = JsonSerializer.Deserialize(bundled.ToJsonString(), bundledPet.GetType(),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            // The default mode rests after a failed reaction. Only the next
            // eligible input should start the following healthy motion.
            Call(window, "UsePet", malformed, assets, null);
            var interaction = Field(window, "interaction")!;
            var clock = (Stopwatch)Field(window, "elapsed")!;
            var resting = ((Image)Field(window, "sprite")!).Source;
            Call(interaction, "Wait", 1000u, 900u, false);
            Call(window, "ObserveActivity", 1100u, 1050u);
            Assert(clock.IsRunning && ((string)Field(window, "sheetFile")!).EndsWith("sheet-0.png"),
                "The first reaction did not start on the expected motion");
            Call(window, "ShowFrame", 2);
            Assert(diagnostics.SequenceEqual(new[]{"pet-frame"}) && !clock.IsRunning &&
                ReferenceEquals(resting, ((Image)Field(window, "sprite")!).Source),
                "Invalid cell did not restore the resting pose");
            Call(interaction, "Wait", 2000u, 1900u, true);
            Call(window, "ObserveActivity", 11999u, 11980u);
            Assert(!clock.IsRunning, "Broken motion bypassed the reaction cooldown");
            Call(window, "ObserveActivity", 12100u, 12050u);
            Assert(clock.IsRunning && ((string)Field(window, "sheetFile")!).EndsWith("sheet-1.png") &&
                diagnostics.Count == 1, "The next reaction did not skip the broken motion");
            Console.WriteLine("PASS invalid reaction restored the resting pose and skipped the broken motion after cooldown.");

            // Continuous playback instead advances immediately, including
            // when a preloaded sheet cannot be allocated.
            diagnostics.Clear();
            window.GetType().GetField("interactionEnabled", Flags)!.SetValue(window, false);
            Call(window, "UsePet", malformed, assets, null);
            WaitForPreload(window);
            Call(window, "ShowFrame", 2);
            Assert(diagnostics.SequenceEqual(new[]{"pet-frame"}) && (int)Field(window, "lastFrame")! == 0 &&
                ((string)Field(window, "sheetFile")!).EndsWith("sheet-1.png"), "Invalid cell did not skip just the broken motion");
            Call(window, "ShowFrame", 1);
            Assert((int)Field(window, "lastFrame")! == 1, "Playback stopped after a rejected frame");

            // Simulate an allocation failing on the preload worker. Never
            // exhaust the host's actual memory to test the recovery path.
            Call(window, "UsePet", pet, root, null);
            WaitForPreload(window);
            var currentBuffer = SheetPixels(Field(window, "sheet")!);
            var failed = typeof(Task).GetMethods().Single(m => m.Name=="FromException" && m.IsGenericMethod)
                .MakeGenericMethod(T("PetAtlas")).Invoke(null, new object[]{new OutOfMemoryException("test")});
            window.GetType().GetField("preloaded", Flags)!.SetValue(window, failed);
            Call(window, "ShowFrame", 2);
            Assert(diagnostics.Last()=="pet-memory" && (bool)Field(window,"lowMemory")! && !(bool)Field(window,"paused")!,
                "Failed preload did not switch to on-demand playback");
            Call(window, "ShowFrame", 4);
            Assert(Field(window,"preloaded") is null && Field(window,"spareSheet") is null &&
                ReferenceEquals(currentBuffer, SheetPixels(Field(window,"sheet")!)), "On-demand playback retained a second sheet");
            var actualLast = (BitmapSource)((Image)Field(window,"sprite")!).Source;
            Assert(Pixels(actualLast).SequenceEqual(Pixels(new CroppedBitmap(Read(paths[2]), new Int32Rect(0,0,width,height)))),
                "On-demand frame was not rendered correctly");
            actualLast.Changed += (_, _) => throw new OutOfMemoryException("test frame allocation");
            Call(window, "ShowFrame", 5);
            Assert((bool)Field(window, "paused")! && Field(window, "sheet") is null &&
                !((Stopwatch)Field(window, "elapsed")!).IsRunning && diagnostics.Count == 3 &&
                diagnostics.Last() == "pet-memory", "Failure writing a required frame did not stop allocations");
            Call(window, "SetPlayback", "resume", 0);
            Assert(!(bool)Field(window, "paused")! && (int)Field(window, "lastFrame")! == 0 &&
                Field(window, "sheet") is not null && Field(window, "preloaded") is null,
                "Could not resume on demand after a required frame failed");
            Console.WriteLine("PASS invalid cell skipped, rendering resumed, failed preload recovered with one buffer.");
        }
        finally { window.Close(); }
        var task = (Task)Call(T("PetPreviewSheets"), "Open", (object)paths)!; task.GetAwaiter().GetResult();
        var preview = task.GetType().GetProperty("Result")!.GetValue(task)!;
        try
        {
            var buffers = new HashSet<byte[]>();
            var renderer = Activator.CreateInstance(T("PetFrameRenderer"))!;
            foreach (int index in new[] { 0, 1, 2, 0, 1, 2, 0 })
            {
                object?[] parameters = { index, null };
                if (!(bool)Call(preview, "TryGet", parameters)!)
                {
                    WaitForPreload(preview); parameters[1] = null;
                    Assert((bool)Call(preview, "TryGet", parameters)!, "Preview failed to advance");
                }
                var atlas = parameters[1]!;
                buffers.Add(SheetPixels(atlas));
                var whole = (BitmapSource)Call(renderer, "ReadFrame", atlas, 0, 1, width * 2, height)!;
                Assert(Pixels(whole).SequenceEqual(Pixels(Read(paths[index]))), "Preview changed native sheet pixels");
                WaitForPreload(preview);
            }
            Assert(buffers.Count == 2, "Looping preview did not reuse its two pixel buffers");
        }
        finally { ((IDisposable)preview).Dispose(); }
        Assert(Field(preview, "current") is null && Field(preview, "next") is null, "Hidden preview retains decoded atlases");
        app.Shutdown();
        Console.WriteLine("PASS exact native/alpha pixels, six desktop frames in order, collected segmented AND built-in historical atlases, reused pinned sheet, bounded looping preview and disposal; process64=" + Environment.Is64BitProcess);
    }
}
