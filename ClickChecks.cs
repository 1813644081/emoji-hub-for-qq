#if VERIFY
using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using static Kiku.Verification;

namespace Kiku;

internal static partial class Verification
{
    static async Task ClickTests(string dest, string demo)
    {
        long now = Environment.TickCount64;
        var first = new QQTarget(12, 100, 36, now);
        var second = new QQTarget(99, 200, 15, now);
        var route = new QQTransition();
        Check(route.Previous(0, false, now) == null, "no inferred QQ target on a fresh start");
        route.Observe(first, false, now);
        Check(route.Previous(first.Hwnd, false, now) == first && route.Previous(0, false, now) == first,
              "switch directly from QQ with or without a previous HWND");
        Check(route.Previous(second.Hwnd, false, now) == null, "cannot substitute another QQ window");
        Check(route.Previous(62, true, now + 5100) == null, "no stale tray fallback without a recent transition");
        route.Observe(null, true, now + 250);
        Check(route.Previous(62, true, now + 600) == first, "short taskbar transition retains the original focus");
        route.Observe(null, true, now + 5000);
        Check(route.Previous(63, true, now + 5500) == null, "repeated tray events do not extend the handoff");
        route.Observe(second, false, now);
        Check(route.Previous(0, false, now) == second && route.Previous(first.Hwnd, false, now) == null,
              "only the most recent QQ window can be used");
        route.Observe(null, false, now + 3);
        Check(route.Previous(0, false, now + 4) == null, "switching through a different app clears the route");
        route.Observe(first, false, now);
        route.Reset();
        Check(route.Previous(0, false, now) == null, "consumed target cannot be reused");
        Check(!PasteGuard.Eligible(first with { Focus = 0 }, true, now) &&
              !PasteGuard.Eligible(first with { Hwnd = 0 }, true, now) &&
              !PasteGuard.Eligible(first with { Pid = 0 }, true, now) &&
              !PasteGuard.Eligible(first, true, now - 1) &&
              !PasteGuard.Eligible(first, true, now + 150000), "no missing, future, or expired focus token");
        var timeout = new Mock { ready = false };
        int elapsed = 0;
        var timeoutResult = await PasteGuard.Apply(timeout, first, true, 7, () => true,
            () => throw new Exception("panel was hidden without a confirmed focus"),
            ms => { elapsed += ms; return Task.CompletedTask; });
        Check(timeoutResult == PasteOutcome.FocusLost && timeout.sends == 0 && elapsed is >= 300 and < 1000,
              "unresponsive window keeps the panel visible and never receives a paste");
        var delayed = new Mock { ready = false };
        int waits = 0, dismissed = 0;
        var outcome = await PasteGuard.Apply(delayed, first, true, 7, () => true,
            () => { if (!delayed.ready) throw new Exception("premature dismiss"); dismissed++; },
            _ => { delayed.ready = ++waits >= 12; return Task.CompletedTask; });
        Check(outcome == PasteOutcome.HandedOff && delayed.sends == 1 && dismissed == 1,
              "slow QQ reactivation gets exactly one paste only after original focus is ready");
        var lost = new Mock { ready = false };
        outcome = await PasteGuard.Apply(lost, first, true, 7, () => true, () => dismissed++,
            _ => { lost.ok = false; return Task.CompletedTask; });
        Check(outcome == PasteOutcome.FocusLost && lost.sends == 0 && dismissed == 1,
              "do not dismiss or paste if the user changes applications during activation");
        var focus = new Mock();
        outcome = await PasteGuard.Apply(focus, first, true, 7, () => true, () => focus.ready = false, _ => Task.CompletedTask);
        Check(outcome == PasteOutcome.FocusLost && focus.sends == 0, "recheck focused control after hiding the panel");
        var key = new Mock();
        outcome = await PasteGuard.Apply(key, first, true, 7, () => true, () => key.key = false, _ => Task.CompletedTask);
        Check(outcome == PasteOutcome.ModifierDown && key.sends == 0, "no paste with a held key on return to QQ");
        var changed = new Mock { key = false };
        outcome = await PasteGuard.Apply(changed, first, true, 7, () => true, () => dismissed++,
            _ => { changed.key = true; changed.seq++; return Task.CompletedTask; });
        Check(outcome == PasteOutcome.ClipboardChanged && changed.sends == 0 && dismissed == 1,
              "clipboard changed while releasing keys, no focus change");
        var blocked = new Mock { paste = false };
        outcome = await PasteGuard.Apply(blocked, first, true, 7, () => true, () => { }, _ => Task.CompletedTask);
        Check(outcome == PasteOutcome.Failed && blocked.sends == 1, "a failed keyboard handoff is never retried");
        var cancelled = new Mock();
        bool current = true;
        outcome = await PasteGuard.Apply(cancelled, first, true, 7, () => current, () => current = false, _ => Task.CompletedTask);
        Check(outcome == PasteOutcome.FocusLost && cancelled.sends == 0, "session changed before dispatch");
        await PanelWindow.CheckClickActivation(dest, demo, first, second);
    }
}

public partial class PanelWindow
{
    internal static async Task CheckClickActivation(string dest, string data, QQTarget first, QQTarget second)
    {
        var window = new PanelWindow(new Storage(Path.Combine(dest, "click-settings")), data, true);
        var root = (FrameworkElement)window.Content;
        window.Content = null;
        window.started = true;
        await window.Reload();
        window.UsePreviousFocus(first);
        window.ChooseSeries(window.groups[1]);
        window.HoverStatus(window.result[0]);
        Check(window.target == first && window.Status.Text.Contains("放入 QQ"),
              "direct click target and status survive changing series and hovering over a sticker");
        await PackChecks.Render(root, 670, 504, Path.Combine(dest, "点图放入QQ.png"));
        window.UsePreviousFocus(second);
        Check(window.target == first, "delayed activation cannot replace an explicit focus");
        window.EnterSearch("收到");
        Check(window.CanPutInQQ && window.target == first, "search preserves a valid QQ target");
        window.DropTarget();
        window.ExitSearch();
        Check(window.target == null && window.Status.Text.Contains("复制"),
              "ordinary mode restored when switching away");
        window.state.PasteInQQ = false;
        window.UsePreviousFocus(first);
        Check(window.target == null, "disabled preference prevents mouse activation");
        window.state.PasteInQQ = true;
        window.inDialog = true;
        window.UsePreviousFocus(first);
        Check(window.target == null, "dialogs cannot arm a paste");
        window.inDialog = false;
        window.busy = true;
        window.UsePreviousFocus(first);
        Check(window.target == null, "imports cannot arm a paste");
        window.busy = false;
        window.UsePreviousFocus(second);
        Check(window.target == second, "a new QQ visit selects the new window");
        window.ExitApp();
    }
}
#endif
