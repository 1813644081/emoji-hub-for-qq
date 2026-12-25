using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Kiku;

internal sealed record SeriesDialog(string Data, Profile Profile, IReadOnlyList<Series> Groups,
    Series? Current = null, Series? Edit = null, Series? Preferred = null, CoverImage? Incoming = null,
    int Count = 0, CoverImage? SuggestedCover = null);

public partial class SeriesWindow : Window
{
    readonly SeriesDialog model;
    readonly Func<SeriesRequest, Task<SeriesResult>> commit;
    readonly CancellationTokenSource lifetime = new();
    readonly List<DestinationRow> choices;
    CoverImage? replacement;
    BitmapSource? original;
    bool changing, working, closed;
    bool Picking => model.Incoming != null && !changing;
    internal SeriesResult? Result { get; private set; }

    internal SeriesWindow(SeriesDialog model, Func<SeriesRequest, Task<SeriesResult>> commit)
    {
        this.model = model;
        this.commit = commit;
        choices = model.Incoming == null ? [] : DestinationRow.Create(model.Groups, model.Profile,
            model.Current?.Id, model.Preferred?.Id, lifetime.Token);
        InitializeComponent();
        Height = Math.Max(MinHeight, Math.Min(Height, SystemParameters.WorkArea.Height - 20));
        Width = Math.Max(MinWidth, Math.Min(Width, SystemParameters.WorkArea.Width - 20));
        Closed += (_, _) => Stop();
        ContentRendered += (_, _) => FocusField();
        if (model.Incoming != null)
        {
            original = model.Incoming.Thumbnail;
            Sample.Source = original;
            HeaderSymbol.Visibility = Visibility.Collapsed;
            HeaderBadge.Background = SeriesTile.ColorOf("#F2F4F7");
            FilterList();
            ShowPicker();
        }
        else
        {
            if (model.Edit is { } group)
            {
                NameBox.Text = group.Name;
                TagsBox.Text = model.Profile.SeriesKeywords.GetValueOrDefault(group.Id, "");
                Pinned.IsChecked = model.Profile.PinnedSeries.Contains(group.Id, Profile.Case);
                _ = OriginalCover(group, lifetime.Token);
            }
            replacement = model.SuggestedCover;
            ShowEditor();
        }
    }

    void Stop()
    {
        if (closed) return;
        closed = true;
        lifetime.Cancel();
        lifetime.Dispose();
    }

    async Task OriginalCover(Series group, CancellationToken token)
    {
        try
        {
            foreach (string candidate in group.Icons)
            {
                var value = await Previews.Load(candidate, token);
                if (closed || token.IsCancellationRequested) return;
                if (value == null) continue;
                original = value;
                DisplayCover();
                return;
            }
        }
        catch (OperationCanceledException) { }
    }

    void FocusField()
    {
        var box = Picking ? FilterBox : NameBox;
        box.Focus();
        Keyboard.Focus(box);
        box.SelectAll();
    }

    void ShowPicker()
    {
        changing = false;
        Title = "保存表情";
        Heading.Text = "保存到哪个系列？";
        Subtitle.Text = $"{model.Count:N0} 张表情   ·   仅在所选系列内检查重复";
        Picker.Visibility = Visibility.Visible;
        Editor.Visibility = Visibility.Collapsed;
        Error(null);
        CancelButton.Content = "取消";
        Confirm.Content = "保存表情";
        UpdateFooter();
    }

    void FilterList()
    {
        if (Destinations == null) return;
        var tokens = Keywords.Query(FilterBox.Text);
        SearchHint.Visibility = FilterBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Clear.Visibility = FilterBox.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        var shown = tokens.Length == 0 ? choices :
            choices.Where(r => tokens.All(t => r.Search.Contains(t, StringComparison.Ordinal))).ToList();
        Destinations.ItemsSource = shown;
        Destinations.SelectedIndex = shown.Count > 0 ? 0 : -1;
        NoResult.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (shown.Count > 0) Destinations.ScrollIntoView(shown[0]);
        Error(null);
        UpdateFooter();
    }

    void FindChanged(object sender, TextChangedEventArgs e) => FilterList();

    void ClearSearch(object sender, RoutedEventArgs e)
    {
        FilterBox.Clear();
        FilterBox.Focus();
    }

    void SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Confirm == null) return;
        Error(null);
        UpdateFooter();
    }

    void DoubleClickChoice(object sender, MouseButtonEventArgs e)
    {
        if (!Picking || working || e.ChangedButton != MouseButton.Left ||
            e.OriginalSource is not DependencyObject d ||
            ItemsControl.ContainerFromElement(Destinations, d) is not ListBoxItem { IsSelected: true }) return;
        e.Handled = true;
        _ = Submit();
    }

    void UpdateFooter()
    {
        if (Confirm == null || working) return;
        if (Picking)
        {
            var item = Destinations.SelectedItem as DestinationRow;
            Selection.Text = item?.Name ?? "请选择一个系列";
            Selection.ToolTip = item?.Tip;
            Confirm.IsEnabled = item != null;
        }
        else
        {
            Selection.Text = model.Incoming != null ? $"待保存 {model.Count:N0} 张" :
                model.Edit == null ? "可稍后添加表情" : $"共 {model.Edit.Pictures.Count:N0} 张表情";
            Selection.ToolTip = null;
            Confirm.IsEnabled = !string.IsNullOrWhiteSpace(NameBox.Text);
        }
    }

    void ShowEditor()
    {
        changing = true;
        Title = Heading.Text = model.Edit == null ? "新建系列" : "编辑系列";
        HeaderSymbol.Text = model.Edit == null ? "\uE710" : "\uE70F";
        Subtitle.Text = model.Incoming != null ? $"创建后将 {model.Count:N0} 张表情保存到新系列" :
            model.Edit == null ? "设置名称和封面，稍后也可以修改" :
            model.Edit.InData ? "修改名称会同步重命名文件夹，保留收藏和关键词" :
            "仅修改显示名称。更换封面会更新原目录的 preview 图片。";
        Subtitle.ToolTip = Subtitle.Text;
        Picker.Visibility = Visibility.Collapsed;
        Editor.Visibility = Visibility.Visible;
        CancelButton.Content = model.Incoming == null ? "取消" : "返回";
        Confirm.Content = model.Incoming != null ? "新建并保存" : model.Edit == null ? "创建系列" : "保存修改";
        Error(null);
        DisplayCover();
        ShowPath();
        UpdateFooter();
    }

    void NewSeries(object sender, RoutedEventArgs e)
    {
        if (working || !Picking) return;
        if ((sender == UseFilterName || string.IsNullOrWhiteSpace(NameBox.Text)) && !string.IsNullOrWhiteSpace(FilterBox.Text))
            NameBox.Text = FilterBox.Text.Trim();
        ShowEditor();
        FocusField();
    }

    void NameChanged(object sender, TextChangedEventArgs e)
    {
        if (CoverView == null || Confirm == null) return;
        Error(null);
        ShowPath();
        DisplayCover();
        UpdateFooter();
    }

    void TagsChanged(object sender, TextChangedEventArgs e)
    {
        TagsHint.Visibility = TagsBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void ShowPath()
    {
        string name = NameBox.Text.Trim();
        NameHint.Visibility = NameBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        PathNote.Text = model.Edit is { InData: false } extra ? extra.Folder :
            name.Length > 0 ? @"data\" + name + @"\emotion" : "新系列将保存在程序旁的 data 文件夹";
        PathNote.ToolTip = PathNote.Text;
    }

    void DisplayCover()
    {
        string name = NameBox.Text.Trim();
        CoverView.Source = replacement?.Thumbnail ?? original;
        CoverInitial.Visibility = CoverView.Source == null ? Visibility.Visible : Visibility.Collapsed;
        CoverInitial.Text = name.Length > 0 ? StringInfo.GetNextTextElement(name) : "+";
        RevertButton.Visibility = replacement == null ? Visibility.Collapsed : Visibility.Visible;
        FirstButton.Visibility = model.Edit is { Pictures.Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        CoverHint.Text = replacement != null ? model.Edit is { Covers.Count: > 0 } ?
            "保存后会自动备份原封面。" : "已选择新封面，保存后生效。" :
            model.Incoming != null ? "默认用第一张表情。也可把其他图片拖到这里。" :
            model.Edit == null || original == null ? "可拖入图片。留空时使用第一张表情。" :
            "显示在底栏和系列列表中。也可拖入图片更换。";
    }

    void RevertCover(object sender, RoutedEventArgs e)
    {
        replacement = null;
        Error(null);
        DisplayCover();
    }

    void BrowseCover(object sender, RoutedEventArgs e)
    {
        if (working) return;
        var choose = new OpenFileDialog
        {
            Title = "选择系列封面",
            Filter = "常用图片|*.png;*.gif;*.jpg;*.jpeg;*.webp;*.bmp;*.tif;*.tiff;*.ico;*.avif;*.heic;*.apng|所有文件|*.*",
            CheckFileExists = true,
            DereferenceLinks = false
        };
        if (model.Edit is { } g && Directory.Exists(g.ContentPath)) choose.InitialDirectory = g.ContentPath;
        if (choose.ShowDialog(this) == true) _ = ReadCover(() => CoverImage.Read(choose.FileName));
    }

    void UseFirst(object sender, RoutedEventArgs e)
    {
        if (model.Edit?.Pictures.FirstOrDefault() is { } first) _ = ReadCover(() => CoverImage.Read(first.Path));
    }

    void OverCover(object sender, DragEventArgs e)
    {
        bool ok = !working && (e.AllowedEffects & DragDropEffects.Copy) != 0 && PictureTransfer.CanTake(e.Data);
        e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        if (ok) CoverCard.BorderBrush = (Brush)FindResource("Berry");
    }
    void LeftCover(object sender, DragEventArgs e) => CoverCard.BorderBrush = (Brush)FindResource("Line");

    void DropCover(object sender, DragEventArgs e)
    {
        LeftCover(sender, e);
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (working || (e.AllowedEffects & DragDropEffects.Copy) == 0 || !PictureTransfer.CanTake(e.Data)) return;
        try
        {
            var input = PictureTransfer.Capture(e.Data);
            if (input.Pictures.Count != 1)
            {
                input.Dispose();
                Error("请只拖入一张可用的封面图片。");
                return;
            }
            e.Effects = DragDropEffects.Copy;
            _ = ReadCover(() => { using (input) return CoverImage.First(input); });
        }
        catch (Exception) { Error("未能读取封面，请另选图片。"); }
    }

    async Task ReadCover(Func<CoverImage> read)
    {
        if (working) return;
        Busy(true, "正在读取封面…");
        try
        {
            replacement = await Task.Run(read);
            DisplayCover();
        }
        catch (Exception ex) { Fail(ex); }
        finally { Busy(false); }
    }

    void Error(string? text)
    {
        ErrorLine.Text = text ?? "";
        ErrorLine.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    void Fail(Exception ex) => Error(ex switch
    {
        InvalidDataException => ex.Message,
        UnauthorizedAccessException => "无法写入这个文件夹，请检查权限后重试。",
        PathTooLongException => "路径太长，请缩短名称后重试。",
        IOException => ex.Message,
        _ => "未能完成操作，请检查图片、文件夹名称和可用空间。"
    });

    void Busy(bool value, string message = "")
    {
        working = value;
        Editor.IsEnabled = Picker.IsEnabled = CancelButton.IsEnabled = !value;
        if (value)
        {
            Error(null);
            Selection.Text = message;
            Confirm.IsEnabled = false;
        }
        else UpdateFooter();
    }

    SeriesRequest Request()
    {
        if (Picking)
        {
            var row = Destinations.SelectedItem as DestinationRow ??
                throw new InvalidDataException("请选择要保存到的系列。");
            return SeriesRequest.Collect(row.Source, model.Profile);
        }
        var name = SeriesFiles.ValidName(NameBox.Text);
        if (model.Edit?.Name != name && model.Groups.Any(g => g != model.Edit && Profile.Case.Equals(g.Name, name)))
            throw new InvalidDataException("系列名称已存在，请换个名称。");
        return new(model.Edit, name, TagsBox.Text, Pinned.IsChecked == true, replacement);
    }

    void ConfirmSave(object sender, RoutedEventArgs e) => _ = Submit();

    async Task Submit()
    {
        if (working || !Confirm.IsEnabled || closed) return;
        try
        {
            var request = Request();
            Busy(true, "正在保存…");
            Result = await commit(request);
            working = false;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            Busy(false);
            Fail(ex);
        }
    }

    void Back()
    {
        if (working) return;
        if (model.Incoming != null && changing)
        {
            ShowPicker();
            FocusField();
        }
        else DialogResult = false;
    }

    void WindowKey(object sender, KeyEventArgs e)
    {
        if (working || e.Key is Key.ImeProcessed or Key.DeadCharProcessed) return;
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Back();
        }
        else if (Picking && Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.N)
        {
            e.Handled = true;
            NewSeries(this, e);
        }
        else if (Picking && FilterBox.IsKeyboardFocusWithin && e.Key is Key.Down or Key.Up && Destinations.Items.Count > 0)
        {
            e.Handled = true;
            Destinations.SelectedIndex = Math.Clamp(Destinations.SelectedIndex + (e.Key == Key.Down ? 1 : -1),
                0, Destinations.Items.Count - 1);
            Destinations.ScrollIntoView(Destinations.SelectedItem);
        }
    }
    void Cancel(object sender, RoutedEventArgs e) => Back();
    void BeforeClose(object? sender, CancelEventArgs e) { if (working) e.Cancel = true; }
}
