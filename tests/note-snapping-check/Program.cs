using System.Collections;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

sealed class TestApp : Sputnik.App { protected override void OnStartup(StartupEventArgs e) { } }
static class Program
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly Assembly Assembly = typeof(Sputnik.App).Assembly;
    static object? Call(object target, string name, params object?[] args) =>
        (target as Type ?? target.GetType()).GetMethod(name, Flags)!.Invoke(target is Type ? null : target, args);
    static void Assert(bool ok, string message) { if (!ok) throw new Exception(message); }
    static void Equal(Rect actual, Rect expected, string message) => Assert(actual == expected, $"{message}: {actual} != {expected}");
    static void Pump() => Application.Current.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    static IEnumerable<T> Find<T>(DependencyObject root) where T:DependencyObject
    {
        if(root is T value) yield return value;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var child in Find<T>(VisualTreeHelper.GetChild(root,i))) yield return child;
    }
    [STAThread]
    static void Main(string[] args)
    {
        var app = new TestApp { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Sputnik;component/Components/Controls.xaml") });
        var theme = Activator.CreateInstance(Assembly.GetType("Sputnik.PetTheme")!,"#C18D6B","#221B17","#352923");
        Call(Assembly.GetType("Sputnik.ThemePalette")!,"Fill",app.Resources,theme);
        string data = Path.GetFullPath(args.Length == 0 ? "artifacts/note-snapping-check" : args[0]);
        Directory.CreateDirectory(data);
        Assert(!File.Exists(Path.Combine(data,"notes.json")),"Use a fresh isolated test directory");
        var managerType = Assembly.GetType("Sputnik.StickyNotes")!;
        var manager = Activator.CreateInstance(managerType, data, new Action<Window>(w=>{w.Left=100;w.Top=100;}),new Action(()=>{}))!;
        var a = (string)Call(manager,"CreateText","Первая заметка")!;
        var b = (string)Call(manager,"CreateText","Вторая заметка")!;
        Window WindowFor(string id) => (Window)((IDictionary)managerType.GetField("windows",Flags)!.GetValue(manager)!)[id]!;
        var first = WindowFor(a); var second = WindowFor(b);
        try
        {
            using (var guide=(IDisposable)Activator.CreateInstance(Assembly.GetType("Sputnik.NoteAlignmentGuide")!,first)!)
            {
                foreach (var (width,height) in new[]{(8,64),(64,8)})
                {
                    Call(guide,"Show",-8000,-8000,width,height);
                    var src=(HwndSource)guide.GetType().GetField("source",Flags)!.GetValue(guide)!;
                    var line=(FrameworkElement)src.RootVisual; line.UpdateLayout();
                    var device=src.CompositionTarget.TransformToDevice;
                    var bmp=new System.Windows.Media.Imaging.RenderTargetBitmap(width,height,96*device.M11,96*device.M22,System.Windows.Media.PixelFormats.Pbgra32);
                    bmp.Render(line);
                    var pixels=new byte[width*height*4]; bmp.CopyPixels(pixels,width*4,0);
                    int[] centre=Enumerable.Range(0,64).Select(i=>(int)pixels[((width>height ? height/2*width+i : i*width+width/2)*4)+3]).ToArray();
                    Assert(centre.Max()>=220 && centre.Min()>=45 && centre.Min()<=60,$"Snap guide is not clearly visible: min={centre.Min()}, max={centre.Max()}, logical={line.ActualWidth}x{line.ActualHeight}, expected={width}x{height}");
                    Assert(centre.Count(alpha=>alpha>=220)>20 && centre.Count(alpha=>alpha>=220)<60,"Guide dashes were lost");
                    Assert(centre[0]>=220 && centre[63]>=220,"Guide end markers are missing");
                    Assert(pixels[3]==0 && pixels[((height-1)*width+width-1)*4+3]==0,"Guide background still fills the wide overlay");
                    int crossSize=Math.Min(width,height);
                    int painted=Enumerable.Range(0,crossSize).Count(i=>pixels[((width>height ? i*width+width/2 : height/2*width+i)*4)+3]>0);
                    Assert(painted<=Math.Ceiling(3*Math.Max(device.M11,device.M22))+1,"Guide highlight band is still too thick");
                    var preview=new System.Windows.Media.Imaging.RenderTargetBitmap(width*4,height*4,384*device.M11,384*device.M22,System.Windows.Media.PixelFormats.Pbgra32);
                    preview.Render(line);var png=new System.Windows.Media.Imaging.PngBitmapEncoder();png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(preview));
                    using(var image=File.Create(Path.Combine(data,width>height?"guide-horizontal.png":"guide-vertical.png"))) png.Save(image);
                }
            }
            first.Left=100;first.Top=100;second.Left=first.Left+first.Width+7;second.Top=first.Top+2;Pump();
            Rect stationary=Bounds(first), raw=Bounds(second);
            var dpi = PresentationSource.FromVisual(second)!.CompositionTarget.TransformToDevice;
            Rect wanted=new(stationary.Right+Math.Round(4*dpi.M11),stationary.Top,raw.Width,raw.Height);
            foreach (var other in new[] {
                new Rect(stationary.Left-raw.Width-Math.Round(4*dpi.M11),stationary.Top,raw.Width,raw.Height),
                new Rect(stationary.Left,stationary.Top-raw.Height-Math.Round(4*dpi.M22),raw.Width,raw.Height),
                new Rect(stationary.Left,stationary.Bottom+Math.Round(4*dpi.M22),raw.Width,raw.Height),
                new Rect(stationary.Left+(stationary.Width-raw.Width)/2,stationary.Bottom+30,raw.Width,raw.Height),
            })
            {
                var approach=other;approach.Offset(2,0);
                Equal(Propose(second,approach),other,"Neighbour alignment");
            }
            Equal(Propose(second,raw),wanted,"Native WM_MOVING hook not applied");
            var capture=new Rect(stationary.Right+Math.Round(14*dpi.M11),stationary.Top+Math.Round(10*dpi.M22),raw.Width,raw.Height);
            Equal(Propose(second,capture),wanted,"Wider magnetic capture did not engage");
var wa=SystemParameters.WorkArea;            var edgeRect=new Rect(Math.Round(wa.Left*dpi.M11)+2,Math.Round((wa.Top+wa.Height/2+150)*dpi.M22),raw.Width,raw.Height);            var edgeSnap=Propose(second,edgeRect);            Assert(Math.Abs(edgeSnap.X-(Math.Round(wa.Left*dpi.M11)+Math.Round(8*dpi.M11)))<=1.5,"Screen edge inset missing: "+edgeSnap.X);
            Equal(Bounds(first),stationary,"Neighbour moved");
            first.Hide();Pump();Equal(Propose(second,raw),raw,"Hidden note still attracts");
            first.Show();Pump();
            // Restoring or arranging positions must not itself trigger magnetism.
            second.Left=first.Left+first.Width+7;second.Top=first.Top+2;Pump();Equal(Bounds(second),raw,"Programmatic placement unexpectedly snapped");
            var aligned=Propose(second,raw);
            SetWindowPos(new WindowInteropHelper(second).Handle,IntPtr.Zero,(int)Math.Round(aligned.X),(int)Math.Round(aligned.Y),0,0,0x0015);
            Pump();Equal(Bounds(second),wanted,"Native snapped position not applied");
            Call(manager,"Flush");second.Close();Call(manager,"OpenById",b);second=WindowFor(b);Pump();
            Equal(Bounds(second),wanted,"Snapped position not restored");
            first.Left=100;first.Top=100;first.Width=312;first.Height=272;
            second.Left=first.Left+first.Width+20;second.Top=first.Top;Pump();
            var grip=Find<Thumb>(first).Single(t=>AutomationProperties.GetName(t)=="Изменить размер заметки");
            grip.RaiseEvent(new DragStartedEventArgs(0,0){RoutedEvent=Thumb.DragStartedEvent});
            grip.RaiseEvent(new DragDeltaEventArgs(10,0){RoutedEvent=Thumb.DragDeltaEvent});Pump();
            double heldRight=Bounds(second).Left-Math.Round(4*dpi.M11);
            Assert(Bounds(first).Right==heldRight,"Resize magnet did not capture neighbouring edge");
            grip.RaiseEvent(new DragDeltaEventArgs(-18,0){RoutedEvent=Thumb.DragDeltaEvent});Pump();
            Assert(Bounds(first).Right==heldRight,"Magnet did not hold beyond the capture radius");
            grip.RaiseEvent(new DragDeltaEventArgs(-26,0){RoutedEvent=Thumb.DragDeltaEvent});Pump();
            Assert(Bounds(first).Right==heldRight-Math.Round(26*dpi.M11),"Magnet did not release after a deliberate pull");
            grip.RaiseEvent(new DragCompletedEventArgs(0,0,false){RoutedEvent=Thumb.DragCompletedEvent});
            Console.WriteLine("PASS docking directions, wider capture, magnetic hold/release, clear guide markers, native move hook, hidden targets and restored position; process64="+Environment.Is64BitProcess);
        }
        finally { Call(manager,"CloseWindows"); }
    }
    static Rect Bounds(Window window) { GetWindowRect(new WindowInteropHelper(window).Handle,out var r);return new(r.Left,r.Top,r.Right-r.Left,r.Bottom-r.Top); }
    static Rect Propose(Window window,Rect rect)
    {
        var r=new NativeRect{Left=(int)rect.Left,Top=(int)rect.Top,Right=(int)rect.Right,Bottom=(int)rect.Bottom};
        IntPtr memory=Marshal.AllocHGlobal(Marshal.SizeOf<NativeRect>());
        try { Marshal.StructureToPtr(r,memory,false);SendMessage(new WindowInteropHelper(window).Handle,0x0216,IntPtr.Zero,memory);r=Marshal.PtrToStructure<NativeRect>(memory);return new(r.Left,r.Top,r.Right-r.Left,r.Bottom-r.Top); }
        finally { Marshal.FreeHGlobal(memory); }
    }
    [StructLayout(LayoutKind.Sequential)] struct NativeRect { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window,out NativeRect rect);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window,int message,IntPtr wParam,IntPtr lParam);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
}
