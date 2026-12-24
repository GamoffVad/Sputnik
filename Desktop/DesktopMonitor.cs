using System.Runtime.InteropServices;

namespace Sputnik;

internal static class DesktopMonitor
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Bounds { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public Bounds Bounds, Work; public int Flags; }

    internal static IntPtr Nearest(Bounds bounds) => MonitorFromRect(ref bounds, 2);
    internal static bool TryWorkArea(IntPtr monitor, out Bounds work)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
        bool found = monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info);
        work = info.Work;
        return found;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromRect(ref Bounds bounds, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
