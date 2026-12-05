using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Renders the workspace sections to Guide/*.png: the pictures used by the "Инструкция" screen.
partial class Check
{
    static void GuideShots(Window window, Action<string> open)
    {
        var sizes = new (string Id, double W, double H)[]
        {
            ("chat", 420, 394), ("favorites", 428, 400), ("reminders", 376, 300), ("tools", 450, 450), ("model", 410, 438),
            ("theme", 378, 598), ("pets", 410, 558), ("motion", 400, 418), ("manage", 378, 438), ("sharing", 404, 378),
            ("calendar", 520, 510), ("focus", 450, 450), ("commands", 450, 450), ("modules", 450, 450),
        };
        System.IO.Directory.CreateDirectory("Guide");
        foreach (var (id, w, h) in sizes)
        {
            window.Width = w; window.Height = h;
            open(id);
            Layout(window);
            Pump();
            var bitmap = new RenderTargetBitmap((int)(window.ActualWidth * 1.25), (int)(window.ActualHeight * 1.25), 120, 120, PixelFormats.Pbgra32);
            bitmap.Render(window);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = System.IO.File.Create("Guide/" + id + ".png");
            encoder.Save(file);
        }
        {
            // Bulk import of birthdays: the list, previewed before saving.
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            var screens = typeof(Sputnik.MainWindow).GetField("screens", flags)!.GetValue(window)!;
            var toolsType = typeof(Sputnik.MainWindow).Assembly.GetType("Sputnik.ToolsScreen")!;
            var tools = screens.GetType().GetMethod("Get", flags)!.MakeGenericMethod(toolsType).Invoke(screens, null)!;
            window.Width = 450; window.Height = 450;
            open("dates");
            toolsType.GetMethod("ImportPersonalDates", flags)!.Invoke(tools, null);
            Layout(window);
            Find<System.Windows.Controls.TextBox>(window).First().Text = "Анна Петрова; 25.12.1990\nИван — 3 марта\nМама, 07.09\nСергей 14.02.1988\nбез даты";
            Layout(window); Pump();
            var shot = new RenderTargetBitmap((int)(window.ActualWidth * 1.25), (int)(window.ActualHeight * 1.25), 120, 120, PixelFormats.Pbgra32);
            shot.Render(window);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(shot));
            using var f = System.IO.File.Create("Guide/dates-import.png"); enc.Save(f);
        }
        foreach (var (mode, label) in new[] { (0, "github"), (1, "server"), (1, "server-key") })
        {
            window.Width = 450; window.Height = 450;
            open("sync"); Layout(window); Pump();
            var radios = Find<System.Windows.Controls.RadioButton>(window).ToArray();
            if (radios.Length > mode) { radios[mode].IsChecked = true; radios[mode].RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); }
            Layout(window); Pump();
            if (label == "server-key") { var keyRadio = Find<System.Windows.Controls.RadioButton>(window).First(r => (r.Content as string ?? "").StartsWith("SSH")); keyRadio.IsChecked = true; keyRadio.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Layout(window); Pump(); }
            Console.WriteLine("sync " + label + " height after fit: " + window.Height);
            var syncShot = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            syncShot.Render(window);
            var syncEnc = new PngBitmapEncoder(); syncEnc.Frames.Add(BitmapFrame.Create(syncShot));
            using (var syncFile = System.IO.File.Create("artifacts/workspace-check/sync-" + label + ".png")) syncEnc.Save(syncFile);
            if (label == "github") System.IO.File.Copy("artifacts/workspace-check/sync-github.png", "Guide/sync.png", true);
        }
        window.Width = 450; window.Height = 520;
        open("guide"); Layout(window); Pump();
        var scroll = Find<System.Windows.Controls.ScrollViewer>(window).First();
        foreach (var (name, offset) in new[] { ("top", 0d), ("mid", 900d), ("end", 1e6) })
        {
            scroll.ScrollToVerticalOffset(offset); Layout(window); Pump();
            var shot = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            shot.Render(window);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(shot));
            using var f = System.IO.File.Create("artifacts/workspace-check/guide-" + name + ".png"); enc.Save(f);
        }
        Console.WriteLine("Guide shots rendered: " + sizes.Length);
    }
}
