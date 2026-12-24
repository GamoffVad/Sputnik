using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls.Primitives;
using Bounds = Sputnik.DesktopMonitor.Bounds;

namespace Sputnik;

internal static class NoteSnapping
{
    internal const double CaptureDistance = 12, ReleaseDistance = 20;
    // A note docked to a screen edge keeps this small gap from it.
    internal const double ScreenInset = 8;
    private enum SpanMode { BothCards, Overlap, WorkArea }
    private readonly record struct Guide(int Position, int Start, int End, SpanMode Span = SpanMode.BothCards);
    private readonly record struct Snap(int Shift, Guide Guide);

    public static void Attach(Window note, IEnumerable<Window> notes, Thumb? grip = null)
    {
        note.SourceInitialized += (_, _) =>
        {
            var source = (HwndSource)PresentationSource.FromVisual(note);
            bool mouseDrag = false, resizing = false;
            Bounds resizeStart = default;
            CursorPoint grabOffset = default;
            int lastX = 0, lastY = 0, directionX = 0, directionY = 0;
            Guide? lockedX = null, lockedY = null;
            var vertical = new NoteAlignmentGuide(note);
            var horizontal = new NoteAlignmentGuide(note);
            void EndDrag()
            {
                mouseDrag = resizing = false;
                lockedX = lockedY = null;
                vertical.Dispose();
                horizontal.Dispose();
            }
            source.Disposed += (_, _) => EndDrag();
            note.IsVisibleChanged += (_, _) => { if (!note.IsVisible) EndDrag(); };
            source.AddHook(OnMove);
            if (grip is not null)
            {
                grip.DragStarted += (_, _) =>
                {
                    resizing = GetWindowRect(source.Handle, out resizeStart);
                    lastX = resizeStart.Right;
                    lastY = resizeStart.Bottom;
                    directionX = directionY = 0;
                };
                grip.DragDelta += (_, e) =>
                {
                    if (!resizing || !GetWindowRect(source.Handle, out var bounds)) return;
                    var scale = source.CompositionTarget.TransformToDevice;
                    // Thumb reports the pointer offset relative to the current grip, even while snapped.
                    bounds.Right += (int)Math.Round(e.HorizontalChange * scale.M11);
                    bounds.Bottom += (int)Math.Round(e.VerticalChange * scale.M22);
                    TrackDirection(bounds.Right, bounds.Bottom);
                    var minRight = bounds.Left + (int)Math.Ceiling(note.MinWidth * scale.M11);
                    var minBottom = bounds.Top + (int)Math.Ceiling(note.MinHeight * scale.M22);
                    var maxRight = Math.Max(minRight, bounds.Left + (int)Math.Round(SystemParameters.VirtualScreenWidth * scale.M11));
                    var maxBottom = Math.Max(minBottom, bounds.Top + (int)Math.Round(SystemParameters.VirtualScreenHeight * scale.M22));
                    bounds.Right = Math.Max(minRight, Math.Min(maxRight, bounds.Right));
                    bounds.Bottom = Math.Max(minBottom, Math.Min(maxBottom, bounds.Bottom));
                    bounds = SnapEdges(bounds, lastX != resizeStart.Right, lastY != resizeStart.Bottom,
                        minRight, maxRight, minBottom, maxBottom);
                    note.Width = (bounds.Right - bounds.Left) / scale.M11;
                    note.Height = (bounds.Bottom - bounds.Top) / scale.M22;
                };
                grip.DragCompleted += (_, _) => EndDrag();
            }

            void TrackDirection(int x, int y)
            {
                if (x != lastX) directionX = Math.Sign(x - lastX);
                if (y != lastY) directionY = Math.Sign(y - lastY);
                lastX = x;
                lastY = y;
            }

            IntPtr OnMove(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
            {
                const int wmEnterSizeMove = 0x0231, wmMoving = 0x0216, wmExitSizeMove = 0x0232;
                if (message == wmEnterSizeMove)
                {
                    mouseDrag = false;
                    if (GetKeyState(1) < 0 && GetCursorPos(out var pointer) && GetWindowRect(hwnd, out var start))
                    {
                        mouseDrag = true;
                        grabOffset.X = pointer.X - start.Left;
                        grabOffset.Y = pointer.Y - start.Top;
                        lastX = start.Left;
                        lastY = start.Top;
                        directionX = directionY = 0;
                    }
                }
                const int wmCancelMode = 0x001F;
                if (message == wmExitSizeMove || message == wmCancelMode) EndDrag();
                if (message != wmMoving || lParam == IntPtr.Zero) return IntPtr.Zero;
                var moving = (Bounds)Marshal.PtrToStructure(lParam, typeof(Bounds))!;
                var proposed = moving;
                if (mouseDrag && GetCursorPos(out var cursor))
                {
                    // Windows may base the next proposal on the last snapped rectangle.
                    // The cursor and original grab point retain even one-pixel movements.
                    int x = cursor.X - grabOffset.X, y = cursor.Y - grabOffset.Y;
                    TrackDirection(x, y);
                    moving.Right += x - moving.Left;
                    moving.Bottom += y - moving.Top;
                    moving.Left = x;
                    moving.Top = y;
                }
                moving = SnapEdges(moving);
                if (moving.Left == proposed.Left && moving.Top == proposed.Top) return IntPtr.Zero;
                Marshal.StructureToPtr(moving, lParam, false);
                handled = true;
                return new IntPtr(1);
            }

            Bounds SnapEdges(Bounds moving, bool allowX = true, bool allowY = true,
                int minRight = int.MinValue, int maxRight = int.MaxValue,
                int minBottom = int.MinValue, int maxBottom = int.MaxValue)
            {
                var scale = source.CompositionTarget.TransformToDevice;
                int gap = (int)Math.Round(4 * scale.M11);
                int edge = (int)Math.Round(ScreenInset * scale.M11);
                int reach = (int)Math.Round(CaptureDistance * scale.M11);
                int release = (int)Math.Round(ReleaseDistance * scale.M11);
                if ((System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Alt) != 0)
                {
                    vertical.Hide();
                    horizontal.Hide();
                    lockedX = lockedY = null;
                    return moving;
                }
                Snap? dx = null, dy = null;

                void Consider(ref Snap? best, int shift, int direction, Guide guide, Guide? locked)
                {
                    bool held = locked is { } previous && previous == guide;
                    if ((mouseDrag || resizing) && direction != 0 && shift * direction < 0 && !held) return;
                    bool bestHeld = best is { } candidate && locked is { } anchor && candidate.Guide == anchor;
                    if (Math.Abs(shift) <= (held ? release : reach) &&
                        (best is null || held && !bestHeld || held == bestHeld && Math.Abs(shift) < Math.Abs(best.Value.Shift)))
                        best = new Snap(shift, guide);
                }
                void ConsiderX(int shift, int direction, Guide guide) => Consider(ref dx, shift, direction, guide, lockedX);
                void ConsiderY(int shift, int direction, Guide guide) => Consider(ref dy, shift, direction, guide, lockedY);

                var monitor = DesktopMonitor.Nearest(moving);
                if (DesktopMonitor.TryWorkArea(monitor, out var work))
                {
                    if (!resizing)
                        ConsiderX(work.Left + edge - moving.Left, directionX, new Guide(work.Left + edge, work.Top, work.Bottom, SpanMode.WorkArea));
                    ConsiderX(work.Right - edge - moving.Right, directionX, new Guide(work.Right - edge - 1, work.Top, work.Bottom, SpanMode.WorkArea));
                    if (!resizing)
                        ConsiderY(work.Top + edge - moving.Top, directionY, new Guide(work.Top + edge, work.Left, work.Right, SpanMode.WorkArea));
                    ConsiderY(work.Bottom - edge - moving.Bottom, directionY, new Guide(work.Bottom - edge - 1, work.Left, work.Right, SpanMode.WorkArea));
                }

                foreach (var other in notes)
                {
                    if (other == note || !other.IsVisible || other.WindowState == WindowState.Minimized ||
                        PresentationSource.FromVisual(other) is not HwndSource peer || !GetWindowRect(peer.Handle, out var target))
                        continue;

                    int xGap = Math.Max(moving.Left - target.Right, target.Left - moving.Right);
                    int yGap = Math.Max(moving.Top - target.Bottom, target.Top - moving.Bottom);
                    // A row or column may have space between its cards.
                    if (DesktopMonitor.Nearest(target) == monitor)
                    {
                        if (resizing || xGap >= -reach)
                        {
                            if (resizing && xGap >= 0)
                                ConsiderY(target.Top - moving.Bottom, directionY, new Guide(target.Top, target.Left, target.Right));
                            if (!resizing)
                                ConsiderY(target.Top - moving.Top, directionY, new Guide(target.Top, target.Left, target.Right));
                            ConsiderY(target.Bottom - moving.Bottom, directionY, new Guide(target.Bottom - 1, target.Left, target.Right));
                        }
                        if (resizing || yGap >= -reach)
                        {
                            if (resizing && yGap >= 0)
                                ConsiderX(target.Left - moving.Right, directionX, new Guide(target.Left, target.Top, target.Bottom));
                            if (!resizing)
                                ConsiderX(target.Left - moving.Left, directionX, new Guide(target.Left, target.Top, target.Bottom));
                            ConsiderX(target.Right - moving.Right, directionX, new Guide(target.Right - 1, target.Top, target.Bottom));
                        }
                    }
                    if (!resizing && DesktopMonitor.Nearest(target) == monitor)
                    {
                        if (yGap >= 0 && yGap <= 48 * scale.M22)
                        {
                            int centre = (target.Left + target.Right) / 2;
                            ConsiderX(centre - (moving.Left + moving.Right) / 2, directionX, new Guide(centre, target.Top, target.Bottom));
                        }
                        if (xGap >= 0 && xGap <= 48 * scale.M11)
                        {
                            int centre = (target.Top + target.Bottom) / 2;
                            ConsiderY(centre - (moving.Top + moving.Bottom) / 2, directionY, new Guide(centre, target.Left, target.Right));
                        }
                    }
                    if (yGap <= gap + reach && (!resizing || moving.Left < target.Left))
                    {
                        bool onRight = moving.Left >= target.Left;
                        int shift = onRight ? target.Right + gap - moving.Left : target.Left - gap - moving.Right;
                        int x = onRight ? target.Right + gap / 2 : target.Left - gap / 2;
                        ConsiderX(shift, directionX, new Guide(x, target.Top, target.Bottom, SpanMode.Overlap));
                    }
                    if (xGap <= gap + reach && (!resizing || moving.Top < target.Top))
                    {
                        bool below = moving.Top >= target.Top;
                        int shift = below ? target.Bottom + gap - moving.Top : target.Top - gap - moving.Bottom;
                        int y = below ? target.Bottom + gap / 2 : target.Top - gap / 2;
                        ConsiderY(shift, directionY, new Guide(y, target.Left, target.Right, SpanMode.Overlap));
                    }
                }
                if (!allowX || moving.Right + (dx?.Shift ?? 0) < minRight || moving.Right + (dx?.Shift ?? 0) > maxRight) dx = null;
                if (!allowY || moving.Bottom + (dy?.Shift ?? 0) < minBottom || moving.Bottom + (dy?.Shift ?? 0) > maxBottom) dy = null;
                if (!resizing)
                {
                    moving.Left += dx?.Shift ?? 0;
                    moving.Top += dy?.Shift ?? 0;
                }
                moving.Right += dx?.Shift ?? 0;
                moving.Bottom += dy?.Shift ?? 0;
                if (mouseDrag || resizing)
                {
                    lockedX = dx?.Guide;
                    lockedY = dy?.Guide;
                    int guideWidth = Math.Max(4, (int)Math.Round(8 * scale.M11));
                    UpdateGuide(vertical, dx?.Guide, moving.Top, moving.Bottom, true, guideWidth);
                    UpdateGuide(horizontal, dy?.Guide, moving.Left, moving.Right, false, guideWidth);
                }
                return moving;
            }
        };
    }

    private static void UpdateGuide(NoteAlignmentGuide line, Guide? guide, int from, int to, bool vertical, int width)
    {
        if (guide is { } edge)
        {
            var (start, end) = edge.Span switch
            {
                SpanMode.WorkArea => (edge.Start, edge.End),
                SpanMode.Overlap => (Math.Max(from, edge.Start), Math.Min(to, edge.End)),
                _ => (Math.Min(from, edge.Start), Math.Max(to, edge.End)),
            };
            if (end > start)
            {
                if (vertical) line.Show(edge.Position - width / 2, start, width, end - start);
                else line.Show(start, edge.Position - width / 2, end - start, width);
                return;
            }
        }
        line.Hide();
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct CursorPoint { public int X, Y; }

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int key);
    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out CursorPoint point);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out Bounds bounds);
}
