using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Kiku;

public partial class PanelWindow
{
    void EditCurrent(object sender, RoutedEventArgs e)
    {
        if (active != null && !gallery && !searching) _ = SeriesDialogFlow(edit: active);
    }

    void AddImageFiles(Series? preferred = null)
    {
        if (!CanShare) return;
        DropTarget();
        inDialog = true;
        var dialog = new OpenFileDialog
        {
            Title = "添加表情图片",
            Filter = "表情图片|*.png;*.jpg;*.jpeg;*.gif;*.webp;*.bmp;*.ico;*.tif;*.tiff;*.heic;*.avif;*.apng|所有文件|*.*",
            CheckFileExists = true, Multiselect = true, DereferenceLinks = false
        };
        try { if (dialog.ShowDialog(this) != true) return; }
        finally { inDialog = false; }
        var input = new DataObject();
        input.SetData(DataFormats.FileDrop, dialog.FileNames);
        if (!AcceptPictures(input, preferred)) FriendMessage("请选择表情图片，ZIP 请单独导入。", true);
    }

    static Series? DestinationAt(DependencyObject? source)
    {
        while (source is Visual visual)
        {
            if (visual is SeriesTile tile) return tile.Group;
            source = VisualTreeHelper.GetParent(visual);
        }
        return null;
    }

    async Task SeriesDialogFlow(PictureOffer? offer = null, Series? edit = null,
        Series? preferred = null, string? suggested = null)
    {
        using (offer)
        {
            if (!CanShare) return;
            inDialog = busy = true;
            DropTarget();
            messageTimer.Stop();
            MessageBar.Visibility = Visibility.Collapsed;
            try
            {
                // Finish the OLE drop and close the source menu before showing a modal window.
                await Dispatcher.Yield(DispatcherPriority.Background);
                if (quitting) return;
                if (loading) await Reload(false);
                if (edit != null) edit = groups.FirstOrDefault(g => Profile.Case.Equals(g.Id, edit.Id))
                    ?? throw new InvalidDataException("找不到这个系列，请按 F5 刷新。");
                var incoming = offer == null ? null : await Task.Run(() => CoverImage.First(offer));
                var custom = suggested == null ? null : await Task.Run(() => CoverImage.Read(suggested));
                var model = new SeriesDialog(data, state, groups, gallery || searching ? null : active,
                    edit, preferred, incoming, offer?.Pictures.Count ?? 0, custom);

                Task<SeriesResult> Commit(SeriesRequest request) =>
                    Task.Run(() => SeriesFiles.Commit(data, model.Profile, store, request, offer));

                SeriesResult? saved;
#if VERIFY
                if (testing)
                {
                    var request = TestSeriesChoice == null ? SeriesRequest.Collect(
                        groups.FirstOrDefault(g => Profile.Case.Equals(g.Id, state.InboxId)), state) : TestSeriesChoice(model);
                    if (request == null) return;
                    saved = await Commit(request);
                }
                else
#endif
                {
                    var dialog = new SeriesWindow(model, Commit) { Owner = this };
                    if (dialog.ShowDialog() != true || dialog.Result == null) return;
                    saved = dialog.Result;
                }
                state = saved.Settings;
                fileTimer.Stop();
                await Reload(false);
                if (!ShowSaved(saved.Id, saved.Pictures?.Focus))
                {
                    FriendMessage("已保存，请按 F5 刷新表情库", true);
                    return;
                }
                if (saved.Pictures != null) CollectionMessage(saved.Name, saved.Pictures);
                else FriendMessage((edit == null ? "已创建「" : "已更新「") + saved.Name + "」");
            }
            catch (InvalidDataException ex) { FriendMessage(ex.Message, true); }
            catch (Exception) { FriendMessage("操作未完成，请检查图片和系列目录的权限后重试", true); }
            finally
            {
                busy = inDialog = false;
                FocusQuery(false);
            }
        }
    }

#if VERIFY
    internal Func<SeriesDialog, SeriesRequest?>? TestSeriesChoice { get; set; }
#endif
}
