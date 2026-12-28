#if VERIFY
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static Kiku.Verification;

namespace Kiku;

internal static class ShortcutChecks
{
    const ModifierKeys Ctrl = ModifierKeys.Control, Alt = ModifierKeys.Alt, Shift = ModifierKeys.Shift;
    static PanelShortcut Chord(ModifierKeys flags, Key key) => PanelShortcut.Of(flags, key);

    internal static async Task Run(string dest)
    {
        var dir = Directory.CreateDirectory(Path.Combine(dest,"shortcuts")).FullName;
        Check(Hotkeys.Options.Select(o => o.Text).SequenceEqual(new[] { "Ctrl + Alt + E","Ctrl + Alt + Q",
            "Ctrl + Shift + E","Ctrl + Alt + Space","Alt + F2","Ctrl + Shift + F8","只用托盘图标" }),
            "preset labels and all old preference indices retained");
        for (int i = 0; i < Hotkeys.Options.Length; i++)
        {
            var profile = new Profile { Hotkey = i }.Copy();
            Check(profile.PreferredShortcut == Hotkeys.Options[i] && profile.PreferredShortcut.Problem() == null,
                "legacy preference " + i);
        }
        var sample = Chord(Ctrl | Shift | Alt, Key.K);
        Check(sample.Text == "Ctrl + Alt + Shift + K" && sample.Problem() == null, "modifier order and letter");
        Check(Chord(Alt,Key.D8).Text == "Alt + 8" && Chord(Alt,Key.NumPad8).Text == "Alt + Num 8" &&
              Chord(Ctrl | Shift,Key.OemComma).Text == "Ctrl + Shift + ,", "digits, number pad, punctuation");
        Check(Chord(Shift,Key.F9).Problem() == null && Chord(Alt,Key.F10).Problem() == null &&
              Chord(Ctrl | Shift,Key.PageDown).Problem() == null, "function and navigation keys");
        foreach (var bad in new[] {
            Chord(0,Key.A), Chord(Shift,Key.A), Chord(Ctrl,Key.LeftCtrl), Chord(Alt,Key.F4),
            Chord(Ctrl,Key.F12), Chord(ModifierKeys.Windows,Key.R), Chord(Ctrl | Alt,Key.Delete),
            Chord(Ctrl,Key.V), Chord(Ctrl,Key.F), Chord(Ctrl,Key.OemComma), Chord(Ctrl | Shift,Key.Tab),
            Chord(Ctrl | Shift,Key.I), new PanelShortcut((ModifierKeys)0x40,65), new PanelShortcut(Ctrl,512)
        })
        {
            var profile = new Profile { Hotkey = Hotkeys.Custom, CustomHotkey = bad }.Copy();
            Check(bad.Problem() != null && profile.Hotkey == 0 && profile.CustomHotkey == null,
                $"unsafe or conflicting chord rejected ({(int)bad.Modifiers},{bad.KeyCode})");
        }
        Check(new Profile { Hotkey=Hotkeys.Custom }.Copy().Hotkey == 0 &&
              new Profile { Hotkey=999 }.Copy().Hotkey == 0, "missing or out-of-range shortcut uses default");
        Check(new Profile { Hotkey=6, CustomHotkey=sample }.Copy().PreferredShortcut.TrayOnly, "remembered custom key stays inactive in tray mode");

        var w1 = new Window {ShowInTaskbar=false};
        var w2 = new Window {ShowInTaskbar=false};
        try
        {
            using var other = new Hotkeys(w2,_=>{});
            // Use two actually available chords on this Windows desktop. No input
            // is simulated and no key already held by another application is changed.
            var free = new[] { sample, Chord(Ctrl | Alt, Key.K), Chord(Ctrl | Shift, Key.H) }
                .Concat(Enumerable.Range(13,12).Select(i=>Chord(Ctrl | Alt | Shift, (Key)((int)Key.F1 + i-1))))
                .Where(k=>other.Probe(k)==null).Take(2).ToArray();
            Check(free.Length == 2, "two real Windows shortcut slots available for verification");
            var a=free[0]; var b=free[1];
            using (var first = new Hotkeys(w1,_=>{},()=>{}))
            {
                if (first.ScrollKey is { } scroll)
                    Check(first.Probe(scroll)?.Contains("滚动")==true,"active QQ scroll shortcut is reserved");
                if (first.Change(Hotkeys.Options[0],()=>true)==null)
                    Check(other.Probe(Hotkeys.Options[0])!=null,"detect default shortcut conflict");
                else Note("Default shortcut is in use");
                Check(first.Change(a,()=>true)==null && first.Active==a,"register custom chord");
                Check(first.Probe(a)==null && other.Probe(a)!=null,"own shortcut accepted, another window blocked");
                Check(first.Probe(b)==null && other.Change(b,()=>true)==null,"checking a free shortcut does not keep it");
                bool wrote=false;
                Check(first.Change(b,()=>wrote=true)!=null && !wrote && first.Active==a && other.Probe(a)!=null,
                    "external claim after probe does not release previous chord or save preferences");
                Check(other.Change(default,()=>true)==null && other.Active.TrayOnly, "tray-only releases binding");
                Check(first.Change(b,()=>false)!=null && first.Active==a && other.Probe(a)!=null && other.Probe(b)==null,
                    "failed write releases only the pending hotkey");
                bool bothHeld=false;
                Check(first.Change(b,()=>{bothHeld=other.Probe(a)!=null && other.Probe(b)!=null;return true;})==null &&
                      bothHeld && first.Active==b && other.Probe(a)==null && other.Probe(b)!=null,
                      "old binding stays live until the new one is saved");
                Check(first.Change(b,()=>true)==null && other.Probe(b)!=null,"same chord stays active");
                Check(first.Change(default,()=>false)!=null && first.Active==b,"failed write while disabling preserves binding");
                Check(first.Change(default,()=>true)==null && other.Probe(b)==null,"tray-only mode frees the active chord");
                Check(other.Change(a,()=>true)==null, "simulate another app owning a saved shortcut");
                first.Start(a);
                Check(first.Active!=a && (first.Active.TrayOnly || Hotkeys.Options.Take(2).Contains(first.Active)),
                    "startup collision uses only the documented fallbacks");
                Check(other.Change(default,()=>true)==null, "release simulated collision");
            }
            Check(other.Probe(a)==null && other.Probe(b)==null,"all test registrations released");
            await PanelWindow.VerifySettings(dir,a,b,other);
        }
        finally {w1.Close();w2.Close();}
    }
}

public partial class PanelWindow
{
    internal static async Task VerifySettings(string root, PanelShortcut a, PanelShortcut b, Hotkeys competitor)
    {
        string path = Path.Combine(root,"settings");
        var store = new Storage(path);
        var profile = new Profile { Hotkey=Hotkeys.Custom, CustomHotkey=a, Recent=["old"], Size=2 };
        Check(store.Write(profile) && store.Read().PreferredShortcut==a, "custom shortcut survives preference reload");
        var window = new PanelWindow(store,Path.Combine(root,"data"),true);
        try
        {
            window.hotkeys = new Hotkeys(window,_=>{});
            window.hotkeys.Start(window.state.PreferredShortcut);
            window.RefreshShortcut();
            Check(window.ActiveKeys==a.Text && window.MoreBtn.ToolTip.ToString()!.Contains(a.Text),
                "custom shortcut displayed in panel");
            var settings = new SettingsWindow(window.state,"data",window.hotkeys,window.SaveSettings);
            await settings.VerifyRecorder(root,a,b,competitor,store);
            Check(window.state.PreferredShortcut==b && window.BoundShortcut==b && window.state.Size==2 &&
                  window.state.Recent.SequenceEqual(["old"]), "settings commit preserves independent preferences");
            window.RefreshShortcut();
            Check(window.MoreBtn.ToolTip.ToString()!.Contains(b.Text),"panel help updates after saving");
            settings.Close();
        }
        finally {window.ExitApp();window.Close();}
        Check(competitor.Probe(b)==null, "closing the app unregisters the saved custom shortcut");

        // A real storage failure after successful registration must not strand the user.
        string blocked = Path.Combine(root,"not-a-folder");
        File.WriteAllText(blocked,"blocked");
        var locked = new PanelWindow(new Storage(blocked),Path.Combine(root,"data"),true);
        try
        {
            locked.state=profile;
            locked.hotkeys=new Hotkeys(locked,_=>{});
            locked.hotkeys.Start(a);
            var settings=new SettingsWindow(locked.state,"data",locked.hotkeys,locked.SaveSettings);
            settings.VerifyFailedSave(b);
            Check(locked.state.PreferredShortcut==a && locked.BoundShortcut==a && competitor.Probe(b)==null &&
                competitor.Probe(a)!=null, "disk failure keeps previous live assignment and old profile");
            settings.Close();
        }
        finally {locked.ExitApp();locked.Close();}
    }
}

public partial class SettingsWindow
{
    void RecordForCheck(PanelShortcut chord)
    {
        ToggleRecording(this,new RoutedEventArgs());
        AcceptChord(chord);
    }

    internal async Task VerifyRecorder(string root, PanelShortcut a, PanelShortcut b, Hotkeys competitor, Storage store)
    {
        var content = Sheet;
        content.SetValue(System.Windows.Documents.TextElement.FontFamilyProperty, FontFamily);
        content.SetValue(System.Windows.Documents.TextElement.FontSizeProperty, FontSize);
        content.SetValue(System.Windows.Documents.TextElement.ForegroundProperty, Foreground);
        Content = null;
        Check(Shortcut.SelectedIndex==Hotkeys.Custom && Selected==a && !ShortcutEdited, "open existing shortcut in settings");
        ToggleRecording(this,new RoutedEventArgs());
        Check(recording && !TrySave() && capture==null && captureTimer.IsEnabled && !SaveBtn.IsEnabled,
            "explicit recording blocks save and unshown test window never captures desktop input");
        await PackChecks.Render(content,464,426,Path.Combine(root,"recording-small.png"));
        AcceptChord(PanelShortcut.Of(ModifierKeys.Control | ModifierKeys.Shift,Key.I));
        Check(recording && ShortcutHint.Text.Contains("导入 QQ 收藏") && !SaveBtn.IsEnabled,
            "panel command conflict keeps recording for another attempt");
        await PackChecks.Render(content,542,625,Path.Combine(root,"conflict.png"));
        AcceptChord(PanelShortcut.Of(ModifierKeys.None,Key.K));
        Check(recording && !SaveBtn.IsEnabled && Selected==a, "reject unmodified text input without changing choice");
        AcceptChord(PanelShortcut.Of(ModifierKeys.None,Key.Escape));
        Check(!recording && !captureTimer.IsEnabled && SaveBtn.IsEnabled && Selected==a && !ShortcutEdited,
            "escape restores selection without saving");
        ToggleRecording(this,new RoutedEventArgs());
        OnDeactivated(EventArgs.Empty);
        Check(!recording && !captureTimer.IsEnabled && Selected==a, "losing focus cancels capture");
        var interval=captureTimer.Interval;
        captureTimer.Interval=TimeSpan.FromMilliseconds(40);
        ToggleRecording(this,new RoutedEventArgs());
        await Task.Delay(135);
        captureTimer.Interval=interval;
        Check(interval.TotalSeconds==15 && !recording && !captureTimer.IsEnabled && Selected==a &&
            !ShortcutEdited, "bounded recording timeout restores the previous choice");
        RecordForCheck(a);
        Check(!recording && Selected==a && SaveBtn.IsEnabled, "same chord can be re-recorded");
        RestoreShortcut(this,new RoutedEventArgs());
        RecordForCheck(b);
        Check(!recording && ShortcutEdited && Selected==b && custom==b && SaveBtn.IsEnabled &&
              RestoreBtn.Visibility==Visibility.Visible, "custom shortcut appears in drop-down");
        Check(store.Read().PreferredShortcut==a && competitor.Probe(a)!=null && competitor.Probe(b)==null,
            "no side effects before Save");
        Shortcut.SelectedIndex=6;
        Check(Selected.TrayOnly && custom==b && SaveBtn.IsEnabled,"switch to preset while retaining last recording");
        RestoreShortcut(this,new RoutedEventArgs());
        Check(Selected==a && !ShortcutEdited && custom==a, "restore cancels all draft edits");
        RecordForCheck(b);
        Check(competitor.Change(b,()=>true)==null && !TrySave() && Selected==b &&
              store.Read().PreferredShortcut==a && competitor.Probe(a)!=null && ShortcutHint.Text.Length>0,
              "late collision keeps dialog open and preferences unchanged");
        Check(competitor.Change(default,()=>true)==null && TrySave() && store.Read().PreferredShortcut==b &&
              competitor.Probe(a)==null && competitor.Probe(b)!=null, "save can be retried once shortcut is free");
        await PackChecks.Render(content,542,625,Path.Combine(root,"saved.png"));

        var preview = new SettingsWindow(new Profile(),"data");
        preview.RecordForCheck(PanelShortcut.Of(ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift, Key.K));
        var area=preview.ShortcutArea;
        ((Panel)area.Parent).Children.Remove(area);
        var box=new Border{Padding=new Thickness(20,14,20,12), Background=preview.Background,Child=area};
        box.SetValue(System.Windows.Documents.TextElement.FontFamilyProperty, FontFamily);
        box.SetValue(System.Windows.Documents.TextElement.FontSizeProperty, FontSize);
        box.SetValue(System.Windows.Documents.TextElement.ForegroundProperty, Foreground);
        await PackChecks.Render(box,548,138,Path.Combine(root,"shortcut-example.png"));
        preview.Close();
    }

    internal void VerifyFailedSave(PanelShortcut next)
    {
        RecordForCheck(next);
        Check(!TrySave() && ShortcutHint.Text.Contains("保存失败") && SaveBtn.IsEnabled,
            "storage failure is shown, settings can be retried");
    }
}
#endif
