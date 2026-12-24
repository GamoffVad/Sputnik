using System.Runtime.InteropServices;

namespace Sputnik;

// GetLastInputInfo exposes just a tick count for this Windows session. No
// global hooks or access to key codes, text, other windows or cursor position.
internal static class SessionActivity
{
    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        internal uint Size;
        internal uint Tick;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);

    internal static uint? Read()
    {
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf(typeof(LastInputInfo)) };
        return GetLastInputInfo(ref info) ? info.Tick : null;
    }

    internal static uint Now => unchecked((uint)Environment.TickCount);
}

internal sealed class PetInteraction
{
    internal const uint Cooldown = 10_000;
    private uint? previous;
    private uint started, delay;
    internal bool Waiting { get; private set; }

    internal void Wait(uint now, uint? input, bool afterMotion)
    {
        Waiting = true;
        previous = input;
        started = now;
        delay = afterMotion ? Cooldown : 0;
    }

    internal void Stop() => Waiting = false;
    internal void DiscardInput(uint? input) => previous = input;

    internal bool Accept(uint now, uint? input)
    {
        if (!Waiting || input is not { } tick || tick == previous) return false;
        bool hadSample = previous.HasValue;
        previous = tick;
        // TickCount and LASTINPUTINFO use the same wrapping 32-bit clock.
        // Check when the input occurred, not just when the UI polled it.
        uint elapsed = unchecked(now - started);
        uint at = unchecked(tick - started);
        if (!hadSample || at < delay || at > elapsed) return false;
        Waiting = false;
        return true;
    }
}
