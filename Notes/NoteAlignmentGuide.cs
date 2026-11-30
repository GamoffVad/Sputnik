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
            source.RootVisual = new DashedLine(brush) { IsHitTestVisible = false };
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
            double thickness = Math.Max(1, Math.Min(2, Math.Min(w, h) / 4));
            double band = Math.Min(3, Math.Min(w, h));
            Point start = w >= h ? new Point(0, h / 2) : new Point(w / 2, 0);
            Point end = w >= h ? new Point(w, h / 2) : new Point(w / 2, h);
            drawing.PushOpacity(.2);
            drawing.DrawLine(new Pen(ink, band), start, end);
            drawing.Pop();
            var pen = new Pen(ink, thickness)
            {
                DashStyle = new DashStyle([4, 2], 0),
                DashCap = PenLineCap.Flat,
            };
            drawing.PushOpacity(.9);
            drawing.DrawLine(pen, start, end);
            if (w >= h)
            {
                drawing.DrawRectangle(ink, null, new Rect(0, (h - band) / 2, thickness, band));
                drawing.DrawRectangle(ink, null, new Rect(Math.Max(0, w - thickness), (h - band) / 2, thickness, band));
            }
            else
            {
                drawing.DrawRectangle(ink, null, new Rect((w - band) / 2, 0, band, thickness));
                drawing.DrawRectangle(ink, null, new Rect((w - band) / 2, Math.Max(0, h - thickness), band, thickness));
            }
            drawing.Pop();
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
