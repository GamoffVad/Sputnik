using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Sputnik;

sealed class PreviewApp : App
{
    protected override void OnStartup(StartupEventArgs e) { }
    protected override void OnExit(ExitEventArgs e) { }
}

static partial class Checks
{
    static void CheckPlayback(DesktopPetWindow pet)
    {
        Check(SessionActivity.Read().HasValue,"Windows input timestamp unavailable");
        var gate=Field<PetInteraction>(pet,"interaction");
        var clock=Field<Stopwatch>(pet,"elapsed");
        var sprite=Field<Image>(pet,"sprite");
        var pose=sprite.Source;
        Check(pose is not null && gate.Waiting && !clock.IsRunning,"A newly selected pet must be still");
        gate.Wait(1000,900,false);
        void Input(uint now, uint tick) => Call(pet,"ObserveActivity",now,tick);
        Input(1020,900);
        Check(!clock.IsRunning,"Existing input triggered a reaction");
        Input(1100,1050);
        Check(clock.IsRunning && !gate.Waiting,"A new input must play one clip");
        Call(pet,"AdvanceMotion");
        Check(gate.Waiting && !clock.IsRunning && sprite.Source==pose,"The pet did not return to the original pose");
        gate.Wait(5000,4500,true);
        Input(14999,14990);
        Input(15050,14999);
        Check(gate.Waiting && !clock.IsRunning,"A queued event started a second reaction");
        Input(15120,15060);
        Check(clock.IsRunning && !gate.Waiting,"A new input after ten seconds should start a reaction");
        Call(pet,"AdvanceMotion");
        pet.SetPlayback("pause",0);
        gate.Wait(16000,15900,false);
        Input(17000,16900);
        Check(!clock.IsRunning && gate.Waiting,"Pause must also stop reactions");
        pet.SetPlayback("resume",0);
        Check(!clock.IsRunning && gate.Waiting,"Resume must not trigger a reaction");
        pet.SetPlayback("clip",0);
        Check(clock.IsRunning && !gate.Waiting,"Manual preview must play immediately");
        Call(pet,"AdvanceMotion");
        Check(sprite.Source==pose && !clock.IsRunning,"Preview must finish on the original pose");
        typeof(DesktopPetWindow).GetField("interactionEnabled",Flags)!.SetValue(pet,false);
        Call(pet,"ApplyMotionSettings",new JsonObject(),true);
        Call(pet,"AdvanceMotion");
        Check(clock.IsRunning && !gate.Waiting,"Continuous mode did not resume");
        typeof(DesktopPetWindow).GetField("interactionEnabled",Flags)!.SetValue(pet,true);
        Call(pet,"ApplyMotionSettings",new JsonObject(),true);
        Check(!clock.IsRunning && gate.Waiting,"Enabling interaction must restore the resting pose");
        Console.WriteLine($"PASS {pet.MotionSettings().Pet} WPF playback, resting pose, single reaction, ten-second cooldown, pause, preview, continuous mode");
    }

    static void CheckInteractionSetting(PreviewApp app,MainWindow panel,DesktopPetWindow pet,string data)
    {
        CheckBox Switch() => Find<CheckBox>(panel).Single(b=>AutomationProperties.GetName(b)=="Взаимодействие");
        var saved=Path.Combine(data,"workspace.json");
        var initial=File.ReadAllText(saved);
        foreach (bool value in new[]{ false, true })
        {
            panel.OpenSection("motion");
            Layout(panel);
            var toggle=Switch();
            // The test panel writes to its fixture. Detach the desktop so RefreshPet
            // cannot reload the real workspace or change a user's active pet.
            typeof(App).GetField("pet",Flags)!.SetValue(app,null);
            try
            {
                toggle.IsChecked=value;
                toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            }
            finally { typeof(App).GetField("pet",Flags)!.SetValue(app,pet); }
            var workspace=JsonNode.Parse(File.ReadAllText(saved))!.AsObject();
            Check(workspace["interaction"]!.GetValue<bool>()==value && workspace["favorites"]!.AsArray().Count==2,
                "The setting did not persist independently of favorites");
            var exported=new DataTransfer(data).Create("settings");
            Check(exported["data"]!["workspace"]!["interaction"]!.GetValue<bool>()==value,"Missing interaction in settings export");
            panel.OpenSection("motion"); Layout(panel);
            Check(Switch().IsChecked==value,"Reopened settings differ from saved settings");
        }
        File.WriteAllText(saved,initial);
        Console.WriteLine("PASS interaction switch off/on, reopen, settings export, preservation of existing data");
    }

    static void WaitForPreview(Window window)
    {
        var timeout=Stopwatch.StartNew();
        do
        {
            Layout(window);
            if (Find<Image>(window).Any(i=>AutomationProperties.GetName(i)=="Предпросмотр выбранного питомца" && i.Source is not null)) return;
            Thread.Sleep(10);
        } while (timeout.ElapsedMilliseconds < 5000);
        throw new TimeoutException("Pet preview failed to load");
    }

    static void CheckContrast()
    {
        int samples=0;
        var resources=new ResourceDictionary();
        Color Brush(string role) => ((SolidColorBrush)resources["Theme"+role]).Color;
        foreach (var surface in new[]{"#191B20", "#FFFFFF", "#F5F6F9", "#777777", "#1C3A4B","#200D36"})
        foreach (var accent in new[]{"#76C9FF", "#FDFBDB", "#333333","#FF8075", "#1171A0"})
        {
            ThemePalette.Fill(resources,new PetTheme(accent,surface,surface));
            foreach(var text in new[]{"Ink","Muted","Link"})
            foreach(var background in new[]{"Surface","Field","Raised"})
                Check(ThemePalette.Contrast(Brush(text),Brush(background))>=4.5,
                    $"Contrast {text}/{background} on {surface}, {accent}");
            Check(ThemePalette.Contrast(Brush("AccentInk"),Brush("Accent"))>=4.5,"Primary action contrast");
            samples++;
        }
        Console.WriteLine($"PASS text contrast in {samples} light, dark and low-contrast palettes");
    }

    static void Inspect(PreviewApp app, MainWindow panel, DesktopPetWindow pet, string output, bool light)
    {
        string prefix=Path.Combine(output,light?"light-":"dark-");
        ThemePalette.Apply(light ? new PetTheme("#1765AE","#F5F6F9","#FFFFFF") : null);
        var sections=new (string Id,int W,int H)[]{
            ("motion",384,422),("pets",388,464),("theme",378,440),("model",382,376),("sync",424,374),
            ("favorites",428,370),("chat",360,350),("reminders",376,242),("tools",392,368),
            ("dates",384,308),("calendar",384,308),("notifications",392,404),("commands",384,308),
            ("focus",392,352),("profiles",392,352),("modules",384,308),("note-list",392,352),
            ("sharing",404,362),("manage",364,326),("guide",408,438)
        };
        foreach (var (id,w,h) in sections)
        {
            panel.Width=w; panel.Height=h;
            panel.OpenSection(id);
            if (id=="pets") WaitForPreview(panel);
            Capture(panel,prefix+id);
            if (id=="motion")
            {
                var toggle = Find<CheckBox>(panel).Single(b=>AutomationProperties.GetName(b)=="Взаимодействие");
                Check(toggle.IsChecked==true,"Interaction must default to on");
            }
            panel.Width=300;
            panel.Height=320;
            Capture(panel,prefix+id+"-small");
            if (id=="notifications" || id=="motion" || id=="tools")
            {
                var scroll=Find<ScrollViewer>(panel).First(s=>s.ScrollableHeight>0);
                scroll.ScrollToEnd();
                Capture(panel,prefix+id+"-bottom");
            }
        }
        var forms=new (string Id,string Parent,string Action)[]{
            ("new-reminder","reminders","Добавить напоминание"),("new-link","favorites","Добавить сайт, программу или файл"),
            ("new-date","dates","Добавить дату"),("date-list","dates","Загрузить списком"),
            ("channel","sharing","Добавить канал"),("keys","manage","Горячие клавиши"),
            ("data","manage","Импорт и экспорт")
        };
        foreach (var (id,parent,action) in forms)
        {
            panel.Width=380; panel.Height=388;
            panel.OpenSection(parent);
            Layout(panel);
            var trigger=Find<Button>(panel).First(b=>AutomationProperties.GetName(b)==action || Equals(b.Content,action));
            trigger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Capture(panel,prefix+id);
            panel.Width=300;panel.Height=320;
            Capture(panel,prefix+id+"-small");
        }
        using var controls=new DesktopControls(pet,_=>{},()=>{});
        var menu=(Window)Call(controls,"CreateMenu","Песчаный Дозорный",NoteMode.Visible)!;
        Outside(menu);menu.Show();Capture(menu,prefix+"menu");menu.Close();
        var note=new StickyNoteWindow(
            [new("text",[new("run","Подготовить встречу",true)]), new("text",[new("run","Обновить макет и проверить даты.")])],
            ()=>{}, _=>{}, ()=>{},null, _=>{},false,_=>{},()=>[],()=>{},()=>{},created:new DateTime(2026,12,24,10,20,0));
        Outside(note); note.Show(); Capture(note,prefix+"note");
        note.Width=note.MinWidth; Capture(note,prefix+"note-small"); note.Close();
        var notice=new NotificationWindow("Напоминание","Созвон по проекту","Встреча с командой",_=>{},()=>{},dueTime:DateTime.Now);
        Outside(notice); notice.Show(); Layout(notice);
        Capture(notice,prefix+"notice");notice.Close();
        var quick=new QuickChatWindow(Outside,()=>{},_=>Task.FromResult("Ответ"));
        Call(quick,"ShowAnswer","Через полчаса встреча. Подготовьте вопросы и откройте заметки.");
        Capture(quick,prefix+"quick");quick.Close();
        var folder=new ServerFolderDialog(panel,new SftpSettings("127.0.0.1",22,"test","","/",""),"/");
        // Host only the visual tree. The dialog's Loaded handler would contact a real server.
        Call(folder,"Display","/home/demo",new[]{"Документы","Проекты","Спутник","Рабочая папка с длинным именем для проверки границ"});
        var folderContent=(FrameworkElement)folder.Content;
        folder.Content=null;
        var host=new Window { Width=folder.Width,Height=folder.Height,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
            Content=folderContent,FontFamily=folder.FontFamily,Foreground=folder.Foreground,Background=folder.Background };
        Outside(host);host.Show();
        Capture(host,prefix+"folders");
        host.Width=folder.MinWidth;host.Height=folder.MinHeight;
        Capture(host,prefix+"folders-small");
        host.Close();folder.Close();
        Console.WriteLine($"PASS {sections.Length} sections, {forms.Length} editors at standard and compact widths, menu, notes, alert, quick chat and folder picker ({(light?"light":"dark")})");
    }

    [STAThread] static int Main(string[] args)
    {
        try
        {
            var output=Path.GetFullPath(args[0]);
            string arch=Environment.Is64BitProcess?"x64":"x86";
            if (args.Length>1) Check(args[1]==arch,"Unexpected runtime architecture");
            Console.WriteLine($"Runtime {arch} {Environment.Version} with Sputnik {AppVersion.Current}");
            var data=Directory.CreateDirectory(Path.Combine(output,"fixtures-"+Guid.NewGuid().ToString("N"))).FullName;
            var app=new PreviewApp { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source=new Uri("pack://application:,,,/Sputnik;component/Components/Controls.xaml") });
            ThemePalette.Apply(null);
            ThemePalette.ApplyFont(null);
            CheckContrast();
            if (args.Length > 2 && args[2] == "--spheres")
            {
                CheckSpheres(output, data, args.Length > 3 ? args[3] : "klyaksa");
                app.Shutdown();
                return 0;
            }
            CheckNotes(output, data);
            if (args.Skip(2).Contains("--tables"))
            {
                app.Shutdown();
                return 0;
            }
            File.WriteAllText(Path.Combine(data,"workspace.json"),"""
                {"favorites":[{"id":"a","kind":"site","title":"Документация проекта","target":"https://example.com","icon":"globe"},
                    {"id":"b","kind":"app","title":"Калькулятор","target":"C:\\Windows\\System32\\calc.exe","icon":"cpu"}],
                 "messages":[{"role":"user","content":"Что у меня сегодня по плану?"},{"role":"assistant","content":"В 15:00 встреча. Перед ней нужно проверить макет и подготовить вопросы."}]}
                """);
            var pet=new DesktopPetWindow(_=>{},()=>{});
            Field<DispatcherTimer>(pet,"timer").Stop();
            Call(pet,"SelectFromStore","klyaksa",new JsonObject());
            CheckPlayback(pet);
            typeof(App).GetField("pet",Flags)!.SetValue(app,pet);
            var panel=new MainWindow();
            typeof(MainWindow).GetField("data",Flags)!.SetValue(panel,data);
            typeof(App).GetField("workspace",Flags)!.SetValue(app,panel);
            Outside(panel);panel.Show();
            try
            {
                Inspect(app,panel,pet,output,false);
                Inspect(app,panel,pet,output,true);
                CheckInteractionSetting(app,panel,pet,data);
                foreach(string id in args.Skip(2))
                {
                    Call(pet,"SelectFromStore",id,new JsonObject());
                    Check(pet.MotionSettings().Pet==id,"Unexpected fallback for "+id);
                    CheckPlayback(pet);
                    var manifest=JsonNode.Parse(File.ReadAllText(Path.Combine(App.DataDirectory,"pets",id,"pet.json")))!;
                    var theme=manifest["theme"]!;
                    ThemePalette.Apply(new PetTheme(theme["accent"]!.ToString(),theme["surface"]!.ToString(),theme["background"]!.ToString()));
                    panel.Width=384;panel.Height=422;panel.OpenSection("motion");Capture(panel,Path.Combine(output,id+"-motion"));
                }
            }
            finally { panel.Close();pet.Close();app.Shutdown(); }
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e);return 1; }
    }
}
