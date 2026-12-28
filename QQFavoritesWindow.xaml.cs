using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using Microsoft.Win32;

namespace Kiku;

public partial class QQFavoritesWindow : Window
{
    sealed record Option(string Path, string Title);
    readonly Profile profile;
    readonly string data;
    internal string? Folder => (Accounts.SelectedItem as Option)?.Path;
    internal bool Automatic => Auto.IsChecked == true;

    internal QQFavoritesWindow(Profile profile, string data, IReadOnlyList<string> paths, string? hotkey)
    {
        this.profile = profile;
        this.data = data;
        InitializeComponent();
        var area = SystemParameters.WorkArea;
        Width = Math.Clamp(area.Width - 12, MinWidth, Width);
        Height = Math.Clamp(area.Height - 12, MinHeight, Height);
        Instructions.Text = hotkey == null
            ? "滚动快捷键已被占用。请在 QQ 的收藏面板里从上往下翻，加载后点「导入 QQ 收藏」。"
            : "打开 QQ 的收藏面板，将鼠标停在第一排表情上，按 " + hotkey +
              " 启动向下滚动。移开鼠标或再按一次即停止，随后自动导入。";
        Auto.IsChecked = profile.AutoImportQQ;
        AddPaths(paths, QQFavorites.DefaultFolder(profile, paths));
    }

    void AddPaths(IReadOnlyList<string> paths, string? preferred)
    {
        foreach (string path in paths)
        {
            if (Accounts.Items.Cast<Option>().Any(o => Profile.Case.Equals(o.Path, path))) continue;
            Accounts.Items.Add(new Option(path, QQFavorites.Label(path) + "   ·   本机 " + QQFavorites.Count(path) + " 项"));
        }
        Accounts.SelectedItem = Accounts.Items.Cast<Option>().FirstOrDefault(o => Profile.Case.Equals(o.Path, preferred));
        Problem.Visibility = Visibility.Collapsed;
        UpdateSummary();
    }

    void AccountChanged(object sender, RoutedEventArgs e) => UpdateSummary();
    void AutoChanged(object sender, RoutedEventArgs e) => UpdateSummary();

    void UpdateSummary()
    {
        if (Confirm == null) return;
        Problem.Visibility = Visibility.Collapsed;
        if (Folder is string path)
        {
            var origin = new DirectoryInfo(path);
            Location.Text = "原图位置    …\\" + origin.Parent!.Name + "\\" + origin.Name;
            Location.ToolTip = path;
            try
            {
                var link = QQFavorites.Link(profile, data, path);
                Destination.Text = $"导入到「{link.Name}」   ·   已记录 {link.Imported.Count} 张";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Destination.Text = "无法读取表情库，请检查 data 目录权限。";
                Confirm.IsEnabled = false;
                return;
            }
        }
        else
        {
            Location.ToolTip = null;
            Location.Text = Accounts.Items.Count > 0 ? "请选择要导入的账号，后续将记住这次选择。" :
                "请先在 Windows QQ 中打开收藏。若修改过存储位置，请选账号文件夹或 personal_emoji 下的 Ori。";
            Destination.Text = "";
        }
        bool disableOnly = Folder == null && profile.AutoImportQQ && !Automatic;
        Confirm.Content = disableOnly ? "关闭自动导入" : "保存并导入";
        Confirm.IsEnabled = Folder != null || disableOnly;
    }

    void Browse(object sender, RoutedEventArgs e)
    {
        var choose = new OpenFolderDialog { Title = "选择 QQ 账号文件夹或 personal_emoji 下的 Ori", Multiselect = false };
        if (choose.ShowDialog(this) != true) return;
        var paths = QQFavorites.Discover([choose.FolderName]);
        if (paths.Count == 0)
        {
            Accounts.SelectedIndex = -1;
            Problem.Text = "这里没有 QQ 个人表情原图。请选 personal_emoji 下的 Ori，不能选 Thumb 或聊天图片目录。";
            Problem.Visibility = Visibility.Visible;
            Confirm.IsEnabled = false;
            return;
        }
        AddPaths(paths, paths.Count == 1 ? paths[0] : null);
    }

    void Accept(object sender, RoutedEventArgs args)
    {
        if (Confirm.IsEnabled) DialogResult = true;
    }
}
