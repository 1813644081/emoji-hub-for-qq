using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Kiku;

public partial class SettingsWindow
{
    readonly DispatcherTimer captureTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    PanelShortcut? custom, originalCustom;
    int originalIndex;
    bool recording, selecting;
    Hotkeys? bindings;
    ShortcutCapture? capture;
    Func<SettingsWindow, string?>? saveSettings;
    internal bool ShortcutEdited { get; private set; }
    PanelShortcut Selected => Shortcut.SelectedIndex == Hotkeys.Custom
        ? custom!.Value : Hotkeys.Options[Shortcut.SelectedIndex];

    void InitializeShortcut(Profile profile, Hotkeys? keys, Func<SettingsWindow, string?>? save)
    {
        bindings = keys;
        saveSettings = save;
        originalIndex = profile.Hotkey;
        originalCustom = profile.CustomHotkey;
        RestoreShortcut(this, new RoutedEventArgs());
        captureTimer.Tick += (_, _) => CancelRecording();
        PreviewKeyDown += RecordingKey;
        PreviewKeyUp += (_, e) =>
        {
            if (!recording || capture?.Pending == true || !CaptureText.Text.EndsWith('…')) return;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (PanelShortcut.IsModifier(key))
                CaptureText.Text = Keyboard.Modifiers == ModifierKeys.None ? "请按下组合键" :
                    PanelShortcut.Format(Keyboard.Modifiers, "…");
        };
        PreviewMouseDown += (_, _) => { if (!RecordBtn.IsMouseOver) CancelRecording(); };
        Deactivated += (_, _) => CancelRecording();
        Closed += (_, _) => StopRecording();
    }

    void SelectShortcut(int index)
    {
        selecting = true;
        var choices = Hotkeys.Options.Select(k => k.Text).ToList();
        if (custom.HasValue) choices.Add("自定义 · " + custom.Value.Text);
        Shortcut.ItemsSource = choices;
        Shortcut.SelectedIndex = index;
        selecting = false;
    }

    void RestoreShortcut(object sender, RoutedEventArgs e)
    {
        StopRecording();
        custom = originalCustom;
        ShortcutEdited = false;
        SelectShortcut(originalIndex);
        ShowSelection();
    }

    void Hint(string text, string color, bool allowSave)
    {
        ShortcutHint.Text = text;
        ShortcutHint.Foreground = (Brush)FindResource(color);
        SaveBtn.IsEnabled = allowSave;
        SaveBtn.Opacity = allowSave ? 1 : .45;
        RestoreBtn.Visibility = !recording && ShortcutEdited ? Visibility.Visible : Visibility.Collapsed;
    }

    string? CheckChord(PanelShortcut chord) => bindings == null ? chord.Problem() : bindings.Probe(chord);

    void ShowSelection()
    {
        var next = Selected;
        Shortcut.ToolTip = next.Text;
        if (!ShortcutEdited)
        {
            if (bindings != null && bindings.Active != next)
                Hint(next.Text + " 已被占用，" + (bindings.Active.TrayOnly ? "当前只能从托盘打开。" :
                    "当前使用 " + bindings.Active.Text + "。"), "Berry", true);
            else Hint(next.TrayOnly ? "单击托盘图标打开面板。" : "可选择预设，也可以录制自己的组合键。", "Muted", true);
            return;
        }
        var problem = CheckChord(next);
        if (problem != null) Hint(problem + " 请更换或撤销更改。", "Berry", false);
        else Hint(next.TrayOnly ? "保存后只用托盘图标打开面板。" : "快捷键可用，保存设置后生效。", "Teal", true);
    }

    void ShortcutChanged(object sender, SelectionChangedEventArgs e)
    {
        if (selecting || Shortcut.SelectedIndex < 0) return;
        ShortcutEdited = true;
        ShowSelection();
    }

    void ToggleRecording(object sender, RoutedEventArgs e)
    {
        if (recording) { CancelRecording(); return; }
        recording = true;
        Shortcut.Visibility = Visibility.Hidden;
        CaptureBorder.Visibility = Visibility.Visible;
        CaptureText.Text = "请按下组合键";
        RecordBtn.Content = "取消录制";
        RecordBtn.Focus();
        RestartCapture();
        if (capture is { Available: false })
            Hint("当前只能录制 Windows 传给此窗口的按键。按 Esc 取消。", "Berry", false);
        else Hint("按住 Ctrl 或 Alt，再按一个键。也支持 Shift 加功能键。按 Esc 取消。", "Muted", false);
    }

    void RestartCapture()
    {
        captureTimer.Stop();
        capture?.Dispose();
        // Unshown verification windows exercise the same state machine without native input.
        capture = IsActive ? new ShortcutCapture(this, AcceptChord) : null;
        captureTimer.Start();
    }

    void StopRecording()
    {
        recording = false;
        captureTimer.Stop();
        capture?.Dispose();
        capture = null;
        CaptureBorder.Visibility = Visibility.Collapsed;
        Shortcut.Visibility = Visibility.Visible;
        RecordBtn.Content = "录制快捷键";
    }

    void CancelRecording()
    {
        if (!recording) return;
        StopRecording();
        ShowSelection();
    }

    void RecordingKey(object sender, KeyEventArgs e)
    {
        if (!recording) return;
        e.Handled = true;
        if (e.IsRepeat) return;
        var key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            Key.DeadCharProcessed => e.DeadCharProcessedKey,
            _ => e.Key
        };
        if (key == Key.Escape) { CancelRecording(); return; }
        if (capture?.Pending == true) return;
        if (PanelShortcut.IsModifier(key))
        {
            CaptureText.Text = PanelShortcut.Format(Keyboard.Modifiers, "…");
            return;
        }
        // WPF also handles unmodified keys and keyboard layouts where capture is unavailable.
        AcceptChord(PanelShortcut.Of(Keyboard.Modifiers, key));
    }

    void AcceptChord(PanelShortcut chord)
    {
        if (!recording) return;
        if (chord.KeyCode == 0x1b) { CancelRecording(); return; }
        var error = chord.TrayOnly ? "请先按住修饰键。" : CheckChord(chord);
        if (error != null)
        {
            CaptureText.Text = chord.TrayOnly ? "请按下组合键" : chord.Text;
            Hint(error + "可直接重试，按 Esc 取消。", "Berry", false);
            RestartCapture();
            return;
        }
        StopRecording();
        int preset = Array.IndexOf(Hotkeys.Options, chord);
        if (preset < 0) custom = chord;
        SelectShortcut(preset < 0 ? Hotkeys.Custom : preset);
        ShortcutEdited = true;
        ShowSelection();
    }

    bool TrySave()
    {
        if (recording || !SaveBtn.IsEnabled) return false;
        // Saving reserves the chord again. A different app might have
        // registered it after the preview check.
        if (saveSettings?.Invoke(this) is string problem)
        {
            Hint(problem, "Berry", true);
            ShortcutHint.BringIntoView();
            return false;
        }
        return true;
    }
}
