using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Sputnik;

internal sealed partial class DesktopControls : IDisposable
{
    internal const double DefaultOrbSize = 52;
    internal const double DefaultSphereOffset = 10;
    internal const double MinimumSphereOffset = -400;
    internal const double MaximumSphereOffset = 80;
    private const double Gap = 10;
    private const double MinimumSphereGap = 5;

    private readonly Window pet;
    private readonly Action<string> open;
    private readonly Action exit;
    private Window[] spheres = [];
    private Favorite[] favorites = [];
    private int spherePage;
    private int spheresPerPage;
    private double orbSize = DefaultOrbSize;
    private double sphereSpread = 1;
    private double sphereOffset = DefaultSphereOffset;
    private bool straightRows;
    private readonly Dictionary<double, ControlTemplate> sphereTemplates = [];
    private readonly MouseHook mouseCallback;
    private IntPtr hook;
    private Window? menu;
    private Size contextSize = new(220, 420);
    private readonly Dictionary<string, Button> menuItems = [];
    internal bool HasContextMenu => menu is { IsVisible: true };
    private QuickChatWindow? quickChat;
    private TextBlock? menuTitle;
    private TextBlock? notesAction;
    private bool spheresVisible;
    private int visibilityRevision;
    private bool disposed;

    public DesktopControls(Window pet, Action<string> open, Action exit)
    {
        this.pet = pet;
        this.open = open;
        this.exit = exit;
        mouseCallback = MousePressed;
    }

    private Rect PetBounds()
    {
        var frame = new Rect(pet.Left, pet.Top, pet.Width, pet.Height);
        return pet is DesktopPetWindow sprite ? ScalePetBounds(frame, sprite.VisibleContent()) : frame;
    }

    private Rect SpherePetBounds()
    {
        Rect frame = new(pet.Left, pet.Top, pet.Width, pet.Height);
        return pet is DesktopPetWindow sprite ? ScalePetBounds(frame, sprite.VisibleBounds()) : frame;
    }

    internal Rect WorkArea(bool atCursor = false)
    {
        var handle = new WindowInteropHelper(pet).Handle;
        if (handle == IntPtr.Zero) return SystemParameters.WorkArea;
        IntPtr monitor;
        if (atCursor && GetCursorPos(out var cursor)) monitor = MonitorFromPoint(cursor, 2);
        else
        {
            var bounds = SpherePetBounds();
            var center = pet.PointToScreen(new Point(bounds.Left - pet.Left + bounds.Width / 2, bounds.Top - pet.Top + bounds.Height / 2));
            monitor = MonitorFromPoint(new NativePoint { X = (int)Math.Round(center.X), Y = (int)Math.Round(center.Y) }, 2);
        }
        if (!DesktopMonitor.TryWorkArea(monitor, out var work)) return SystemParameters.WorkArea;
        Point top = pet.PointFromScreen(new Point(work.Left, work.Top));
        Point bottom = pet.PointFromScreen(new Point(work.Right, work.Bottom));
        return new Rect(new Point(pet.Left + top.X, pet.Top + top.Y), new Size(bottom.X - top.X, bottom.Y - top.Y));
    }

    internal static Rect ClampPetFrame(Rect frame, Rect area) =>
        new(Compatibility.Clamp(frame.Left, area.Left, Math.Max(area.Left, area.Right - frame.Width)),
            Compatibility.Clamp(frame.Top, area.Top, Math.Max(area.Top, area.Bottom - frame.Height)), frame.Width, frame.Height);

    internal static Rect ScalePetBounds(Rect frame, Rect content) =>
        new(frame.Left + frame.Width * content.X, frame.Top + frame.Height * content.Y,
            frame.Width * content.Width, frame.Height * content.Height);

    private IntPtr MousePressed(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0 && message.ToInt32() is 0x201 or 0x204 or 0x207 or 0x20B)
        {
            var point = (NativePoint)Marshal.PtrToStructure(data, typeof(NativePoint))!;
            var chat = quickChat;
            pet.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (disposed) return;
                IntPtr hit = GetAncestor(WindowFromPoint(point), 2);
                if (chat is { IsPresented: true } && !IsHit(chat.VisibleSurface, hit)) chat.Dismiss();
                GetWindowThreadProcessId(hit, out uint owner);
                if (owner == Compatibility.ProcessId)
                {
                    if (!IsHit(pet, hit) && !IsHit(menu, hit) && !spheres.Any(window => IsHit(window, hit))) HideSpheres();
                    return;
                }
                CloseMenu();
                HideSpheres();
            });
        }
        return CallNextHookEx(hook, code, message, data);
    }

    private static bool IsHit(Window? window, IntPtr hit) =>
        hit != IntPtr.Zero && window is { IsVisible: true } && new WindowInteropHelper(window).Handle == hit;

    private void WatchOutside()
    {
        if (hook == IntPtr.Zero) hook = SetWindowsHookEx(14, mouseCallback, GetModuleHandle(null), 0);
    }

    private void StopWatchingWhenIdle()
    {
        if (menu is not null || spheresVisible || quickChat is not null || hook == IntPtr.Zero) return;
        UnhookWindowsHookEx(hook);
        hook = IntPtr.Zero;
    }

    private static void Animate(Window window, bool show, int delay, Action? done = null)
    {
        bool animate = SystemParameters.ClientAreaAnimation;
        var fade = new DoubleAnimation(show ? 1 : 0, TimeSpan.FromMilliseconds(animate ? (show ? 230 : 160) : 0))
        {
            BeginTime = TimeSpan.FromMilliseconds(animate ? delay : 0),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        var element = (FrameworkElement)window.Content;
        var scale = (ScaleTransform)element.RenderTransform;
        var zoom = (DoubleAnimation)fade.Clone();
        zoom.To = show ? 1 : .75;
        if (done is not null) fade.Completed += (_, _) => done();
        window.BeginAnimation(UIElement.OpacityProperty, fade);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, zoom);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, zoom);
    }

    private static Window FloatingWindow(FrameworkElement content, double width, double height, bool activate)
    {
        content.RenderTransformOrigin = new Point(.5, .5);
        content.RenderTransform = new ScaleTransform(activate ? 1 : .75, activate ? 1 : .75);
        var window = new Window
        {
            Title = activate ? "Меню питомца" : "Быстрое действие Спутника",
            Width = width, Height = height, ShowActivated = activate, Topmost = true, ShowInTaskbar = false,
            UseLayoutRounding = true, SnapsToDevicePixels = true,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = !activate, Background = Brushes.Transparent, Content = content,
        };
        if (activate && content is Border frame) RoundedWindow.Apply(window, frame);
        return window;
    }

    internal static Shape Glyph(string name)
    {
        string data = name switch
        {
            "chat" => "M21 11.5 A8.5 8.5 0 0 1 12.5 20 L4 21 L5.2 16 A8.5 8.5 0 1 1 21 11.5 M8 10 H17 M8 14 H14",
            "quick" => "M14 2L5 14H11L10 22L19 10H13Z",
            "note" => "M7 3 H18 Q21 3 21 6 V15 L15 21 H7 Q4 21 4 18 V6 Q4 3 7 3 M15 21 V17 Q15 15 17 15 H21 M8 8 H17 M8 12 H15",
            "link" => "M10 7 H7 A5 5 0 0 0 7 17 H10 M14 7 H17 A5 5 0 0 1 17 17 H14 M8 12 H16",
            "bell" => "M5 17 H19 L17 14 V9 A5 5 0 0 0 7 9 V14 Z M10 20 Q12 23 14 20",
            "pet" => "M15.5 7 A3.5 3.5 0 1 1 8.5 7 A3.5 3.5 0 1 1 15.5 7 M5 16 Q5 14 7 14 H17 Q19 14 19 16 Q19 21 12 21 Q5 21 5 16 Z",
            "play" => "M6 3 L20 12 6 21 Z",
            "palette" => "M5 18 L19 4 M11 4 H19 V12 M5 10 V18 H13",
            "tray" => "M3 14V20H21V14 M7 10L12 15 17 10 M12 3V15",
            "grid" => "M4 4H10V10H4Z M14 4H20V10H14Z M4 14H10V20H4Z M14 14H20V20H14Z",
            "close" => "M4 4 L20 20 M20 4 L4 20",
            "book" => "M4 5 Q4 3 6 3 H20 V18 H6 Q4 18 4 20 Q4 22 6 22 H20 M4 5 V20 M8 8 H16 M8 12 H14",
            _ => "M12 3 V5 M12 19 V21 M3 12 H5 M19 12 H21 M6 6 L8 8 M16 16 L18 18 M6 18 L8 16 M16 8 L18 6 M17 12 A5 5 0 1 1 7 12 A5 5 0 1 1 17 12",
        };
        var icon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(data), StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round, Stretch = Stretch.Uniform, Width = 20, Height = 20,
        };
        icon.UseTheme(Shape.StrokeProperty, "Link");
        return icon;
    }

    private static void SetInteractive(Window window, bool enabled)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        const int transparent = 0x20;
        int style = GetWindowLong(handle, -20);
        SetWindowLong(handle, -20, enabled ? style & ~transparent : style | transparent);
    }

    public void Dispose()
    {
        disposed = true;
        quickChat = null;
        spheresVisible = false;
        visibilityRevision++;
        CloseMenu();
        foreach (var sphere in spheres) sphere.Close();
        StopWatchingWhenIdle();
    }

    private delegate IntPtr MouseHook(int code, IntPtr message, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookEx(int id, MouseHook callback, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr handle);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr handle, int code, IntPtr message, IntPtr data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? module);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr handle, uint flags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr handle, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(IntPtr handle, int index, int value);
}
