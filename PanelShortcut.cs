using System.Collections.Generic;
using System.Windows.Input;

namespace Kiku;

// Store the shortcut as Windows modifier flags and a virtual key,
// independently of the translated labels shown in the combo box.
internal readonly record struct PanelShortcut(ModifierKeys Modifiers, int KeyCode)
{
    internal bool TrayOnly => Modifiers == ModifierKeys.None && KeyCode == 0;
    internal static PanelShortcut Of(ModifierKeys modifiers, Key key) =>
        new(modifiers, KeyInterop.VirtualKeyFromKey(key));

    internal static bool IsModifier(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt
        or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;

    internal static string Format(ModifierKeys modifiers, string mainKey)
    {
        var parts = new List<string>(4);
        if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(mainKey);
        return string.Join(" + ", parts);
    }

    internal string Text => TrayOnly ? "只用托盘图标" : Format(Modifiers, KeyName(KeyInterop.KeyFromVirtualKey(KeyCode)));

    static string KeyName(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((int)key - (int)Key.D0).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => "Num " + ((int)key - (int)Key.NumPad0),
        Key.Space => "Space", Key.Back => "Backspace", Key.Return => "Enter",
        Key.Prior => "Page Up", Key.Next => "Page Down",
        Key.Multiply => "Num *", Key.Add => "Num +", Key.Subtract => "Num -",
        Key.Decimal => "Num .", Key.Divide => "Num /",
        Key.OemComma => ",", Key.OemPeriod => ".", Key.OemPlus => "=", Key.OemMinus => "-",
        Key.Oem1 => ";", Key.Oem2 => "/", Key.Oem3 => "\u0060", Key.Oem4 => "[",
        Key.Oem5 => "\\", Key.Oem6 => "]", Key.Oem7 => "'", Key.Oem102 => "OEM 102",
        _ => key.ToString()
    };

    // RegisterHotKey cannot detect editor commands or our own panel shortcuts.
    internal string? Problem()
    {
        if (TrayOnly) return null;
        const ModifierKeys ctrl = ModifierKeys.Control, alt = ModifierKeys.Alt, shift = ModifierKeys.Shift;
        if ((Modifiers & ~(ctrl | alt | shift)) != 0) return "Win 组合键由系统保留，请换用 Ctrl、Alt 或 Shift。";
        if (KeyCode is < 1 or > 254) return "无法识别这个按键。";
        Key key = KeyInterop.KeyFromVirtualKey(KeyCode);
        if (key == Key.F12 || key == Key.PrintScreen || key == Key.Escape ||
            (Modifiers.HasFlag(alt) && key is Key.Tab or Key.F4) ||
            (Modifiers == alt && key == Key.Space) ||
            (Modifiers.HasFlag(ctrl | alt) && key == Key.Delete))
            return "这是系统保留组合，请换一组按键。";
        if (Modifiers == ModifierKeys.None || IsModifier(key))
            return "请同时按住 Ctrl、Alt 或 Shift，再按一个主键。";
        if (key is not (>= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9
            or >= Key.NumPad0 and <= Key.NumPad9 or >= Key.F1 and <= Key.F24
            or >= Key.Prior and <= Key.Down or Key.Insert or Key.Delete or Key.Back or Key.Tab
            or Key.Return or Key.Space or Key.Multiply or Key.Add or Key.Subtract or Key.Decimal or Key.Divide
            or Key.Oem1 or Key.OemPlus or Key.OemComma or Key.OemMinus or Key.OemPeriod
            or Key.Oem2 or Key.Oem3 or Key.Oem4 or Key.Oem5 or Key.Oem6 or Key.Oem7 or Key.Oem102))
            return "不支持这个主键，请试试字母、数字或功能键。";
        if (Modifiers == shift && key is not (>= Key.F1 and <= Key.F24))
            return "这个组合会影响正常输入，请加上 Ctrl 或 Alt。";
        if (Modifiers == (ctrl | shift) && key == Key.I) return "已用于「导入 QQ 收藏」。";
        if (Modifiers == (ctrl | shift) && key == Key.Tab) return "已用于切换系列。";
        if (Modifiers == ctrl) return key switch
        {
            Key.F => "已用于搜索表情。", Key.G => "已用于搜索系列。",
            Key.I or Key.E => "已用于导入或导出 ZIP。",
            Key.OemComma => "已用于打开设置。",
            Key.N or Key.O or Key.J or Key.D or Key.D1 or Key.D2 or Key.D3 or Key.Tab or Key.Home or Key.End
                => "和面板已有的快捷键冲突。",
            Key.C or Key.X or Key.V or Key.A or Key.Z or Key.Y or Key.Insert
                => "这是常用的编辑快捷键，请换一组按键。",
            _ => null
        };
        return null;
    }
}
