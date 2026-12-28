using System;
using System.Runtime.InteropServices;

namespace Kiku;

internal readonly record struct ScrollTarget(nint Foreground, nint Receiver, uint ForegroundPid, uint ReceiverPid, int X, int Y);
internal enum ScrollStep { Wait, Wheel, Stop, TimeLimit }

// One explicit shortcut starts a short, bounded session. Never follow the
// pointer, change focus, click, or send keystrokes to the QQ window.
internal sealed class QQScroll(ScrollTarget target, long start)
{
    internal const int MaxSteps = 300;
    internal const int Interval = 550;
    internal int Steps { get; private set; }
    internal ScrollTarget Target => target;
    long next = start + 350;
    bool released;
    long? stopping;

    internal ScrollStep Tick(long now, ScrollTarget? actual, bool modifiers, bool interrupt)
    {
        if (actual != target || interrupt || now < start) return ScrollStep.Stop;
        if (Steps >= MaxSteps || now - start >= 180000) return ScrollStep.TimeLimit;
        if (modifiers)
        {
            // Ctrl/Alt may precede WM_HOTKEY by several ticks. Don't end the
            // session early and accidentally treat the stop shortcut as start.
            if (released)
            {
                stopping ??= now;
                return now - stopping.Value >= 4000 ? ScrollStep.Stop : ScrollStep.Wait;
            }
            if (now - start >= 4000) return ScrollStep.Stop;
            next = now + 300;
            return ScrollStep.Wait;
        }
        if (stopping.HasValue) return ScrollStep.Stop;
        released = true;
        if (now < next) return ScrollStep.Wait;
        next = now + Interval;
        Steps++;
        return ScrollStep.Wheel;
    }
}

internal sealed partial class Desktop
{
    [StructLayout(LayoutKind.Sequential)] struct Point { internal int x, y; }
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")] static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")] static extern nint SendMessageTimeoutW(nint window, uint msg, nuint wp,
        nint lp, uint flags, uint timeout, out nuint result);

    internal static ScrollTarget? ScrollPosition(ScrollTarget? expected = null)
    {
        nint top = GetForegroundWindow();
        if (!Available(top) || !GetCursorPos(out var point) ||
            point.x is < short.MinValue or > short.MaxValue || point.y is < short.MinValue or > short.MaxValue) return null;
        nint hit = WindowFromPoint(point);
        if (!Available(hit)) return null;
        GetWindowThreadProcessId(top, out uint pid);
        GetWindowThreadProcessId(hit, out uint childPid);
        if (pid == 0 || childPid == 0) return null;
        var current = new ScrollTarget(top, hit, pid, childPid, point.x, point.y);
        if (expected.HasValue && current != expected.Value) return null;
        // The QQ picker can also be a separate window belonging to the same process.
        nint owner = GetAncestor(top, 3);
        if (pid != childPid && (owner == 0 || owner != GetAncestor(hit, 3))) return null;
        if (!expected.HasValue && (!QQ(pid) || (pid != childPid && !QQ(childPid)))) return null;
        return current;
    }

    static bool Down(int vk) => GetAsyncKeyState(vk) < 0;
    internal static bool ScrollKeys => Down(0x11) || Down(0x12);
    internal static bool Interrupted => Down(0x1B) || Down(0x01) || Down(0x02) || Down(0x04)
        || Down(0x10) || Down(0x5B) || Down(0x5C);

    internal static nint ScrollCoordinates(int x, int y) => (x & 0xffff) | ((y & 0xffff) << 16);
    internal const uint WheelDown = unchecked((uint)(-120 << 16));

    internal static bool Wheel(ScrollTarget original)
    {
        // Check identity again immediately before addressing this specific HWND.
        if (ScrollPosition(original) != original || ScrollKeys || Interrupted) return false;
        return SendWheel(original.Receiver, original.X, original.Y);
    }

    static bool SendWheel(nint receiver, int x, int y) =>
        SendMessageTimeoutW(receiver, 0x020A, WheelDown, ScrollCoordinates(x, y),
            0x0001 | 0x0002 | 0x0020, 120, out _) != 0;
}
