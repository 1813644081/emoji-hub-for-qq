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
    bool draggingSticker;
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

    bool AcceptPictures(IDataObject input)
    {
        if (draggingSticker || !CanShare || !PictureTransfer.CanTake(input)) return false;
        try
        {
            var offer = PictureTransfer.Capture(input);
            if (offer.HasData)
            {
                _ = Collect(offer);
                return true;
            }
            offer.Dispose();
        }
        catch (Exception) { FriendMessage("图片读取失败，请打开原图后再拖入", true); }
        return false;
    }

    async Task ShowFriends(string? path = null, bool refresh = false)
    {
        try
        {
            Series? Find() => groups.FirstOrDefault(g => Profile.Case.Equals(g.Id, FriendCollection.Id));
            if (refresh || Find() == null)
            {
                if (!refresh) FriendCollection.Ensure(data);
                fileTimer.Stop();
                await Reload(false);
            }
            if (Find() is not { } friends)
            {
                FriendMessage("暂时无法显示群友表情包，请按 F5 刷新", true);
                return;
            }
            ChooseSeries(friends);
            if (path == null) return;
            int index = result.FindIndex(item => Profile.Case.Equals(item.Path, path));
            if (index >= 0) ScrollRows(Math.Max(0, index / cols - rows + 1));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            FriendMessage("无法打开群友表情包，请检查 data 目录的写入权限", true);
        }
    }

    async Task Collect(PictureOffer offer)
    {
        using (offer)
        {
            if (!CanShare) return;
            busy = inDialog = true;
            DropTarget();
            FriendMessage("正在保存到群友表情包…");
            try
            {
                var report = await Task.Run(() => FriendCollection.Save(data, offer));
                if (report.Focus == null)
                {
                    FriendMessage("未读取到有效图片，请在 QQ 里打开原图再拖入", true);
                    return;
                }
                await ShowFriends(report.Focus, true);
                if (!Profile.Case.Equals(active?.Id, FriendCollection.Id)) return;
                var parts = new List<string>();
                if (report.Saved > 0) parts.Add($"已保存 {report.Saved} 张到群友表情包");
                if (report.Duplicates > 0)
                    parts.Add(report.Saved == 0 && report.Duplicates == 1 ? "群友表情包里已有这张图" : $"已跳过 {report.Duplicates} 张重复图片");
                if (report.Bitmaps > 0) parts.Add("仅收到位图，已保存为静态 PNG");
                if (report.Skipped > 0) parts.Add($"{report.Skipped} 项无法保存");
                if (report.CoverFailed) parts.Add("封面写入失败");
                FriendMessage(string.Join("  ·  ", parts), report.Skipped > 0 || report.CoverFailed);
            }
            catch (Exception)
            {
                FriendMessage("保存未完成，请检查群友表情包目录的写入权限和可用空间", true);
            }
            finally
            {
                busy = inDialog = false;
                FocusQuery(false);
            }
        }
    }
}
