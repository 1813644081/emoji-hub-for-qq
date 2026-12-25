#if VERIFY
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using static Kiku.Verification;

namespace Kiku;

internal static class FriendChecks
{
    static bool Same(string? actual, string original) =>
        File.Exists(actual) && File.ReadAllBytes(actual).SequenceEqual(File.ReadAllBytes(original));

    static CollectionResult Save(string data, IDataObject input)
    {
        using var offer = PictureTransfer.Capture(input);
        return FriendCollection.Save(data, offer);
    }

    internal static async Task Run(string dest, string png, string gif)
    {
        string root = Directory.CreateDirectory(Path.Combine(dest, "群友测试")).FullName;
        string data = Path.Combine(root, "data");
        string album = Path.Combine(data, "群友表情包");
        string content = Path.Combine(album, "emotion");
        string cover = Path.Combine(album, "preview.gif");
        string id = "01ab23cd456789ef01ab23cd456789ef";
        string folder = Path.Combine(root, "图片 & 消息", "nt_qq", "nt_data", "Emoji", "emoji-recv", "2026-12");
        string thumb = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "Thumb")).FullName, id + "_0.jpg");
        string original = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "Ori")).FullName, id + ".jpg");
        File.Copy(png, thumb);
        File.Copy(gif, original);
        string bad = Path.Combine(root, "不可用.png");
        File.WriteAllText(bad, "not a sticker");
        string zip = Path.Combine(root, "表情.zip");
        var text = new DataObject();
        text.SetText(original);
        using (var plain = PictureTransfer.Capture(text))
            Check(!PictureTransfer.CanTake(text) && !plain.HasData, "plain text paths remain search input");
        var html = new DataObject();
        html.SetData(DataFormats.Html, $"""<div><img src="{new Uri(png).AbsoluteUri}"/><img src="https://example.invalid/p.png"/></div>""");
        using (var web = PictureTransfer.Capture(html))
            Check(!web.HasData && PictureTransfer.QQPath(@"\\server\share\nt_qq\nt_data\Pic\1.png") == null &&
                  PictureTransfer.QQPath("file://example.org/nt_qq/nt_data/Emoji/01.jpg") == null &&
                  PictureTransfer.QQPath(original + ":payload.jpg") == null,
                  "no remote, unrelated local paths or alternate data streams from HTML");
        var mixed = new DataObject();
        mixed.SetData(DataFormats.FileDrop, new[] { zip, png });
        using (var skip = PictureTransfer.Capture(mixed))
            Check(!PictureTransfer.CanTake(mixed) && !skip.HasData && PanelWindow.ZipDrops(mixed).Length == 0 &&
                  !PictureTransfer.CanTake(Desktop.ForFile(zip)), "ZIPs never fall through to picture storage");
        Check(Save(data, Desktop.ForFile(bad)) is { Skipped: 1, Saved: 0 } && !Directory.Exists(album),
              "invalid image bytes do not create any series or cover");

        var first = Desktop.ForFile(thumb);
        Check(PictureTransfer.CanTake(first), "HDROP picture is a copy target");
        var result = Save(data, first);
        Check(result is { Saved: 1, Duplicates: 0, Skipped: 0, Bitmaps: 0, CoverFailed: false } &&
              Path.GetDirectoryName(result.Focus) == content && Path.GetExtension(result.Focus) == ".gif" &&
              Same(result.Focus, gif) && Same(cover, gif) && Same(thumb, png) && Same(original, gif),
              "matching QQ original preferred to thumbnail, GIF extension repaired, source files untouched");
        Check(Previews.MotionFor(result.Focus!, default)?.Images.Count == 30, "group import retains all 30 GIF frames");
        string renamed = Path.Combine(content, "重命名.gif");
        File.Move(result.Focus!, renamed);
        Check(Save(data, Desktop.ForFile(original)) is { Saved: 0, Duplicates: 1 } dupe && dupe.Focus == renamed,
              "de-duplicate even after rename");
        string alias = Path.Combine(root, "另一张.png");
        File.Copy(png, alias);
        var multi = new DataObject();
        multi.SetData(DataFormats.FileDrop, new[] { png, bad, alias, original, Path.Combine(root, "notes.txt") });
        Check(Save(data, multi) is { Saved: 1, Duplicates: 2, Skipped: 2 } &&
              Directory.GetFiles(content).Length == 2 && Same(cover, gif) &&
              Directory.GetFiles(album).Length == 1, "multi-drop, same-batch duplicate, invalid entries, stable cover and no temp files");
        var custom = FriendCollection.Ensure(Path.Combine(root, "自定义"));
        var customCover = Path.Combine(Path.GetDirectoryName(custom)!, "Preview.png");
        File.Copy(png, customCover);
        Check(Save(Path.Combine(root, "自定义"), first).Saved == 1 &&
              Directory.GetFiles(Path.GetDirectoryName(custom)!).Length == 1 && Same(customCover, png),
              "preserve an existing hand-picked cover");

        var temp = Path.Combine(root, "QQ_临时.tmp");
        File.Copy(gif, temp);
        using (var held = PictureTransfer.Capture(Desktop.ForFile(temp)))
        {
            File.Delete(temp);
            Check(FriendCollection.Save(data, held).Duplicates == 1, "temporary source remains readable after drop returns");
        }
        var rich = new DataObject();
        string xml = $"""<QQRichEditFormat><EditElement type="1" filepath="{System.Net.WebUtility.HtmlEncode(thumb)}"/></QQRichEditFormat>""";
        rich.SetData("QQ_Unicode_RichEdit_Format", new MemoryStream(Encoding.Unicode.GetBytes(xml + "\0")));
        rich.SetImage(Previews.Read(png)!);
        var richResult = Save(Path.Combine(root, "富文本"), rich);
        Check(richResult is { Saved: 1, Bitmaps: 0 } && Same(richResult.Focus, gif),
              "QQ UTF-16 rich paste preserves original over a bitmap");
        var raw = new DataObject();
        raw.SetData("QQ_RichEdit_Format", new MemoryStream(Encoding.UTF8.GetBytes(xml)));
        Check(Save(data, raw) is { Duplicates: 1 } rich8 && rich8.Focus == renamed,
              "QQ UTF-8 rich paste only opens the referenced picture");
        var local = new DataObject();
        local.SetData(DataFormats.Html, $"""<html><img src="{new Uri(original).AbsoluteUri}"/></html>""");
        Check(Save(data, local) is { Duplicates: 1 } link && link.Focus == renamed, "HTML file URI under the QQ media folder");
        var embedded = new DataObject();
        embedded.SetData(DataFormats.Html, $"""<img src="data:image/gif;base64,{Convert.ToBase64String(File.ReadAllBytes(gif))}">""");
        Check(Save(data, embedded) is { Duplicates: 1 } inline && inline.Focus == renamed, "embedded animated image in HTML");
        var encoded = Desktop.ForFile(png);
        encoded.SetData("image/gif", new MemoryStream(File.ReadAllBytes(gif)));
        encoded.SetData("PNG", new MemoryStream(File.ReadAllBytes(png)));
        encoded.SetImage(Previews.Read(png)!);
        var animated = Save(Path.Combine(root, "多格式"), encoded);
        Check(animated is { Saved: 1, Bitmaps: 0, Duplicates: 0 } && Same(animated.Focus, gif),
              "one GIF retained when a clipboard offers four representations");
        var withThumb = Desktop.ForFile(png);
        withThumb.SetData("QQ_Unicode_RichEdit_Format", xml);
        Check(Save(data, withThumb) is { Duplicates: 1 } paired && paired.Focus == renamed,
              "rich GIF and a still file drop are one logical picture");
        var rawPng = new DataObject();
        rawPng.SetData("PNG", new MemoryStream(File.ReadAllBytes(png)));
        Check(Save(data, rawPng) is { Duplicates: 1 } direct && Same(direct.Focus, png), "clipboard raw PNG preserves source bytes");
        var virtualFile = new DataObject();
        virtualFile.SetData("FileContents", new MemoryStream(File.ReadAllBytes(gif)));
        Check(Save(data, virtualFile) is { Duplicates: 1 } virt && virt.Focus == renamed, "virtual file content stream");
        var files = new VirtualSource(File.ReadAllBytes(gif), File.ReadAllBytes(png));
        Check(PictureTransfer.CanTake(files) && Save(data, files) is { Duplicates: 2, Saved: 0, Skipped: 2 } && files.Reads == 2,
              "indexed OLE virtual files keep GIF and PNG, ignoring non-images and oversized entries");
        files.InvalidCount = true;
        Check(Save(data, files) is { Saved: 0, Duplicates: 0 } && files.Reads == 2,
              "invalid descriptor count rejected before any content stream is requested");
        var image = new DataObject();
        image.SetImage(Previews.Read(png)!);
        var bitmap = Save(Path.Combine(root, "位图"), image);
        Check(bitmap is { Saved: 1, Bitmaps: 1 } && Previews.Inspect(bitmap.Focus!) == "PNG",
              "bitmap only paste is explicitly reported as a static PNG");
        var dib = new DataObject();
        var bmp = new BmpBitmapEncoder();
        bmp.Frames.Add(BitmapFrame.Create(Previews.Read(png)!));
        using var bmpBytes = new MemoryStream();
        bmp.Save(bmpBytes);
        dib.SetData(DataFormats.Dib, new MemoryStream(bmpBytes.ToArray()[14..]), false);
        var dibResult = Save(Path.Combine(root, "DIB"), dib);
        Check(dibResult is { Saved: 1, Bitmaps: 1 } && Previews.Inspect(dibResult.Focus!) == "PNG",
              "device-independent bitmap converted to PNG");
        var unreadable = new DataObject();
        unreadable.SetData("image/gif", new MemoryStream([1, 2, 3, 4, 5]));
        unreadable.SetImage(Previews.Read(png)!);
        Check(Save(Path.Combine(root, "回退"), unreadable) is { Saved: 1, Bitmaps: 1 },
              "decoder falls back to bitmap only after unreadable original");
        var many = new DataObject();
        string batch = Directory.CreateDirectory(Path.Combine(root, "批量")).FullName;
        many.SetData(DataFormats.FileDrop, Enumerable.Range(0, PictureOffer.Limit + 2).Select(i =>
        {
            string target = Path.Combine(batch, i + ".png");
            File.Copy(png, target);
            return target;
        }).ToArray());
        using (var bounded = PictureTransfer.Capture(many))
            Check(bounded.Pictures.Count == PictureOffer.Limit && bounded.Rejected == 2,
                  "a single drop opens at most 100 image files");
        var scan = Library.Scan(data, [], []);
        Check(scan.Sets.Single().Id == FriendCollection.Id && scan.Items.Count == 2 &&
              scan.Items.Count(s => s.Gif) == 1, "group stickers appear in their own series only");
        PackExport.Write(PackExport.Choices(scan.Sets), zip, false, null, default);
        using (var archive = ZipFile.OpenRead(zip))
            Check(archive.Entries.Count == 3 && archive.Entries.Any(e => e.FullName == "群友表情包/preview.gif") &&
                  archive.Entries.Count(e => e.FullName.StartsWith("群友表情包/emotion/")) == 2,
                  "new group series can be exported with the existing ZIP flow");
        await PanelWindow.CheckFriends(dest, root, png, gif);
    }
}

public partial class PanelWindow
{
    internal static async Task CheckFriends(string dest, string root, string png, string gif)
    {
        string data = Path.Combine(root, "面板", "data");
        string other = Directory.CreateDirectory(Path.Combine(data, "原有系列", "emotion")).FullName;
        File.Copy(png, Path.Combine(other, "原有.png"));
        var window = new PanelWindow(new Storage(Path.Combine(root, "本地偏好")), data, true);
        var body = (FrameworkElement)window.Content;
        window.Content = null;
        body.Measure(new Size(670,504));
        body.Arrange(new Rect(0,0,670,504));
        body.UpdateLayout();
        window.started = true;
        await window.Reload();
        window.Banner(false);
        await PackChecks.Render(body, 670, 504, Path.Combine(dest, "拖入群友表情.png"));
        Check(window.DropTitle.Text.Contains("选择保存系列") && window.DropHint.Text.Contains("新建"), "picture drag offers a destination before storage");
        window.DropBanner.Visibility = Visibility.Collapsed;
        await window.ShowFriends();
        await PackChecks.Render(body, 670, 504, Path.Combine(dest, "群友空目录.png"));
        Check(window.active?.Id == FriendCollection.Id && window.EmptyNote.Text.Contains("Ctrl + V") &&
              !Directory.EnumerateFiles(Path.Combine(data, FriendCollection.Name)).Any(),
              "open empty group collection directly with clipboard guidance and no placeholder cover");
        window.ChooseSeries(window.groups.Single(s => s.Id != FriendCollection.Id));
        window.EnterSearch("测试");
        await window.Collect(PictureTransfer.Capture(Desktop.ForFile(gif)));
        await PackChecks.Render(body, 670, 504, Path.Combine(dest, "群友已保存.png"));
        Check(window.active?.Id == FriendCollection.Id && window.result.Single().Gif && !window.searching &&
              window.state.LastSeries == FriendCollection.Id && window.MessageText.Text.Contains("已保存 1 张") &&
              !window.busy && !window.inDialog && Directory.GetFiles(other).Length == 1 &&
              window.target == null && window.state.Recent.Count == 0,
              "save switches from search to the group series without affecting other sets, outgoing target or recents");
        window.draggingSticker = true;
        Check(!window.AcceptPictures(Desktop.ForFile(png)), "ignore implicit clipboard input while dragging a sticker");
        window.draggingSticker = false;
        await window.Collect(PictureTransfer.Capture(Desktop.ForFile(gif)));
        Check(window.result.Count == 1 && window.MessageText.Text.Contains("已有"), "feedback on repeat drop");
        window.ExitApp();
    }
}
#endif
