using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace Kiku;

internal sealed class Hotkeys : IDisposable
{
    const ModifierKeys CtrlAlt = ModifierKeys.Control | ModifierKeys.Alt;
    const ModifierKeys CtrlShift = ModifierKeys.Control | ModifierKeys.Shift;
    // 0..6 are the indices used by previous versions, including tray only.
    internal static readonly PanelShortcut[] Options =
    [
        PanelShortcut.Of(CtrlAlt, Key.E), PanelShortcut.Of(CtrlAlt, Key.Q),
        PanelShortcut.Of(CtrlShift, Key.E), PanelShortcut.Of(CtrlAlt, Key.Space),
        PanelShortcut.Of(ModifierKeys.Alt, Key.F2), PanelShortcut.Of(CtrlShift, Key.F8), default
    ];
    internal static int Custom => Options.Length;
    const int Primary = 0x4347, ScrollId = 0x4348, Alternate = 0x4349, ProbeId = 0x434a;
    const uint NoRepeat = 0x4000;
    readonly nint handle;
    readonly HwndSource source;
    readonly Action<QQTarget?> pressed;
    readonly Action? scroll;
    internal PanelShortcut? ScrollKey { get; }
    int activeId;
    internal PanelShortcut Active { get; private set; }
    internal string? ScrollShortcut => ScrollKey?.Text;

    internal Hotkeys(Window w, Action<QQTarget?> action, Action? scroll = null)
    {
        pressed = action;
        handle = new WindowInteropHelper(w).EnsureHandle();
        source = HwndSource.FromHwnd(handle)!;
        source.AddHook(Hook);
        this.scroll = scroll;
        if (scroll == null) return;
        foreach (var key in new[] { Key.I, Key.F8 })
        {
            var shortcut = PanelShortcut.Of(CtrlAlt, key);
            if (!Register(ScrollId, shortcut)) continue;
            ScrollKey = shortcut;
            break;
        }
    }

    bool Register(int id, PanelShortcut chord) =>
        RegisterHotKey(handle, id, NoRepeat | (uint)chord.Modifiers, (uint)chord.KeyCode);

    string? Conflict(PanelShortcut chord)
    {
        if (chord == ScrollKey) return "已用于 QQ 收藏辅助滚动。";
        return chord.Problem();
    }

    static string RegistrationError() => Marshal.GetLastWin32Error() == 1409
        ? "该快捷键已被其他程序或系统占用。"
        : "Windows 无法注册这组按键，请换一组快捷键。";

    internal string? Probe(PanelShortcut chord)
    {
        if (Conflict(chord) is string reason) return reason;
        if (chord.TrayOnly || Active == chord) return null;
        if (!Register(ProbeId, chord)) return RegistrationError();
        UnregisterHotKey(handle, ProbeId);
        return null;
    }

    // Reserve the new key on a second ID while the previous one remains live.
    // A failed registration or preference write leaves the old shortcut intact.
    internal string? Change(PanelShortcut chord, Func<bool> persist)
    {
        const string writeError = "设置保存失败，原快捷键未更改。请检查程序目录的写入权限。";
        if (Conflict(chord) is string reason) return reason;
        if (Active == chord) return persist() ? null : writeError;
        int pending = chord.TrayOnly ? 0 : activeId == Primary ? Alternate : Primary;
        if (pending != 0 && !Register(pending, chord)) return RegistrationError();
        try
        {
            if (!persist()) return writeError;
            if (activeId != 0) UnregisterHotKey(handle, activeId);
            activeId = pending;
            pending = 0;
            Active = chord;
            return null;
        }
        finally { if (pending != 0) UnregisterHotKey(handle, pending); }
    }

    internal void Start(PanelShortcut preferred)
    {
        if (Change(preferred, () => true) == null) return;
        // Another program can claim a saved key between runs. Keep the preference
        // and try the two original defaults for this session only.
        foreach (var fallback in Options.AsSpan(0, 2))
            if (fallback != preferred && Change(fallback, () => true) == null) return;
    }

    public void Dispose()
    {
        if (activeId != 0) UnregisterHotKey(handle, activeId);
        activeId = 0;
        Active = default;
        if (ScrollKey.HasValue) UnregisterHotKey(handle, ScrollId);
        source.RemoveHook(Hook);
    }

    nint Hook(nint hwnd, int msg, nint wp, nint lp, ref bool handled)
    {
        if (msg != 0x0312) return 0;
        if (activeId != 0 && wp == activeId) { pressed(Desktop.Capture()); handled = true; }
        if (wp == ScrollId && ScrollKey.HasValue) { scroll?.Invoke(); handled = true; }
        return 0;
    }

    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(nint h, int id, uint flags, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint h, int id);
}
