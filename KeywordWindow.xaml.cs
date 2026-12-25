using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Kiku;

public partial class KeywordWindow : Window
{
    readonly Func<string, bool> persist;
    internal KeywordWindow(Sticker sticker, string current, Func<string, bool> persist)
    {
        this.persist = persist;
        InitializeComponent();
        Caption.Text = sticker.Caption;
        Caption.ToolTip = System.IO.Path.GetFileName(sticker.Path);
        SeriesName.Text = sticker.Source + (sticker.Gif ? "   ·   GIF" : "");
        Picture.Source = Previews.Read(sticker.Path);
        Words.MaxLength = Math.Max(current.Length, Keywords.MaxLength);
        Words.Text = current;
        UpdateTags();
        ContentRendered += (_, _) => { Words.Focus(); Words.CaretIndex = Words.Text.Length; };
    }

    void UpdateTags()
    {
        string[] words = Keywords.Split(Words.Text);
        Example.Visibility = Words.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Clear.IsEnabled = Words.Text.Length > 0;
        WordCount.Text = $"{words.Length} 个";
        Problem.Visibility = Visibility.Collapsed;
        Tags.Children.Clear();
        foreach (var value in words)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new TextBlock { Text = value, MaxWidth = 272, TextTrimming = TextTrimming.CharacterEllipsis });
            content.Children.Add(new TextBlock { Text = "\uE711", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 9, Margin = new Thickness(7, 0, 0, 0) });
            var chip = new Button
            {
                Content = content, ToolTip = "移除「" + value + "」", Padding = new Thickness(9, 3, 9, 3),
                Margin = new Thickness(0, 0, 6, 5), Background = SeriesTile.ColorOf("#FCEBF0"),
                Foreground = (Brush)FindResource("Berry"), FontSize = 12, Focusable = true
            };
            System.Windows.Automation.AutomationProperties.SetName(chip, "移除关键词 " + value);
            chip.Click += (_, _) =>
            {
                Words.Text = string.Join(" ", words.Where(word => !Profile.Case.Equals(word, value)));
                Words.Focus();
                Words.CaretIndex = Words.Text.Length;
            };
            Tags.Children.Add(chip);
        }
    }

    void Changed(object sender, TextChangedEventArgs e) { if (Tags != null) UpdateTags(); }
    void ClearClick(object sender, RoutedEventArgs e) { Words.Clear(); Words.Focus(); }
    void SaveClick(object sender, RoutedEventArgs e)
    {
        if (persist(Keywords.Normalize(Words.Text))) DialogResult = true;
        else
        {
            Problem.Text = "未能写入关键词，请检查「数据」目录的权限后重试。";
            Problem.Visibility = Visibility.Visible;
        }
    }
}
