using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

static class Check
{
    const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static readonly Assembly Assembly = typeof(Sputnik.App).Assembly;
    static Type T(string name) => Assembly.GetType("Sputnik." + name)!;
    static object Screen(object window, string type) { var screens = window.GetType().GetField("screens", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!; return screens.GetType().GetMethod("Get", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.MakeGenericMethod(T(type)).Invoke(screens, null)!; }
    static object? Call(object target, string method, params object?[] args) => CallRaw(method is "EditFavorite" or "MoveFavorite" && target is not Type ? Screen(target, "FavoritesScreen") : target, method, args);
    static object? CallRaw(object target, string method, params object?[] args)
    {
        try { return (target as Type ?? target.GetType()).GetMethods(Flags).Single(m => m.Name == method && m.GetParameters().Length == args.Length).Invoke(target is Type ? null : target, args); }
        catch (TargetInvocationException ex) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException!).Throw(); throw; }
    }
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    static IEnumerable<TNode> Find<TNode>(DependencyObject root) where TNode : DependencyObject
    {
        if (root is TNode node) yield return node;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Find<TNode>(VisualTreeHelper.GetChild(root, i))) yield return child;
    }
    static TNode Named<TNode>(DependencyObject root, string name) where TNode : DependencyObject =>
        Find<TNode>(root).Single(node => AutomationProperties.GetName(node) == name);
    static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    static void Wait(Func<bool> ready)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!ready() && DateTime.UtcNow < deadline) { Pump(); Thread.Sleep(10); }
        Assert(ready(), "Operation timed out"); Pump();
    }
    static void Await(Task task) { Wait(() => task.IsCompleted); task.GetAwaiter().GetResult(); }
    static byte[] Pixels(FrameworkElement element)
    {
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth), (int)Math.Ceiling(element.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element); byte[] pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4]; bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0); return pixels;
    }
    static void Render(Window window, string path)
    {
        window.UpdateLayout(); Pump(); var element = (FrameworkElement)window.Content;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * 2), (int)Math.Ceiling(element.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(element); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(path); encoder.Save(output);
    }
    static IEnumerable<(GlyphRun Run, Point Origin, Rect Ink)> Glyphs(Drawing drawing, Matrix transform)
    {
        if (drawing is DrawingGroup group)
        {
            var next=group.Transform?.Value ?? Matrix.Identity; next.Append(transform);
            foreach (var child in group.Children)
                foreach (var glyph in Glyphs(child,next)) yield return glyph;
        }
        else if (drawing is GlyphRunDrawing { GlyphRun: { } run } glyph)
            yield return (run, transform.Transform(run.BaselineOrigin), new MatrixTransform(transform).TransformBounds(glyph.Bounds));
    }
    static (double Baseline, Rect Ink) TextPosition(RichTextBox editor, string text)
    {
        foreach (var visual in Find<Visual>(editor))
            if (VisualTreeHelper.GetDrawing(visual) is { } drawing)
                foreach (var glyph in Glyphs(drawing,Matrix.Identity))
                    if (glyph.Run.Characters is {Count:>0} && new string(glyph.Run.Characters.ToArray()).Contains(text))
                    {
                        var transform=visual.TransformToAncestor(editor);
                        return (transform.Transform(glyph.Origin).Y,transform.TransformBounds(glyph.Ink));
                    }
        throw new Exception("Rendered text not found: "+text);
    }
    sealed class IconServer : IDisposable
    {
        readonly TcpListener listener = new(IPAddress.Loopback, 0);
        readonly Task serving;
        readonly byte[] image;
        readonly bool svgOnly, dataIcon;
        const string Svg = "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 32 32'><defs><linearGradient id='g'><stop stop-color='#7c3aed'/><stop offset='1' stop-color='#facc15'/></linearGradient></defs><path fill='url(#g)' d='M2 2H30L16 30Z'/></svg>";
        public string Url { get; }
        public int Requests;
        public bool SawUserAgent;
        public IconServer(bool svgOnly = false, bool dataIcon = false)
        {
            this.svgOnly=svgOnly; this.dataIcon=dataIcon;
            byte[] pixels = Enumerable.Repeat(new byte[] { 230, 90, 35, 255 }, 192 * 192).SelectMany(p => p).ToArray();
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(192, 192, 96, 96, PixelFormats.Bgra32, null, pixels, 192 * 4)));
            using var output = new MemoryStream(); encoder.Save(output); image = output.ToArray();
            listener.Start(); Url = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;
            serving = Task.Run(async () =>
            {
                try { while (true) { var client = await listener.AcceptTcpClientAsync(); _ = Handle(client); } }
                catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { }
            });
        }
        async Task Handle(TcpClient client)
        {
            using (client)
            try
            {
                var stream = client.GetStream(); using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, true);
                string request = await reader.ReadLineAsync() ?? ""; string path = request.Split(' ').ElementAtOrDefault(1) ?? "";
                string? header; while (!string.IsNullOrEmpty(header = await reader.ReadLineAsync()))
                    if (header.StartsWith("User-Agent:", StringComparison.OrdinalIgnoreCase)) SawUserAgent = true;
                Interlocked.Increment(ref Requests);
                if (path.StartsWith("/slow")) await Task.Delay(2500);
                if (path.StartsWith("/delayed")) await Task.Delay(250);
                bool svg = svgOnly && path == "/vite.svg";
                bool icon = !svgOnly && (path == "/good.png" || path == "/favicon.ico");
                bool page = path.StartsWith("/page") || path.StartsWith("/slow") || path.StartsWith("/delayed");
                string html=svgOnly ? "<html><head><link rel='icon' type='image/svg+xml' href='"+(dataIcon ? "data:image/svg+xml,"+Uri.EscapeDataString(Svg) : "/vite.svg")+"'></head></html>"
                    : "<html><link rel='icon' sizes='192x192' href='/good.png'></html>";
                byte[] body = icon ? image : Encoding.UTF8.GetBytes(svg ? Svg : page ? html : "missing");
                byte[] headers = Encoding.ASCII.GetBytes("HTTP/1.1 " + (icon || svg || page ? "200 OK" : "404 Not Found") + "\r\nContent-Type: " + (icon ? "image/png" : svg ? "image/svg+xml" : "text/html") + "\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(headers, 0, headers.Length); await stream.WriteAsync(body, 0, body.Length);
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException) { }
        }
        public void Dispose() { listener.Stop(); serving.GetAwaiter().GetResult(); }
    }

    [STAThread]
    static void Main(string[] args)
    {
        string data = Path.GetFullPath(args[0]); Directory.CreateDirectory(data);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Sputnik;component/Components/Controls.xaml") });
        using var server = new IconServer();
        using var viteServer = new IconServer(svgOnly:true);
        using var dataServer = new IconServer(svgOnly:true,dataIcon:true);
        string store = Path.Combine(data, "workspace.json"), folder = Path.Combine(data, "site-icons");
        JsonObject State() => JsonNode.Parse(File.ReadAllText(store))!.AsObject();
        JsonArray Favorites() => State()["favorites"]!.AsArray();
        void Write(JsonObject state) => File.WriteAllText(store, state.ToJsonString());
        string Order() => string.Join(",", Favorites().Select(f => f!["id"]!.ToString()));
        var icons = Activator.CreateInstance(T("SiteIcons"), folder)!;
        Task<string?> Fetch(string target) => (Task<string?>)Call(icons, "Find", target)!;
        var request = Fetch(server.Url + "/page"); Await(request); Assert(request.Result is not null, "Icon download failed");
        string cached = Path.Combine(folder, request.Result!); int count = server.Requests;
        request = Fetch(server.Url + "/page"); Await(request); Assert(count == server.Requests, "Cache hit made network requests");
        File.WriteAllText(cached, "corrupt"); request = Fetch(server.Url + "/page"); Await(request);
        Assert(request.Result is not null && File.ReadAllBytes(cached).Length > 100, "Corrupt icon cache was not repaired");
        request = Fetch(server.Url + "/slow"); Await(request); Assert(request.Result is not null, "Slow HTML prevented root favicon fallback");
        Assert(server.SawUserAgent, "User-Agent missing");
        Console.WriteLine("PASS favicon download/cache, corrupt cache repair, slow-page fallback and User-Agent");
        request=Fetch(viteServer.Url+"/page"); Await(request); Assert(request.Result is not null,"Local Vite SVG favicon did not load");
        using (var source=File.OpenRead(Path.Combine(folder,request.Result!)))
        {
            var bitmap=BitmapFrame.Create(source,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
            Assert(bitmap.PixelWidth==192 && bitmap.PixelHeight==192,"SVG was not rasterized at icon resolution");
            byte[] pixels=new byte[192*192*4]; new FormatConvertedBitmap(bitmap,PixelFormats.Bgra32,null,0).CopyPixels(pixels,192*4,0);
            Assert(Enumerable.Range(0,192*192).Count(i=>pixels[i*4+3]>0)>1000,"SVG icon is blank");
        }
        request=Fetch(dataServer.Url+"/page"); Await(request); Assert(request.Result is not null,"Inline SVG data favicon did not load");
        Assert(Call(T("SiteSvgIcon"),"Decode",Encoding.UTF8.GetBytes("<!DOCTYPE svg [<!ENTITY test SYSTEM 'file:///C:/Windows/win.ini'>]><svg xmlns='http://www.w3.org/2000/svg'><text>&test;</text></svg>")) is null,"SVG DTD was accepted");
        Console.WriteLine("PASS local Vite-style SVG with gradients, PNG cache pixels, inline SVG data URI and disabled external entities");
        Assert((string)Call(typeof(Sputnik.MainWindow),"WebsiteAddress","localhost:5173")! == "http://localhost:5173","Scheme-less localhost uses HTTPS");
        Assert((string)Call(typeof(Sputnik.MainWindow),"WebsiteAddress","127.0.0.1:5173")! == "http://127.0.0.1:5173","Scheme-less loopback uses HTTPS");
        Assert((string)Call(typeof(Sputnik.MainWindow),"WebsiteAddress","example.com")! == "https://example.com","Public site lost HTTPS default");
        if (args.Length > 1 && args[1] == "--live-icons")
        {
            foreach (string target in args.Skip(2))
            {
                request=Fetch(target); Await(request);
                Console.WriteLine("LIVE "+target+": "+(request.Result is null ? "no icon" : request.Result));
            }
            app.Shutdown(); return;
        }

        Write(new JsonObject { ["favorites"] = new JsonArray(
            new JsonObject { ["id"]="a", ["kind"]="site", ["title"]="Сайт A", ["target"]=viteServer.Url+"/page", ["icon"]="globe", ["iconSource"]="site" },
            new JsonObject { ["id"]="b", ["kind"]="app", ["title"]="Программа B", ["target"]=Path.Combine(AppContext.BaseDirectory,"Check.exe"), ["icon"]="cpu", ["iconSource"]="library", ["custom"]="retain" },
            new JsonObject { ["id"]="c", ["kind"]="site", ["title"]="Сайт C", ["target"]=server.Url+"/page", ["icon"]="heart", ["iconSource"]="library" }) });
        var window = new Sputnik.MainWindow { Left=80, Top=80, Width=428, Height=370 };
        typeof(Sputnik.MainWindow).GetField("data",Flags)!.SetValue(window,data);
        try
        {
            window.Show(); Call(window,"OpenSection","favorites");
            Wait(() => Favorites()[0]!["siteIcon"] is not null);
            Assert(Find<Image>(window).Any(), "Downloaded site icon did not appear without reopening the list");
            Call(window,"EditFavorite",Favorites()[0]!.AsObject()); Pump();
            Assert(Find<Image>(Named<Border>(window,"Предпросмотр значка")).Any(), "Existing site icon missing in editor");
            Click(Named<Button>(window,"Сохранить")); Pump(); Assert(Find<Image>(window).Any(), "Saving an existing site discarded its icon");
            var cards = Find<Border>(window).Where(b=>AutomationProperties.GetName(b).StartsWith("Источник «")).ToArray();
            Render(window,Path.Combine(data,"favorites-compact.png"));
            Assert(cards.Length==3 && cards.All(b=>b.AllowDrop && b.ActualHeight<=44), "Favorite cards are not compact drop targets: "+string.Join(",",cards.Select(b=>b.ActualHeight.ToString())));
            Assert(Find<Button>(window).Count(b=>AutomationProperties.GetName(b).StartsWith("Удалить «"))==3, "Delete buttons missing from cards");
            Render(window,Path.Combine(data,"favorites-compact.png"));
            Call(window,"MoveFavorite","a","c",true); Assert(Order()=="b,c,a","Moving down failed");
            Call(window,"MoveFavorite","a","b",false); Assert(Order()=="a,b,c","Moving up failed");
            Call(window,"MoveFavorite","b","a",false); Assert(Order()=="b,a,c","Moving to first failed");
            Call(window,"MoveFavorite","b","b",true); Assert(Order()=="b,a,c","Dropping onto itself changed order");
            Assert(Favorites()[0]!["custom"]!.ToString()=="retain" && Favorites()[1]!["siteIcon"] is not null,"Reordering lost source data");
            Call(window,"OpenSection","favorites"); Pump(); Assert(Order()=="b,a,c","Order did not persist");
            var targetCard=Named<Border>(window,"Источник «Сайт C»");
            DragEventArgs DragEvent(RoutedEvent routedEvent)
            {
                var args=(DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs),Flags,null,
                    new object[] { new DataObject("Sputnik.FavoriteId","a"), DragDropKeyStates.LeftMouseButton, DragDropEffects.Move,
                        targetCard, new Point(10,targetCard.ActualHeight-2) },null)!;
                args.RoutedEvent=routedEvent; return args;
            }
            var over=DragEvent(DragDrop.DragOverEvent); targetCard.RaiseEvent(over);
            Assert(over.Effects==DragDropEffects.Move && targetCard.BorderThickness.Bottom==2,"Drag insertion marker missing");
            targetCard.RaiseEvent(DragEvent(DragDrop.DropEvent)); Assert(Order()=="b,c,a","Card drop did not reorder sources");
            Call(window,"MoveFavorite","a","c",false); Pump();
            Click(Named<Button>(window,"Удалить «Программа B»")); Assert(Order()=="a,c","Card deletion removed the wrong source");
            // A late network response must not restore deleted items or overwrite a manually chosen icon.
            var state=State(); var pending=new JsonObject { ["id"]="pending",["kind"]="site",["title"]="Pending",["target"]=server.Url+"/delayed",["iconSource"]="site" };
            state["favorites"]!.AsArray().Add(pending); Write(state);
            var update=(Task<bool>)Call(icons,"UpdateFavorite",data,"pending",server.Url+"/delayed",false)!;
            state=State(); state["favorites"]!.AsArray().RemoveAt(2); Write(state); Await(update);
            Assert(!update.Result && Order()=="a,c","Late icon download resurrected a deleted source");
            Console.WriteLine("PASS immediate favicon display/editor retention, compact cards, inline deletion, persisted reorder and stale download protection");
        }
        finally { window.Close(); }

        var manager=Activator.CreateInstance(T("StickyNotes"),data,new Action<Window>(w=>{w.Left=550;w.Top=80;}),new Action(()=>{}))!;
        Call(manager,"Create"); var note=app.Windows.Cast<Window>().Single(w=>w.GetType().Name=="StickyNoteWindow");
        try
        {
            var editor=Find<RichTextBox>(note).Single(); editor.Document.Blocks.Clear();
            var first=new Run("Выделенный текст "){FontWeight=FontWeights.Bold,FontSize=18}; var second=new Run("Обычный текст");
            editor.Document.Blocks.Add(new Paragraph()); var paragraph=(Paragraph)editor.Document.Blocks.FirstBlock;
            paragraph.Inlines.Add(first); paragraph.Inlines.Add(second); editor.Document.Blocks.Add(new Paragraph(new Run("Вторая строка заметки")));
            note.UpdateLayout(); Pump(); editor.ScrollToHome(); Pump();
            var paper=Find<FrameworkElement>(note).Single(e=>e.GetType().Name=="NoteRuling"); byte[] before=Pixels(paper);
            double baseline=TextPosition(editor,"Выделенный").Baseline;
            editor.Selection.Select(first.ContentStart,first.ContentEnd); Click(Named<Button>(note,"Размер шрифта")); Pump();
            var popup=Find<Popup>(note).Single(p=>p.IsOpen); var slider=Named<Slider>(popup.Child,"Размер шрифта"); slider.Value=25; Pump();
            Assert((double)editor.Selection.GetPropertyValue(TextElement.FontSizeProperty)==25 && second.FontSize==13,"Selection size affected unselected text");
            foreach(double size in new[]{11d,13d,18d,22d,28d})
            {
                slider.Value=size; Pump(); editor.ScrollToHome(); Pump();
                var position=TextPosition(editor,"Выделенный");
                Assert(Math.Abs(position.Baseline-baseline)<.25,"Selection baseline shifted at size "+size+": "+baseline+" -> "+position.Baseline);
                Assert(position.Ink.Top>=0,"Large selected text is clipped above its row");
            }
            editor.Undo(); Pump();
            Assert(editor.Selection.GetPropertyValue(TextElement.FontSizeProperty) is double undone && undone==22,
                "Font resizing adds an extra formatting step to Undo: "+editor.Selection.GetPropertyValue(TextElement.FontSizeProperty));
            editor.ScrollToHome(); Pump(); Assert(before.SequenceEqual(Pixels(paper)),"Selection size changed notebook ruling");
            popup.IsOpen=false; editor.Selection.Select(editor.Document.ContentStart,editor.Document.ContentStart);
            Click(Named<Button>(note,"Размер шрифта")); Pump(); popup=Find<Popup>(note).Single(p=>p.IsOpen); slider=Named<Slider>(popup.Child,"Размер шрифта"); slider.Value=22; Pump();
            Assert(editor.Document.FontSize==22 && first.FontSize==22 && second.FontSize==22,"Whole-note size did not resize explicit run sizes");
            Assert(first.FontWeight==FontWeights.Bold,"Font resizing removed bold formatting");
            foreach(double size in new[]{11d,13d,18d,22d,28d})
            {
                slider.Value=size; Pump(); editor.ScrollToHome(); Pump();
                var position=TextPosition(editor,"Выделенный");
                Assert(Math.Abs(position.Baseline-baseline)<.25,"Whole-note baseline shifted at size "+size+": "+baseline+" -> "+position.Baseline);
                Assert(position.Ink.Top>=0,"Large note text is clipped above its row");
            }
            slider.Value=22; Pump();
            editor.ScrollToHome(); Pump(); Assert(before.SequenceEqual(Pixels(paper)),"Whole-note size changed notebook ruling");
            Assert(paragraph.LineStackingStrategy==LineStackingStrategy.BlockLineHeight && paragraph.LineHeight==42,"Large text did not receive complete grid rows");
            using(var richText=new MemoryStream()) new TextRange(editor.Document.ContentStart,editor.Document.ContentEnd).Save(richText,DataFormats.Rtf);
            popup.IsOpen=false; Render(note,Path.Combine(data,"note-fixed-ruling.png")); note.Close();
            var saved=JsonNode.Parse(File.ReadAllText(Path.Combine(data,"notes.json")))!.AsArray().Last()!;
            Assert(saved["FontSize"]!.GetValue<double>()==22,"Note font size was not saved");
            string id=saved["Id"]!.ToString(); Call(manager,"OpenById",id); note=app.Windows.Cast<Window>().Single(w=>w.GetType().Name=="StickyNoteWindow");
            editor=Find<RichTextBox>(note).Single(); Assert(editor.Document.FontSize==22,"Note font size was not restored");
            Pump(); Assert(Math.Abs(TextPosition(editor,"Выделенный").Baseline-baseline)<.25,"Baseline changed after reopening");
            var restoredParagraph=(Paragraph)editor.Document.Blocks.FirstBlock;
            var inserted=restoredParagraph.ContentEnd.InsertParagraphBreak().Paragraph!; Pump();
            var code=new Paragraph(new Run("code_sample()")){FontFamily=new FontFamily("Consolas"),FontSize=13};
            editor.Document.Blocks.Add(code); Call(note,"ScaleBlocks"); Pump();
            Assert((bool)Call(T("StickyNoteContent"),"IsMono",code.FontFamily)!,"Grid normalization lost monospace detection");
            using(var codeRtf=new MemoryStream())
            {
                new TextRange(editor.Document.ContentStart,editor.Document.ContentEnd).Save(codeRtf,DataFormats.Rtf);
                Assert(Encoding.ASCII.GetString(codeRtf.ToArray()).Contains("Consolas"),"RTF export lost the actual code font");
            }
            var blocks=(Array)Call(T("StickyNoteContent"),"Read",editor.Document.Blocks)!;
            Assert(blocks.Cast<object>().Any(block=>(string)block.GetType().GetProperty("Kind")!.GetValue(block)! == "code"),"Grid normalization lost code block serialization");
            Click(Named<Button>(note,"Действия с заметкой")); Pump();
            var noteMenu=Find<Popup>(note).Single(p=>p.IsOpen);
            var ruled=Named<CheckBox>(noteMenu.Child,"Тетрадные линии");
            ruled.IsChecked=false; ruled.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Pump();
            Assert(restoredParagraph.FontFamily.Source is not null && double.IsNaN(restoredParagraph.LineHeight) && double.IsNaN(inserted.LineHeight),
                "Turning ruling off did not restore normal paragraph metrics after Enter");
            Assert(code.FontFamily.Source=="Consolas","Turning ruling off lost the original code font");
            ruled.IsChecked=true; ruled.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Pump();
            Assert(Math.Abs(TextPosition(editor,"Выделенный").Baseline-baseline)<.25,"Ruling toggle moved the text baseline");
            Console.WriteLine("PASS selected/whole-note font size 11/13/18/22/28, fixed glyph baselines, unclipped text, grid row spacing, bold/RTF retention, pixel-identical ruling and save/reopen; process64="+Environment.Is64BitProcess);
        }
        finally { note.Close(); app.Shutdown(); }
    }
}
