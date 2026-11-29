using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Sputnik;

internal sealed class NoteAlignmentGuide(Window owner) : IDisposable
{
    private HwndSource? source;
    private (int X, int Y, int Width, int Height)? placement;

    internal void Show(int x, int y, int width, int height)
    {
        if (placement == (x, y, width, height)) return;
        if (source is null)
        {
            const int popup = unchecked((int)0x80000000);
            const int noActivate = 0x08000000, toolWindow = 0x80, transparent = 0x20;
            var parameters = new HwndSourceParameters("Sputnik.NoteAlignmentGuide")
            {
                WindowStyle = popup, ExtendedWindowStyle = noActivate | toolWindow | transparent,
                ParentWindow = new WindowInteropHelper(owner).Handle, UsesPerPixelOpacity = true,
                PositionX = x, PositionY = y, Width = width, Height = height,
            };
            source = new HwndSource(parameters) { SizeToContent = SizeToContent.Manual };
            var brush = owner.TryFindResource("ThemeAccent") as Brush ?? SystemColors.HighlightBrush;
            source.RootVisual = new DashedLine(brush) { Opacity = .4, IsHitTestVisible = false };
        }
        const int noActivateFlag = 0x10, showWindow = 0x40;
        if (SetWindowPos(source.Handle, new IntPtr(-1), x, y, width, height, noActivateFlag | showWindow))
            placement = (x, y, width, height);
    }

    private sealed class DashedLine(Brush ink) : FrameworkElement
    {
        protected override void OnRender(DrawingContext drawing)
        {
            double w = RenderSize.Width, h = RenderSize.Height;
            if (w <= 0 || h <= 0) return;
            var pen = new Pen(ink, Math.Min(w, h))
            {
                DashStyle = new DashStyle([3, 3], 0),
                DashCap = PenLineCap.Flat,
            };
            if (w >= h) drawing.DrawLine(pen, new Point(0, h / 2), new Point(w, h / 2));
            else drawing.DrawLine(pen, new Point(w / 2, 0), new Point(w / 2, h));
        }
    }

    internal void Hide()
    {
        if (source is null || placement is null) return;
        ShowWindow(source.Handle, 0);
        placement = null;
    }

    public void Dispose()
    {
        source?.Dispose();
        source = null;
        placement = null;
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, int flags);
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);
}
