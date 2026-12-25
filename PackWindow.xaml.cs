using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace Kiku;

public partial class PackWindow : Window
{
    sealed class Choice(PackItem item, bool initial, Action changed, CancellationToken token) : INotifyPropertyChanged
    {
        public PackItem Item { get; } = item;
        public string Initial => StringInfo.GetNextTextElement(Item.Name);
        public string Detail => $"{Item.Count:N0} 张" +
            (Item.Name != Item.OriginalName ? $"   ·   同名，原名「{Item.OriginalName}」" :
             Item.Source is { InData: false } ? "   ·   额外文件夹" : "");
        public string Tip => Item.Name + "   ·   " + Detail +
            (Item.Source == null ? "" : "\n" + Item.Folder);
        public string Terms { get; } = Library.Fold(item.Name + " " + item.Terms);
        public event PropertyChangedEventHandler? PropertyChanged;
        bool selected = initial;
        public bool Selected
        {
            get => selected;
            set
            {
                if (selected == value) return;
                selected = value;
                PropertyChanged?.Invoke(this, new(nameof(Selected)));
                changed();
            }
        }

        bool requested;
        ImageSource? thumbnail;
        public Visibility Placeholder => thumbnail == null ? Visibility.Visible : Visibility.Collapsed;
        public ImageSource? Thumbnail
        {
            get
            {
                // Only realized rows request images. Binding to the row keeps recycled
                // controls from displaying a stale thumbnail after filtering.
                if (!requested) { requested = true; _ = LoadImage(); }
                return thumbnail;
            }
        }

        async Task LoadImage()
        {
            await Task.Yield();
            try
            {
                foreach (var file in Item.Icons)
                {
                    token.ThrowIfCancellationRequested();
                    var result = await Previews.Load(file, token);
                    if (token.IsCancellationRequested) return;
                    if (result == null) continue;
                    thumbnail = result;
                    PropertyChanged?.Invoke(this, new(nameof(Thumbnail)));
                    PropertyChanged?.Invoke(this, new(nameof(Placeholder)));
                    break;
                }
            }
            catch (OperationCanceledException) { }
        }
    }

    enum Page { Select, Busy, Saved, Error, Retry }
    readonly string data;
    readonly string[]? archives;
    readonly CancellationTokenSource thumbnails = new();
    PackImport? batch;
    List<Choice> choices = new(), visible = new();
    CancellationTokenSource? work;
    Page page;
    bool selectingAll;
    bool Importing => archives != null;
    string? exported;
    internal string[] Installed { get; private set; } = [];
    internal int InstalledCount { get; private set; }

    internal PackWindow(string data, string[]? archives, IReadOnlyList<Series> groups, Series? current)
    {
        this.data = data;
        this.archives = archives;
        InitializeComponent();
        Closed += (_, _) => { thumbnails.Cancel(); thumbnails.Dispose(); };
        Height = Math.Max(MinHeight, Math.Min(Height, SystemParameters.WorkArea.Height - 24));
        Title = Importing ? "导入表情包" : "导出表情包";
        Heading.Text = Importing ? "选择要导入的系列" : "选择要分享的系列";
        if (Importing)
        {
            Subtitle.Text = archives!.Length == 1 ? Path.GetFileName(archives[0]) : $"{archives.Length} 个 ZIP 压缩包";
            Subtitle.TextWrapping = TextWrapping.NoWrap;
            Subtitle.TextTrimming = TextTrimming.CharacterEllipsis;
            Subtitle.ToolTip = Subtitle.Text;
            ShowProgress("正在检查压缩包");
            ContentRendered += PrepareImport;
        }
        else
        {
            Arrow.Data = Geometry.Parse("M 12,15 V 2 M 6,8 L 12,2 L 18,8");
            Subtitle.Text = "封面和表情原图将一起保存到一个 ZIP 文件中。";
            if (groups.All(g => g.Pictures.Count == 0))
            {
                ShowProblem("暂无可导出的系列", "添加表情后再试。空系列不会被打包。", false);
                return;
            }
            var entries = PackExport.Choices(groups).OrderByDescending(p => p.Source == current).ToArray();
            Present(entries, current);
        }
    }

    async void PrepareImport(object? sender, EventArgs e)
    {
        ContentRendered -= PrepareImport;
        await Run("正在检查压缩包",
            async (progress, token) =>
                batch = await Task.Run(() => PackImport.Prepare(data, archives!, progress, token), token),
            () => Present(batch!.Items, null));
    }

    internal Task CleanUp() => batch == null ? Task.CompletedTask : Task.Run(batch.Dispose);

    void Present(IReadOnlyList<PackItem> entries, Series? current)
    {
        choices = entries.Select(item => new Choice(item, Importing || item.Source == current, UpdateCount, thumbnails.Token)).ToList();
        if (choices.Count == 1) choices[0].Selected = true;
        int renamed = entries.Count(p => p.Name != p.OriginalName);
        var notes = new List<string>();
        if (Importing)
        {
            notes.Add(renamed == 0 ? "导入到 data，同名系列会自动编号。" : $"已为 {renamed} 个同名系列加上编号，保留原系列。");
            if (batch is { Skipped: > 0 }) notes.Add($"已跳过 {batch.Skipped} 个非表情或不可读的文件。");
            if (batch is { UnusedArchives: > 0 }) notes.Add($"有 {batch.UnusedArchives} 个压缩包没有可用表情。");
        }
        else
        {
            notes.Add("保留原文件名和 GIF 动画。收藏、关键词和使用记录不会导出。");
            if (renamed != 0) notes.Add("同名系列在 ZIP 中会自动编号。");
        }
        Advisory.Text = string.Join(" ", notes);
        ShowChoices();
    }

    void ShowChoices()
    {
        page = Page.Select;
        Summary.Visibility = Visibility.Collapsed;
        Picker.Visibility = Visibility.Visible;
        CancelBtn.Content = "取消";
        ConfirmBtn.Visibility = Visibility.Visible;
        ConfirmBtn.Content = Importing ? "导入所选" : "导出 ZIP…";
        Filter();
        SearchPack.Focus();
    }

    void SearchChanged(object sender, TextChangedEventArgs e) => Filter();

    void ClearFilter(object sender, RoutedEventArgs e)
    {
        SearchPack.Clear();
        SearchPack.Focus();
    }

    void Filter()
    {
        var tokens = Library.Fold(SearchPack.Text.Trim()).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        visible = tokens.Length == 0 ? choices : choices.Where(row => tokens.All(t => row.Terms.Contains(t))).ToList();
        Rows.ItemsSource = visible;
        if (visible.Count > 0) Rows.ScrollIntoView(visible[0]);
        Hint.Visibility = SearchPack.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ResetSearch.Visibility = SearchPack.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Nothing.Visibility = visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateCount();
    }

    void ToggleResults(object sender, RoutedEventArgs e)
    {
        bool select = visible.Any(c => !c.Selected);
        selectingAll = true;
        foreach (var row in visible) row.Selected = select;
        selectingAll = false;
        UpdateCount();
    }

    void UpdateCount()
    {
        if (selectingAll || page != Page.Select) return;
        int n = choices.Count(c => c.Selected);
        int images = choices.Where(c => c.Selected).Sum(c => c.Item.Count);
        SelectedCount.Text = n == 0 ? $"共 {choices.Count:N0} 个系列" : $"已选 {n:N0} 个系列  ·  {images:N0} 张";
        SelectedCount.ToolTip = SelectedCount.Text;
        bool all = visible.Count > 0 && visible.All(c => c.Selected);
        ToggleShown.Content = all ? "取消全选" : visible.Count == choices.Count ? "全选" : "全选结果";
        ToggleShown.IsEnabled = visible.Count != 0;
        ConfirmBtn.IsEnabled = n != 0;
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (page == Page.Select && SearchPack.Text.Length != 0) ClearFilter(sender, e);
            else Close();
        }
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && page == Page.Select)
        {
            e.Handled = true;
            SearchPack.Focus();
            SearchPack.SelectAll();
        }
    }

    void CancelClick(object sender, RoutedEventArgs e) => Close();

    void OnClosingPack(object? sender, CancelEventArgs e)
    {
        if (work == null) return;
        e.Cancel = true;
        CancelBtn.IsEnabled = false;
        CancelBtn.Content = "正在取消…";
        work.Cancel();
    }

    async void ConfirmClick(object sender, RoutedEventArgs e)
    {
        if (page == Page.Saved)
        {
            try { Process.Start(new ProcessStartInfo(Path.GetDirectoryName(exported!)!) { UseShellExecute = true }); }
            catch (Exception) { SummaryText.Text = exported; }
            return;
        }
        if (page == Page.Retry) { ShowChoices(); return; }
        if (page != Page.Select) return;

        var selected = choices.Where(c => c.Selected).Select(c => c.Item).ToArray();
        if (selected.Length == 0) return;
        if (Importing)
        {
            await Run("正在导入系列",
                async (_, token) => Installed = await Task.Run(() => batch!.Commit(selected, token), token),
                () => { InstalledCount = selected.Sum(c => c.Count); DialogResult = true; });
            return;
        }

        var picker = new SaveFileDialog
        {
            Title = "保存表情包",
            Filter = "ZIP 压缩包 (*.zip)|*.zip",
            FileName = selected.Length == 1 ? selected[0].Name + ".zip" : $"表情合集（{selected.Length} 个系列）.zip",
            DefaultExt = ".zip",
            AddExtension = true,
            OverwritePrompt = true,
            CheckPathExists = true
        };
        try
        {
            if (picker.ShowDialog(this) != true) return;
            exported = picker.FileName;
            bool replace = File.Exists(exported);
            await Run("正在打包表情",
                (progress, token) => Task.Run(() => PackExport.Write(selected, exported, replace, progress, token), token),
                () => ShowSaved(selected));
        }
        catch (Exception ex) { ShowProblem("无法保存 ZIP", Explain(ex), true); }
    }

    async Task Run(string label, Func<IProgress<PackProgress>, CancellationToken, Task> action, Action success)
    {
        using var source = new CancellationTokenSource();
        work = source;
        ShowProgress(label);
        long last = 0;
        var progress = new Progress<PackProgress>(p =>
        {
            if (work != source || p.Total <= 0) return;
            long now = Environment.TickCount64;
            if (now - last < 50 && p.Done < p.Total) return;
            last = now;
            ProgressLine.IsIndeterminate = false;
            ProgressLine.Value = p.Done * 100d / p.Total;
            SummaryText.Text = p.Text;
            SelectedCount.Text = ProgressLine.Value.ToString("0") + "%";
        });
        try
        {
            await action(progress, source.Token);
            work = null;
            success();
        }
        catch (OperationCanceledException)
        {
            work = null;
            Close();
        }
        catch (Exception ex)
        {
            work = null;
            ShowProblem(Importing ? "无法导入表情包" : "无法导出表情包", Explain(ex), !Importing);
        }
        finally
        {
            work = null;
            CancelBtn.IsEnabled = true;
        }
    }

    static string Explain(Exception ex) => ex switch
    {
        UnauthorizedAccessException => "没有读写权限，请检查文件夹权限后重试。",
        FileNotFoundException or DirectoryNotFoundException => "文件或文件夹已被移动，请刷新并重新选择。",
        PathTooLongException => "文件路径太长，请缩短文件夹名或文件名。",
        NotSupportedException => "该 ZIP 的压缩方式暂不支持。请使用普通 ZIP 压缩。",
        InvalidDataException => "请检查 ZIP 内容和完整性。\n" + ex.Message,
        _ => ex.Message
    };

    void ShowProgress(string text)
    {
        page = Page.Busy;
        Picker.Visibility = Badge.Visibility = ConfirmBtn.Visibility = Visibility.Collapsed;
        Summary.Visibility = ProgressLine.Visibility = Visibility.Visible;
        ProgressLine.IsIndeterminate = true;
        SummaryTitle.Text = text;
        SummaryText.Text = SelectedCount.Text = "";
    }

    void ShowSaved(PackItem[] selected)
    {
        page = Page.Saved;
        ProgressLine.Visibility = Visibility.Collapsed;
        Badge.Visibility = ConfirmBtn.Visibility = Visibility.Visible;
        Badge.Background = SeriesTile.ColorOf("#E3F3EE");
        BadgeIcon.Foreground = (Brush)FindResource("Teal");
        BadgeIcon.Text = "\uE73E";
        SummaryTitle.Text = "表情包已保存";
        SummaryText.Text = $"{selected.Length} 个系列  ·  {selected.Sum(s => s.Count):N0} 张表情\n{exported}";
        SummaryText.ToolTip = exported;
        SelectedCount.Text = "";
        CancelBtn.Content = "完成";
        ConfirmBtn.Content = "打开文件夹";
        ConfirmBtn.IsEnabled = true;
    }

    void ShowProblem(string title, string reason, bool retry)
    {
        page = retry ? Page.Retry : Page.Error;
        Picker.Visibility = ProgressLine.Visibility = Visibility.Collapsed;
        Summary.Visibility = Badge.Visibility = Visibility.Visible;
        Badge.Background = SeriesTile.ColorOf("#FCEBF0");
        BadgeIcon.Foreground = (Brush)FindResource("Berry");
        BadgeIcon.Text = "\uE7BA";
        SummaryTitle.Text = title;
        SummaryText.Text = reason;
        SummaryText.ToolTip = reason;
        SelectedCount.Text = "";
        CancelBtn.Content = "关闭";
        ConfirmBtn.Content = "返回选择";
        ConfirmBtn.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;
        ConfirmBtn.IsEnabled = true;
    }
}
