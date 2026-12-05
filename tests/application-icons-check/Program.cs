using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using IOPath = System.IO.Path;
using Microsoft.Win32;

static class Check
{
    const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static readonly Assembly Assembly = typeof(Sputnik.App).Assembly;
    static Type T(string name) => Assembly.GetType("Sputnik." + name)!;
    static object Screen(object window, string type) { var screens = window.GetType().GetField("screens", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!; return screens.GetType().GetMethod("Get", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.MakeGenericMethod(T(type)).Invoke(screens, null)!; }
    static object? Call(object target, string method, params object?[] args) => CallRaw(method == "EditFavorite" && target is not Type ? Screen(target, "FavoritesScreen") : target, method, args);
    static object? CallRaw(object target, string method, params object?[] args) =>
        (target as Type ?? target.GetType()).GetMethod(method, Flags)!.Invoke(target is Type ? null : target, args);
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    static IEnumerable<TNode> Find<TNode>(DependencyObject root) where TNode : DependencyObject
    {
        if (root is TNode node) yield return node;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Find<TNode>(VisualTreeHelper.GetChild(root, i))) yield return child;
    }
    static TNode Named<TNode>(DependencyObject root, string name) where TNode : DependencyObject =>
        Find<TNode>(root).Single(node => AutomationProperties.GetName(node) == name);
    static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    static void Layout(Window window) { window.UpdateLayout(); window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); window.UpdateLayout(); }
    static bool VisiblePixels(BitmapSource source)
    {
        var image = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        byte[] pixels = new byte[image.PixelWidth * image.PixelHeight * 4]; image.CopyPixels(pixels, image.PixelWidth * 4, 0);
        return Enumerable.Range(0, pixels.Length / 4).Count(i => pixels[i * 4 + 3] > 32) > 8;
    }
    static void Render(Window window, string path)
    {
        Layout(window); var root = (FrameworkElement)window.Content;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * 2), (int)Math.Ceiling(root.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(root); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path); png.Save(file);
    }
    // WScript.Shell goes through the ANSI code page, so on runners without a Cyrillic locale it loses
    // Unicode paths. IShellLinkW/IPersistFile are Unicode throughout.
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLinkObject { }
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder file, int max, IntPtr data, uint flags);
        void GetIDList(out IntPtr list);
        void SetIDList(IntPtr list);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder text, int max);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder directory, int max);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string directory);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder arguments, int max);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int show);
        void SetShowCmd(int show);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder path, int max, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr window, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
    [ComImport, Guid("0000010b-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPersistFileW
    {
        void GetClassID(out Guid id);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string file, uint mode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string file, [MarshalAs(UnmanagedType.Bool)] bool remember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string file);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string file);
    }
    static void CreateShortcut(string path, string executable, string arguments, string directory)
    {
        var link = (IShellLinkW)new ShellLinkObject();
        try
        {
            link.SetPath(executable);
            link.SetArguments(arguments);
            link.SetWorkingDirectory(directory);
            ((IPersistFileW)link).Save(path, true);
        }
        finally { Marshal.FinalReleaseComObject(link); }
    }
    static string WaitForMarker(string path)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            if (File.Exists(path))
            {
                try
                {
                    string text = File.ReadAllText(path);
                    if (text.IndexOf('\n') >= 0) return text;
                }
                catch (IOException) { }
            }
            Thread.Sleep(25);
        }
        throw new Exception("Shell did not open the target: " + path);
    }
    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "--launch-marker")
        {
            File.WriteAllText(args[1], args[2] + "\n" + Environment.CurrentDirectory);
            return;
        }
        string data = IOPath.GetFullPath(args[0]); Directory.CreateDirectory(data);
        string programFolder = IOPath.Combine(data, "Программы с пробелами"); Directory.CreateDirectory(programFolder);
        string program = IOPath.Combine(programFolder, "Тестовая программа.exe");
        File.Copy(IOPath.Combine(AppContext.BaseDirectory, "Check.exe"), program, true);
        var native = (BitmapSource)Call(T("FavoriteIcons"), "ReadApplicationIcon", program)!;
        Assert(native is not null && native.IsFrozen && VisiblePixels(native), "Executable icon was not extracted");
        Assert(Call(T("FavoriteIcons"), "ReadApplicationIcon", IOPath.Combine(data, "missing.exe")) is null, "Missing file accepted");
        string textFile = IOPath.Combine(data, "not-an-app.txt"); File.WriteAllText(textFile, "fixture");
        Assert(Call(T("FavoriteIcons"), "ReadApplicationIcon", textFile) is null, "Non-application accepted");
        string noIcon = IOPath.Combine(data, "no-icon.exe"); File.WriteAllText(noIcon, "No executable icon resource");
        Assert(Call(T("FavoriteIcons"), "ReadApplicationIcon", noIcon) is null, "Missing icon resource did not fall back");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Sputnik;component/Components/Controls.xaml") });
        string store = IOPath.Combine(data, "workspace.json"); File.WriteAllText(store, "{\"favorites\":[]}");
        var window = new Sputnik.MainWindow { Left = 100, Top = 100 };
        typeof(Sputnik.MainWindow).GetField("data", Flags)!.SetValue(window, data);
        var controlsType = T("DesktopControls");
        var favoriteType = controlsType.GetNestedType("Favorite", BindingFlags.NonPublic)!;
        object FromSettings(JsonObject favorite) => favoriteType.GetMethod("FromSettings", Flags)!.Invoke(null, new object[] { favorite })!;
        object? Icon(JsonObject favorite) => Call(controlsType, "ReadFavoriteIcon", FromSettings(favorite));
        JsonObject Saved() => JsonNode.Parse(File.ReadAllText(store))!["favorites"]![0]!.AsObject();
        try
        {
            window.Show(); Call(window, "OpenSection", "favorites"); Layout(window);
            Click(Named<Button>(window, "Добавить сайт, программу или файл")); Layout(window);
            Named<RadioButton>(window, "Файл или программа").IsChecked = true;
            Named<TextBox>(window, "Название").Text = "QA application";
            Named<TextBox>(window, "Адрес или путь").Text = program;
            var icons = Named<ComboBox>(window, "Значок"); icons.SelectedIndex = 0;
            var mono = Named<CheckBox>(window, "Монохромный"); mono.IsChecked = false; Layout(window);
            var preview = Named<Border>(window, "Предпросмотр значка");
            Assert(preview.Child is Image color && color.Source is BitmapSource colorImage && VisiblePixels(colorImage), "Color executable preview missing");
            mono.IsChecked = true; Layout(window);
            Assert(preview.Child is Rectangle { OpacityMask: ImageBrush { ImageSource: BitmapSource mask } } && VisiblePixels(mask), "Monochrome executable preview missing");
            Render(window, IOPath.Combine(data, "application-monochrome.png"));
            Click(Named<Button>(window, "Сохранить")); Layout(window);
            var saved = Saved();
            Assert(saved["iconSource"]!.ToString() == "app" && saved["monochrome"]!.GetValue<bool>(), "Application icon source or monochrome mode was not saved");
            Assert(Icon(saved) is Rectangle { OpacityMask: ImageBrush { ImageSource: BitmapSource listMask } } && VisiblePixels(listMask), "Saved/sphere icon missing");
            Assert(Find<Viewbox>(window).Any(v => v.Child is Rectangle { OpacityMask: ImageBrush }), "Favorite list lost monochrome icon");
            var host = new Window { Width = 230, Height = 230, Left = 500, Top = 500 };
            var controls = Activator.CreateInstance(controlsType, host, new Action<string>(_ => { }), new Action(() => { }))!;
            try
            {
                var favorites = Array.CreateInstance(favoriteType, 1); favorites.SetValue(FromSettings(saved), 0);
                Call(controls, "SetFavorites", favorites);
                var spheres = (Window[])controlsType.GetField("spheres", Flags)!.GetValue(controls)!;
                Assert(((Viewbox)((Button)spheres.Single().Content).Content).Child is Rectangle { OpacityMask: ImageBrush }, "Desktop sphere lost application icon");
            }
            finally { ((IDisposable)controls).Dispose(); host.Close(); }
            Call(window, "EditFavorite", saved); Layout(window);
            Assert(Named<ComboBox>(window, "Значок").SelectedIndex == 0 && Named<CheckBox>(window, "Монохромный").IsChecked == true,
                "Editor did not restore application icon mode");
            Assert(Named<Border>(window, "Предпросмотр значка").Child is Rectangle { OpacityMask: ImageBrush }, "Reopened preview missing");
            Named<CheckBox>(window, "Монохромный").IsChecked = false;
            Click(Named<Button>(window, "Сохранить")); Layout(window);
            Assert(Icon(Saved()) is Image { Source: BitmapSource savedColor } && VisiblePixels(savedColor), "Color mode did not survive save");
            Call(window, "EditFavorite", Saved()); Layout(window);
            Named<ComboBox>(window, "Значок").SelectedValue = "cpu";
            Click(Named<Button>(window, "Сохранить")); Layout(window);
            Assert(Saved()["iconSource"]!.ToString() == "library" && Icon(Saved()) is null, "Explicit library icon was overridden");
            Console.WriteLine("PASS native EXE icon, spaced Unicode path, mono/color preview, save/reopen, favorite list, desktop sphere, explicit library choice, missing-file fallback; process64=" + Environment.Is64BitProcess);

            // Local files retain the existing app schema so profiles and spheres remain compatible.
            string document = IOPath.Combine(programFolder, "Рабочий документ.docx");
            using (var output = File.Create(document))
            using (var archive = new System.IO.Compression.ZipArchive(output, System.IO.Compression.ZipArchiveMode.Create))
            {
                void Part(string name, string xml) { using var writer = new StreamWriter(archive.CreateEntry(name).Open()); writer.Write(xml); }
                Part("[Content_Types].xml", "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/></Types>");
                Part("_rels/.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>");
                Part("word/document.xml", "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p><w:r><w:t>Sputnik test document</w:t></w:r></w:p></w:body></w:document>");
            }
            var documentIcon = (BitmapSource?)Call(T("FavoriteIcons"), "ReadFileIcon", document);
            Assert(documentIcon is not null && documentIcon.IsFrozen && VisiblePixels(documentIcon), "Document shell icon missing");
            Call(window, "EditFavorite", Saved()); Layout(window);
            Named<TextBox>(window, "Название").Text = "Рабочий документ";
            Named<TextBox>(window, "Адрес или путь").Text = document;
            Named<ComboBox>(window, "Значок").SelectedIndex = 0;
            Click(Named<Button>(window, "Сохранить")); Layout(window);
            Assert(Saved()["target"]!.ToString() == document && Saved()["kind"]!.ToString() == "app", "Document was not saved");
            Call(window, "EditFavorite", Saved()); Layout(window);
            Assert(Named<RadioButton>(window, "Файл или программа").IsChecked == true && Named<TextBox>(window, "Адрес или путь").Text == document,
                "Document did not survive reopening");
            Named<CheckBox>(window, "Монохромный").IsChecked = true; Layout(window);
            Assert(Named<Border>(window, "Предпросмотр значка").Child is Rectangle { OpacityMask: ImageBrush }, "Document monochrome preview missing");
            Render(window, IOPath.Combine(data, "document-editor.png"));
            Click(Named<Button>(window, "Сохранить")); Layout(window);

            string executable = IOPath.Combine(AppContext.BaseDirectory, "Check.exe");
            string marker = IOPath.Combine(data, "shortcut-opened.txt");
            if (File.Exists(marker)) File.Delete(marker);
            string link = IOPath.Combine(programFolder, "Ярлык с аргументами.lnk");
            CreateShortcut(link, executable, "--launch-marker \"" + marker + "\" \"shortcut argument\"", programFolder);
            Assert(Call(T("FavoriteIcons"), "ReadFileIcon", link) is BitmapSource linkIcon && VisiblePixels(linkIcon), "Shortcut icon missing");
            Call(window, "EditFavorite", Saved()); Layout(window);
            Named<TextBox>(window, "Название").Text = "Ярлык с аргументами";
            Named<TextBox>(window, "Адрес или путь").Text = link;
            Click(Named<Button>(window, "Сохранить")); Layout(window);
            Assert(Saved()["target"]!.ToString() == link, "Shortcut was replaced by its executable");
            Click(Named<Button>(window, "Открыть «Ярлык с аргументами»"));
            Assert(WaitForMarker(marker) == "shortcut argument\n" + programFolder, "Shortcut arguments or working directory lost");

            // Register only a unique, temporary test extension to exercise ShellExecute without opening user apps.
            string suffix = Guid.NewGuid().ToString("N");
            string extension = ".sputnik-check-" + suffix, progId = "Sputnik.Check." + suffix;
            string file = IOPath.Combine(programFolder, "Файл произвольного типа" + extension);
            File.WriteAllText(file, "shell integration fixture");
            string fileMarker = IOPath.Combine(data, "file-opened-" + suffix + ".txt");
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey("Software\\Classes\\" + extension)) key!.SetValue("", progId);
                using (var key = Registry.CurrentUser.CreateSubKey("Software\\Classes\\" + progId + "\\shell\\open\\command"))
                    key!.SetValue("", "\"" + executable + "\" --launch-marker \"" + fileMarker + "\" \"%1\"");
                Call(window, "EditFavorite", Saved()); Layout(window);
                Named<TextBox>(window, "Название").Text = "Произвольный файл";
                Named<TextBox>(window, "Адрес или путь").Text = file;
                Click(Named<Button>(window, "Сохранить")); Layout(window);
                Click(Named<Button>(window, "Открыть «Произвольный файл»"));
                Assert(WaitForMarker(fileMarker).Split('\n')[0] == file, "File did not open through its Windows association");

                // The same target opens from a desktop sphere.
                File.Delete(fileMarker);
                var fileHost = new Window { Width = 230, Height = 230 };
                var fileControls = Activator.CreateInstance(controlsType, fileHost, new Action<string>(_ => { }), new Action(() => { }))!;
                try
                {
                    var items = Array.CreateInstance(favoriteType, 1); items.SetValue(FromSettings(Saved()), 0);
                    Call(fileControls, "SetFavorites", items);
                    var fileSpheres = (Window[])controlsType.GetField("spheres", Flags)!.GetValue(fileControls)!;
                    Click((Button)fileSpheres.Single().Content);
                    Assert(WaitForMarker(fileMarker).Split('\n')[0] == file, "Sphere did not open the associated file");
                }
                finally { ((IDisposable)fileControls).Dispose(); fileHost.Close(); }
            }
            finally
            {
                Registry.CurrentUser.DeleteSubKeyTree("Software\\Classes\\" + extension, false);
                Registry.CurrentUser.DeleteSubKeyTree("Software\\Classes\\" + progId, false);
            }
            File.Delete(file);
            Call(window, "EditFavorite", Saved()); Layout(window);
            Click(Named<Button>(window, "Сохранить")); Layout(window);
            Assert(Find<TextBlock>(window).Any(t => t.Text == "Выберите существующий файл, программу или ярлык."), "Missing file was accepted");
            Console.WriteLine("PASS DOCX save/reopen, shell file/shortcut icons, monochrome document preview, .lnk launch with arguments and working directory, arbitrary file association from list and sphere, missing-file validation");
        }
        finally { window.Close(); app.Shutdown(); }
    }
}
