using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Kiku;

// A click on the taskbar or its overflow can put Explorer briefly in front
// of QQ. Remember only the immediately preceding QQ focus, never a list of
// windows. A switch through any other app invalidates the candidate.
internal sealed class QQTransition
{
    QQTarget? last;
    long? traySince;

    internal void Observe(QQTarget? current, bool tray, long now)
    {
        if (tray && last != null)
        {
            traySince ??= now;
            return;
        }
        last = current;
        traySince = null;
    }

    internal QQTarget? Previous(nint window, bool tray, long now)
    {
        if (last == null || now < last.When) return null;
        if (traySince is long since && (now < since || now - since > 5000)) return null;
        if (window != 0 && !tray && window != last.Hwnd) return null;
        if (tray && traySince == null && now - last.When > 5000) return null;
        return PasteGuard.Eligible(last, true, now) ? last : null;
    }

    internal void Reset() => Observe(null, false, 0);
}

internal sealed class QQActivation : IDisposable
{
    const int MouseActivate = 0x0021, Activate = 0x0006;
    const uint ForegroundChanged = 3;
    readonly HwndSource source;
    readonly Action<QQTarget> select;
    readonly Action updateHint;
    readonly DispatcherTimer settle = new() { Interval = TimeSpan.FromMilliseconds(120) };
    nint pending;
    readonly QQTransition transition = new();
    readonly WinEventCallback callback;
    nint subscription;
    bool disposed;

    delegate void WinEventCallback(nint hook, uint kind, nint window, int obj, int child, uint thread, uint time);

    [DllImport("user32.dll")]
    static extern nint SetWinEventHook(uint first, uint last, nint module, WinEventCallback handler,
                                        uint process, uint thread, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(nint window, StringBuilder text, int length);

    internal QQActivation(nint panel, Action<QQTarget> select, Action updateHint)
    {
        this.select = select;
        this.updateHint = updateHint;
        settle.Tick += CheckSettledFocus;
        source = HwndSource.FromHwnd(panel)!;
        source.AddHook(OnMessage);
        callback = Changed;
        // Out-of-context, foreground window changes only. No keyboard, mouse,
        // clipboard, accessibility text or message-content subscription.
        subscription = SetWinEventHook(ForegroundChanged, ForegroundChanged, 0, callback, 0, 0, 0);
        Observe(Desktop.GetForegroundWindow());
    }

    static bool IsTray(nint window)
    {
        if (window == 0) return false;
        var name = new StringBuilder(80);
        GetClassName(window, name, name.Capacity);
        return name.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            or "NotifyIconOverflowWindow" or "TopLevelWindowForOverflowXamlIsland";
    }

    void Changed(nint hook, uint kind, nint window, int obj, int child, uint thread, uint time)
    {
        if (disposed || kind != ForegroundChanged || window == source.Handle) return;
        try { Observe(window); updateHint(); }
        catch (Exception) { transition.Reset(); }
    }

    void Observe(nint window)
    {
        settle.Stop();
        bool tray = IsTray(window), qq = false;
        var focus = tray ? null : Desktop.CaptureWindow(window, out qq);
        transition.Observe(focus, tray, Environment.TickCount64);
        if (qq)
        {
            // On first opening a chat the foreground event may precede focus.
            pending = window;
            settle.Start();
        }
    }

    void CheckSettledFocus(object? sender, EventArgs e)
    {
        settle.Stop();
        if (disposed || pending != Desktop.GetForegroundWindow()) return;
        transition.Observe(Desktop.Capture(), false, Environment.TickCount64);
        updateHint();
    }

    internal bool ReturningFromQQ()
    {
        nint current = Desktop.GetForegroundWindow();
        return current != 0 && current != source.Handle &&
            transition.Previous(current, false, Environment.TickCount64) != null;
    }

    internal QQTarget? BeforeOpen()
    {
        nint current = Desktop.GetForegroundWindow();
        if (current == 0 || current == source.Handle) return null;
        if (!IsTray(current))
        {
            var direct = Desktop.Capture();
            transition.Observe(direct, false, Environment.TickCount64);
            return direct;
        }
        return transition.Previous(current, true, Environment.TickCount64);
    }

    nint OnMessage(nint hwnd, int message, nint wp, nint lp, ref bool handled)
    {
        if (disposed) return 0;
        if (message == MouseActivate)
        {
            // Still before WPF moves keyboard focus to the search box.
            if (BeforeOpen() is { } direct) select(direct);
        }
        else if (message == Activate && (wp & 0xffff) != 0)
        {
            // An earlier activation can arrive after another thread has already
            // activated the chat. Do not consume that new candidate in this case.
            if (Desktop.GetForegroundWindow() != hwnd) return 0;
            settle.Stop();
            // WM_ACTIVATE also covers taskbar and keyboard switches. Its lParam
            // can be null between input queues, or the old focus may be gone.
            var previous = lp != 0 ? Desktop.CaptureWindow(lp) : null;
            previous ??= transition.Previous(lp, IsTray(lp), Environment.TickCount64);
            transition.Reset();
            if (previous != null) select(previous);
        }
        return 0;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        settle.Stop();
        settle.Tick -= CheckSettledFocus;
        if (subscription != 0) UnhookWinEvent(subscription);
        subscription = 0;
        source.RemoveHook(OnMessage);
        transition.Reset();
        GC.KeepAlive(callback);
    }
}
