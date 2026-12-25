using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Kiku;

public partial class PanelWindow
{
    bool draggingSticker, localDrop;
    readonly DispatcherTimer messageTimer = new() { Interval = TimeSpan.FromSeconds(3.5) };

    void FriendMessage(string text, bool warning = false)
    {
        messageTimer.Stop();
        MessageText.Text = text;
        MessageText.Foreground = BrushOf(warning ? "Berry" : "Ink");
        MessageBar.Visibility = Visibility.Visible;
        messageTimer.Start();
    }

    bool PasteFriend(bool explicitAction = false)
    {
        if (!CanShare) return true;
        try
        {
            var input = Clipboard.GetDataObject();
            if (input != null && AcceptPictures(input)) return true;
        }
        catch (Exception)
        {
            FriendMessage("无法读取剪贴板，请重新复制或直接拖入表情", true);
            return true;
        }
        if (explicitAction) FriendMessage("剪贴板里没有可用图片，请先在 QQ 里复制表情", true);
        return explicitAction; // Let the search box handle ordinary text pasted with Ctrl+V.
    }

    bool AcceptPictures(IDataObject input, Series? preferred = null, bool panelDrop = false)
    {
        if ((draggingSticker && !panelDrop) || !CanShare || !PictureTransfer.CanTake(input)) return false;
        try
        {
            var offer = PictureTransfer.Capture(input);
            if (offer.HasData)
            {
                localDrop = draggingSticker;
                _ = Collect(offer, preferred);
                return true;
            }
            offer.Dispose();
        }
        catch (Exception) { FriendMessage("图片读取失败，请打开原图后再拖入", true); }
        return false;
    }

    async Task ShowFriends()
    {
        if (!CanShare) return;
        DropTarget();
        busy = true;
        try
        {
            if (!groups.Any(g => Profile.Case.Equals(g.Id, state.InboxId)))
            {
                FriendCollection.Ensure(data, state.InboxName);
                fileTimer.Stop();
                await Reload(false);
            }
            if (!ShowSaved(state.InboxId)) FriendMessage("请按 F5 刷新后再打开默认收集系列", true);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            FriendMessage("无法打开默认收集系列，请检查 data 目录的写入权限", true);
        }
        finally { busy = false; }
    }

    bool ShowSaved(string id, string? path = null)
    {
        var series = groups.FirstOrDefault(g => Profile.Case.Equals(g.Id, id));
        if (series == null) return false;
        ChooseSeries(series);
        if (path != null)
        {
            int index = result.FindIndex(item => Profile.Case.Equals(item.Path, path));
            if (index >= 0) ScrollRows(Math.Max(0, index / cols - rows + 1));
        }
        return true;
    }

    Task Collect(PictureOffer offer, Series? preferred = null) => SeriesDialogFlow(offer, preferred: preferred);

    void CollectionMessage(string name, CollectionResult report)
    {
        var parts = new List<string>();
        if (report.Saved > 0) parts.Add($"已保存 {report.Saved} 张到「{name}」");
        if (report.Duplicates > 0)
            parts.Add(report.Saved == 0 && report.Duplicates == 1 ? $"「{name}」里已有这张图" : $"已跳过 {report.Duplicates} 张重复图片");
        if (report.Bitmaps > 0) parts.Add("仅收到位图，已保存为静态 PNG");
        if (report.Skipped > 0) parts.Add($"{report.Skipped} 项无法保存");
        if (report.CoverFailed) parts.Add("封面写入失败");
        FriendMessage(string.Join("  ·  ", parts), report.Skipped > 0 || report.CoverFailed);
    }
}
