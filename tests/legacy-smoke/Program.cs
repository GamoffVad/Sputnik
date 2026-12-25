using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
#if NET40
using Sputnik;
sealed class PreviewApp : App
{
    protected override void OnStartup(StartupEventArgs e) { }
    protected override void OnExit(ExitEventArgs e) { }
}
#endif
class Check
{
    static IEnumerable<T> Find<T>(DependencyObject root) where T:DependencyObject
    {
        if(root is T match) yield return match;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var child in Find<T>(VisualTreeHelper.GetChild(root,i))) yield return child;
    }
    [STAThread] static int Main(string[] args)
    {
        try
        {
#if NET40
            if (args.Length >= 2 && args[0] == "--spheres")
            {
                var testApp = new PreviewApp { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                testApp.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Sputnik;component/Components/Controls.xaml") });
                ThemePalette.Apply(null);
                ThemePalette.ApplyFont(null);
                var output = Directory.CreateDirectory(Path.GetFullPath(args[1])).FullName;
                var data = Directory.CreateDirectory(Path.Combine(output, "fixtures-" + Guid.NewGuid().ToString("N"))).FullName;
                Checks.CheckSpheres(output, data, args.Length > 2 ? args[2] : "klyaksa");
                testApp.Shutdown();
                return 0;
            }
            if (args.Length != 0) Functional.Run(args);
#endif
            Smoke();
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }

    static void Smoke()
    {
#if NET40
        var app=new PreviewApp { ShutdownMode=ShutdownMode.OnExplicitShutdown };
#else
        var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
#endif
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source=new Uri("pack://application:,,,/Sputnik;component/Components/Controls.xaml") });
        var data=Path.GetFullPath("artifacts/legacy-smoke/data-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(data); File.WriteAllText(Path.Combine(data,"workspace.json"),"{}");
        var window=new Sputnik.MainWindow { Left=-20000,Top=-20000, ShowActivated=false, ShowInTaskbar=false };
        var flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        typeof(Sputnik.MainWindow).GetField("data",flags).SetValue(window,data);
#if NET40
        var pet=new DesktopPetWindow(_=>{},()=>{});
        ((DispatcherTimer)typeof(DesktopPetWindow).GetField("timer",flags).GetValue(pet)).Stop();
        typeof(DesktopPetWindow).GetMethod("SelectFromStore",flags).Invoke(pet,new object[]{"klyaksa",new System.Text.Json.Nodes.JsonObject()});
        typeof(App).GetField("pet",flags).SetValue(app,pet);
        ThemePalette.Apply(null);
        ThemePalette.ApplyFont(null);
        Checks.CheckNotes(data, data);
#endif
        try
        {
            window.Show();
            typeof(Sputnik.MainWindow).GetMethod("OpenSection",flags).Invoke(window,new object[]{"theme"});
            window.UpdateLayout(); window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(()=>{}));
            var mode=Find<ComboBox>(window).Single(c=>AutomationProperties.GetName(c)=="Цвет новых заметок");
            mode.SelectedIndex=1;
            if(window.ResizeMode != ResizeMode.NoResize || !Find<Thumb>(window).Any(t=>AutomationProperties.GetName(t)=="Изменить размер окна")) throw new Exception("Unexpected resize controls");
            if(((HwndSource)PresentationSource.FromVisual(window)).CompositionTarget.RenderMode!=RenderMode.SoftwareOnly) throw new Exception("Wrong rendering mode");
            var save=Find<Button>(window).SingleOrDefault(b=>AutomationProperties.GetName(b)=="Сохранить");
            if(save!=null) save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if((save!=null && window.IsVisible) || !File.ReadAllText(Path.Combine(data,"workspace.json")).Contains("\"noteColorMode\":\"auto\"")) throw new Exception("Legacy settings save failed");
            string Framework(Assembly assembly) => ((System.Runtime.Versioning.TargetFrameworkAttribute)
                Attribute.GetCustomAttribute(assembly,typeof(System.Runtime.Versioning.TargetFrameworkAttribute))).FrameworkName;
            var target=Framework(typeof(Sputnik.MainWindow).Assembly);
            if (target!=Framework(typeof(Check).Assembly)) throw new Exception("Test and application targets differ");
            Console.WriteLine($"PASS: {target} WPF initialization, resize grip, auto-color selector and persistence on current Windows; process64={Environment.Is64BitProcess}");
#if NET40
            var gate=(PetInteraction)typeof(DesktopPetWindow).GetField("interaction",flags).GetValue(pet);
            if(!gate.Waiting || !SessionActivity.Read().HasValue) throw new Exception("No static pose or input clock");
            gate.Wait(1000,900,false);
            typeof(DesktopPetWindow).GetMethod("ObserveActivity",flags).Invoke(pet,new object[]{1100u,1080u});
            if(gate.Waiting) throw new Exception("No legacy reaction");
            typeof(DesktopPetWindow).GetMethod("AdvanceMotion",flags).Invoke(pet,null);
            if(!gate.Waiting) throw new Exception("Legacy reaction did not stop");
            window.Width=300;
            window.Height=320;
            var sections=new[]{"motion","pets","theme","model","sync","favorites","chat","reminders","tools","dates",
                "calendar","notifications","commands","focus","profiles","modules","note-list","sharing","manage","guide"};
            foreach(string section in sections)
            {
                window.OpenSection(section);
                window.UpdateLayout();
                window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
                if(section=="motion" && !Find<CheckBox>(window).Any(c=>AutomationProperties.GetName(c)=="Взаимодействие" && c.IsChecked==true))
                    throw new Exception("Missing default interaction switch");
                foreach(var button in Find<Button>(window).Where(b=>b.IsVisible && b.ActualWidth>0))
                {
                    var box=button.TransformToAncestor(window).TransformBounds(new Rect(button.RenderSize));
                    if(box.Left < -1 || box.Right > window.ActualWidth+1) throw new Exception("Clipped control on "+section);
                }
            }
            var folders=new ServerFolderDialog(window,new SftpSettings("127.0.0.1",22,"test","","/",""),"/");
            folders.Close();
            Console.WriteLine("PASS .NET 4 single-motion playback, compact layout for "+sections.Length+" sections and folder dialog initialization");
#endif
        }
        finally
        {
            window.Close();
#if NET40
            pet.Close();
#endif
            app.Shutdown();
        }
    }
}
