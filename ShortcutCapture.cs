using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Kiku;

// Windows can dispatch an occupied chord to its owner before WPF sees a KeyDown.
// During explicit recording only, intercept one modified key in this foreground
// dialog. Do not read key data from other windows or collect a sequence of keys.
internal sealed class ShortcutCapture : IDisposable
{
    delegate nint KeyCallback(int code, nint message, nint data);
    readonly KeyCallback callback;
    readonly nint dialog;
    readonly Dispatcher dispatcher;
    readonly Action<PanelShortcut> recorded;
    nint registration;
    PanelShortcut? chord;
    internal bool Pending => chord.HasValue;
    internal bool Available => registration != 0;

    internal ShortcutCapture(Window owner, Action<PanelShortcut> recorded)
    {
        this.recorded = recorded;
        dialog = new WindowInteropHelper(owner).Handle;
        dispatcher = owner.Dispatcher;
        callback = OnKey;
        if (dialog != 0 && Desktop.GetForegroundWindow() == dialog)
            registration = SetWindowsHookExW(13 /* WH_KEYBOARD_LL */, callback, GetModuleHandleW(null), 0);
    }

    nint OnKey(int code, nint message, nint data)
    {
        if (code == 0 && registration != 0 && Desktop.GetForegroundWindow() == dialog)
        {
            bool down = message == 0x100 || message == 0x104;
            bool up = message == 0x101 || message == 0x105;
            int vk = Marshal.ReadInt32(data);
            if (chord is { } pending && vk == pending.KeyCode)
            {
                if (up)
                {
                    // Probe and render on the normal UI queue, outside the callback.
                    dispatcher.InvokeAsync(() =>
                    {
                        if (registration != 0 && Desktop.GetForegroundWindow() == dialog)
                            recorded(pending);
                    }, DispatcherPriority.Input);
                }
                return 1; // Suppress repeat and matching key-up.
            }
            if (down && chord == null && !PanelShortcut.IsModifier(KeyInterop.KeyFromVirtualKey(vk)))
            {
                var modifiers = Desktop.CurrentModifiers;
                // Unmodified keys (including Escape) stay with WPF. Allow task
                // switching and Windows shortcuts to deactivate the dialog normally.
                if (modifiers != ModifierKeys.None && !modifiers.HasFlag(ModifierKeys.Windows)
                    && !(vk == 0x09 && modifiers.HasFlag(ModifierKeys.Alt)))
                {
                    chord = new(modifiers, vk);
                    return 1;
                }
            }
        }
        return CallNextHookEx(0, code, message, data);
    }

    public void Dispose()
    {
        if (registration == 0) return;
        UnhookWindowsHookEx(registration);
        registration = 0;
        chord = null;
        GC.KeepAlive(callback);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern nint GetModuleHandleW(string? name);
    [DllImport("user32.dll")] static extern nint SetWindowsHookExW(int id, KeyCallback callback, nint module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
}

internal sealed partial class Desktop
{
    internal static ModifierKeys CurrentModifiers =>
        (Down(0x11) ? ModifierKeys.Control : 0) | (Down(0x12) ? ModifierKeys.Alt : 0) |
        (Down(0x10) ? ModifierKeys.Shift : 0) | (Down(0x5b) || Down(0x5c) ? ModifierKeys.Windows : 0);
}
