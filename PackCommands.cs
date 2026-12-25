using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Kiku;

public partial class PanelWindow
{
    int dragVersion;
    bool CanShare => started && !inDialog && !busy && !quitting;

    static bool HasFiles(IDataObject input)
    {
        try { return input.GetDataPresent(DataFormats.FileDrop, false); }
        catch (Exception) { return false; }
    }

    internal static string[] ZipDrops(IDataObject input)
    {
        try
        {
            if (input.GetDataPresent(DataFormats.FileDrop, false) &&
                input.GetData(DataFormats.FileDrop, false) is string[] paths && paths.Length != 0 &&
                paths.All(p => Path.IsPathFullyQualified(p) && Profile.Case.Equals(Path.GetExtension(p), ".zip")))
                return paths;
        }
        catch (Exception) { } // A drag source may disappear before releasing its data.
        return [];
    }

    void OverZip(object sender, DragEventArgs e)
    {
        if (!HasFiles(e.Data)) return;
        dragVersion++;
        bool copy = CanShare && (e.AllowedEffects & DragDropEffects.Copy) != 0 && ZipDrops(e.Data).Length > 0;
        e.Effects = copy ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        DropBanner.Visibility = copy ? Visibility.Visible : Visibility.Collapsed;
    }

    void LeaveZip(object sender, DragEventArgs e)
    {
        // Moving from one child control to another also raises DragLeave.
        int version = ++dragVersion;
        Dispatcher.InvokeAsync(() =>
        {
            if (version == dragVersion) DropBanner.Visibility = Visibility.Collapsed;
        }, DispatcherPriority.Background);
    }

    void DropZip(object sender, DragEventArgs e)
    {
        dragVersion++;
        DropBanner.Visibility = Visibility.Collapsed;
        if (!HasFiles(e.Data)) return;
        var files = ZipDrops(e.Data);
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (!CanShare || files.Length == 0 || (e.AllowedEffects & DragDropEffects.Copy) == 0) return;
        e.Effects = DragDropEffects.Copy;
        // Return control to Explorer before opening the modal preview.
        Dispatcher.InvokeAsync(() => _ = Share(true, files), DispatcherPriority.Background);
    }

    void ImportPacks(object sender, RoutedEventArgs e) => _ = Share(true);

    async Task Share(bool import, string[]? paths = null, Series? preferred = null)
    {
        if (!CanShare || testing) return;
        if (!import && loading) { Notice("正在读取系列，请稍后再试"); return; }
        inDialog = true;
        DropTarget();
        PackWindow? dialog = null;
        try
        {
            if (import && paths == null)
            {
                var choose = new OpenFileDialog
                {
                    Title = "选择要导入的表情包",
                    Filter = "ZIP 压缩包 (*.zip)|*.zip",
                    Multiselect = true,
                    CheckFileExists = true,
                    DereferenceLinks = false
                };
                if (choose.ShowDialog(this) != true) return;
                paths = choose.FileNames;
            }
            var current = preferred ?? (gallery || searching ? null : active);
            dialog = new PackWindow(data, paths, groups, current) { Owner = this };
            if (dialog.ShowDialog() == true && dialog.Installed.Length > 0)
                await ActivateImport(dialog.Installed, dialog.InstalledCount);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, import ? "无法导入表情包" : "无法导出表情包",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            if (dialog != null) await dialog.CleanUp();
            inDialog = false;
            FocusQuery(false);
        }
    }

    async Task ActivateImport(IReadOnlyList<string> names, int count)
    {
        fileTimer.Stop();
        await Reload(false);
        var first = groups.FirstOrDefault(g => Profile.Case.Equals(g.Id, "data/" + names[0]));
        if (first == null)
        {
            Notice("表情已保存，请按 F5 刷新", true);
            return;
        }
        ChooseSeries(first);
        Notice($"已导入 {names.Count} 个系列 · {count:N0} 张");
    }
}
