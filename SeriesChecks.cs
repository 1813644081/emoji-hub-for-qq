#if VERIFY
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using static Kiku.Verification;

namespace Kiku;

internal static class SeriesChecks
{
    static bool Same(string? a, string b) => File.Exists(a) && File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b));
    static void Reject(Action attempt, string scenario)
    {
        try { attempt(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Check(true, scenario);
            return;
        }
        throw new Exception("Expected rejection for " + scenario);
    }

    internal static async Task Run(string dest, string png, string gif, string demo, string many)
    {
        var basePath = Directory.CreateDirectory(Path.Combine(dest, "系列管理")).FullName;
        var data = Directory.CreateDirectory(Path.Combine(basePath, "data")).FullName;
        var storage = new Storage(Path.Combine(basePath, "数据"));
        var profile = new Profile();
        ScanResult Scan() => Library.Scan(data, profile.Folders.ToArray(), profile.PinnedSeries.ToArray(), default, profile.Info());
        Series Get(string name) => Scan().Sets.Single(g => g.Name == name);
        SeriesResult Commit(SeriesRequest plan, PictureOffer? offer = null)
        {
            var res = SeriesFiles.Commit(data, profile, storage, plan, offer);
            profile = storage.Read();
            return res;
        }
        SeriesResult Add(Series? series, string path)
        {
            using var offer = PictureTransfer.Capture(Desktop.ForFile(path));
            return Commit(SeriesRequest.Collect(series, profile), offer);
        }

        foreach (string bad in new[] { "", "   ", ".", "..", @"..\上级", "A/B", "NUL", "AUX.png", "COM1", "QQ:", "无效.", "a?b", "a\u202eb" })
            Reject(() => Commit(new(null, bad, "", false, null)), "invalid series name refused " + bad.Replace("\u202e", "*"));
        Check(!Directory.EnumerateFileSystemEntries(data).Any(), "no folders after invalid names");
        Check(SeriesFiles.ValidName("  活动回顾  ") == "活动回顾", "trim accidental space around series name");
        var emptyRows = DestinationRow.Create([], profile, null, null, default);
        Check(emptyRows.Count == 1 && emptyRows[0].Source == null && emptyRows[0].Id == FriendCollection.Id &&
              !Directory.EnumerateFileSystemEntries(data).Any(), "default collection is virtual until chosen");
        var invalid = Path.Combine(basePath, "broken.png");
        File.WriteAllText(invalid, "not an image");
        Reject(() => CoverImage.Read(invalid), "invalid cover fails before mutation");
        using (var unusable = PictureTransfer.Capture(Desktop.ForFile(invalid)))
            Reject(() => Commit(new(null, "不应建立", "失败", false, CoverImage.Read(gif)), unusable), "invalid drop rolls back new set and cover");
        Check(!Directory.EnumerateFileSystemEntries(data).Any() && !File.Exists(Path.Combine(basePath,"数据","偏好.json")),
              "no partial set or preferences after invalid drop");

        Commit(new(null, "日常", "办公、摸鱼，办公", false, null));
        var original = Get("日常");
        Check(original.Covers.Count == 0 && Directory.Exists(original.ContentPath) && original.Pictures.Count == 0 &&
              profile.SeriesKeywords[original.Id] == "办公 摸鱼", "create empty set without placeholder image, normalize series keywords");
        Reject(() => Commit(new(null, "日常", "", false, null)), "existing directory never silently reused by new");
        File.WriteAllText(Path.Combine(data, "冲突"), "keep");
        Reject(() => Commit(new(null, "冲突", "", false, null)), "new series never overwrites a file");
        var r = Add(original, gif);
        string first = r.Pictures!.Focus!;
        Check(r.Pictures.Saved == 1 && Same(first, gif) && Same(Get("日常").Covers.Single(), gif) &&
              !Directory.Exists(Path.Combine(data, FriendCollection.Name)), "drop into chosen existing set and preserve GIF as cover and sticker");
        var collected = Get("日常").Pictures.Single();
        Check(collected.Caption.EndsWith("收集") && collected.Search.Contains(Path.GetFileNameWithoutExtension(first).ToLowerInvariant()),
              "a readable collection date replaces the long hash in the title while the filename remains searchable");
        Check(Add(Get("日常"), gif).Pictures is { Saved: 0, Duplicates: 1 } && Get("日常").Pictures.Count == 1,
              "skip duplicate in same set");
        Check(Add(null, gif).Pictures is { Saved: 1 } && Get(FriendCollection.Name).Pictures.Count == 1,
              "same sticker allowed in distinct sets");
        var chat = Get(FriendCollection.Name);
        Commit(new(chat, "朋友发的", "收藏箱", true, null));
        Check(profile.InboxId == "data/朋友发的" && profile.PinnedSeries.Single() == profile.InboxId &&
              !Directory.Exists(chat.Folder), "renamed default series follows the quick-open action");
        var rows = DestinationRow.Create(Scan().Sets, profile, original.Id, null, default);
        Check(rows.Count == 2 && rows[0].Id == profile.InboxId && rows[1].Id == original.Id &&
              rows[1].Detail.Contains("当前"), "current series is adjacent to the default and no second inbox appears");
        var targeted = DestinationRow.Create(Scan().Sets, profile, null, original.Id, default);
        Check(targeted[0].Id == original.Id && targeted[1].Id == profile.InboxId,
              "explicit drop on a series selects that series first");

        var files = new DataObject();
        string pngCopy = Path.Combine(basePath, "副本.png");
        File.Copy(png, pngCopy);
        files.SetData(DataFormats.FileDrop, new[] { png, gif, pngCopy, invalid });
        using (var batch = PictureTransfer.Capture(files))
        {
            var cover = CoverImage.First(batch);
            Check(cover.Bytes.SequenceEqual(File.ReadAllBytes(png)) && cover.Thumbnail.IsFrozen, "chooser preview uses first readable image");
            var added = Commit(new(null, "批量", "测试", false, CoverImage.Read(gif)), batch);
            Check(added.Pictures is { Saved: 2, Duplicates: 1, Skipped: 1 } &&
                  Same(Get("批量").Covers.Single(), gif), "multi-drop into new set preserves chosen cover and skips invalid and duplicate images");
        }

        var nested = Directory.CreateDirectory(Path.Combine(original.ContentPath, "分类")).FullName;
        File.Copy(png, Path.Combine(nested, "哈.png"));
        original = Get("日常");
        string nestedKey = original.Pictures.Single(s => !s.Gif).Id;
        string gifKey = original.Pictures.Single(s => s.Gif).Id;
        string other = Get("朋友发的").Pictures.Single().Id;
        profile.Favorites = [nestedKey, other];
        profile.Recent = [gifKey, nestedKey];
        profile.Pin(original.Id);
        profile.SetKeywords(nestedKey, "早安  晨光、WAKE,早安，wake；周一");
        profile.SetKeywords(other, "不变");
        Check(profile.Notes[nestedKey] == "早安 晨光 WAKE 周一", "case-insensitive tag de-duplication and common Chinese separators");
        var tagged = original.Pictures.Single(s => s.Id == nestedKey);
        var builtIn = Library.Make("built-in", "晨光", "", "晨光.png", "PNG");
        var partial = builtIn with { Id = "partial" };
        var ordering = profile.Copy();
        ordering.SetKeywords(partial.Id, "晨光熹微");
        Check(Library.Find([builtIn, partial, tagged], ordering, "晨光", Filter.All, null)
            .SequenceEqual(new[] { tagged, partial, builtIn }), "exact and partial user tags rank before a built-in title");
        var nine = builtIn with { Work = "测试作品", SeriesTags = "9" };
        Check(Library.Find([nine], profile, "9", Filter.All, null).Count == 1,
              "explicit single digit series tag takes precedence over the catalog shortcut");
        Check(Library.Find(Scan().Items, profile, "晨光，wake 早安", Filter.All, null).Single().Id == nestedKey,
              "individual keywords match only the tagged sticker, with multiple search tokens");
        Check(Library.FindSeries(Scan().Sets,"办公、摸鱼").Single().Id == original.Id &&
              Library.Find(Scan().Items,profile,"办公", Filter.All,null).Count == 2,
              "series keywords match the series and all its stickers");
        var occupied = Get("批量");
        Reject(() => Commit(new(original, occupied.Name, "改变", false, CoverImage.Read(png))),
               "rename collision also blocks requested cover change");
        Check(Directory.Exists(original.Folder) && Same(original.Covers.Single(), gif) && Get("批量").Pictures.Count == 2,
              "name conflict leaves both series intact");
        var update = Commit(new(original, "午后茶会", "茶点 放松", true, CoverImage.Read(png)));
        var renamed = Get("午后茶会");
        string newId = renamed.Pictures.Single(s => !s.Gif).Id;
        Check(!Directory.Exists(original.Folder) && renamed.Covers.Count == 1 && renamed.Covers[0].EndsWith(".png") &&
              Same(renamed.Covers[0], png) && Same(renamed.Pictures.Single(s => s.Gif).Path, gif) &&
              Same(renamed.Pictures.Single(s => !s.Gif).Path, png), "rename folder and replace GIF with PNG, all payload files unchanged");
        var originals = Path.Combine(basePath, "数据", "封面备份");
        Check(Same(Directory.GetFiles(originals,"preview.gif",SearchOption.AllDirectories).Single(),gif),
              "old cover retained in separate backup directory");
        Commit(new(renamed, renamed.Name, "茶点 放松", true, CoverImage.Read(png)));
        Check(Directory.GetFiles(originals,"*", SearchOption.AllDirectories).Length == 1,
              "choosing the same cover twice does not create redundant backups");
        Check(update.Id == profile.LastSeries && profile.PinnedSeries.SequenceEqual(new[] { renamed.Id, profile.InboxId }) &&
              profile.Favorites.SequenceEqual(new[] { newId, other }) &&
              profile.Recent.SequenceEqual(new[] { renamed.Pictures.Single(s => s.Gif).Id, newId }),
              "pins, last series, favorites and recents follow new relative IDs including nested folders");
        Check(!profile.Notes.ContainsKey(nestedKey) && profile.Notes[other] == "不变" &&
              Library.Find(Scan().Items, profile, "茶点 晨光", Filter.All, null).Single().Id == newId &&
              !profile.SeriesKeywords.ContainsKey(original.Id), "individual and series keywords survive rename and cold read");
        Check(Library.Find(Scan().Items, profile, "晨光", Filter.Stars, null).Single().Id == newId &&
              Library.Find(Scan().Items, profile, "晨光", Filter.Recent, null).Single().Id == newId,
              "tags work in favorites and recents");
        var keep = File.ReadAllBytes(renamed.Covers.Single());
        Commit(new(renamed, "午后茶会", "", false, null));
        Check(File.ReadAllBytes(renamed.Covers.Single()).SequenceEqual(keep) && !profile.PinnedSeries.Contains(renamed.Id)
              && !profile.SeriesKeywords.ContainsKey(renamed.Id), "metadata-only edit keeps cover and can remove keywords and pin");
        profile.SetKeywords(newId," 、， ");
        Check(!profile.Notes.ContainsKey(newId) && Library.Find(Scan().Items, profile, "晨光", Filter.All, null).Count == 0,
              "clearing tag removes the old result");
        var zip = Path.Combine(basePath, "分享.zip");
        PackExport.Write(PackExport.Choices([renamed]), zip, false, null, default);
        using (var check = ZipFile.OpenRead(zip))
            Check(check.Entries.Count == 3 && check.Entries.Any(e => e.FullName == "午后茶会/preview.png") &&
                  check.Entries.All(e => !e.FullName.Contains("偏好") && !e.FullName.Contains("备份")),
                  "exports only renamed series, current cover and payload without local metadata");
        Commit(new(null, "case", "", false, CoverImage.Read(png)));
        Commit(new(Get("case"), "CASE", "", false, null));
        Check(Get("CASE").Covers.Count == 1 && !Scan().Sets.Any(g => g.Name.StartsWith(".rename-")),
              "case-only edit safely renames Windows directory");
        var fallback = Directory.CreateDirectory(Path.Combine(data, "自动预览", "emotion")).FullName;
        File.Copy(png, Path.Combine(fallback, "01.png"));
        Add(Get("自动预览"), gif);
        Check(Get("自动预览").Covers.Count == 0 && Same(Get("自动预览").Icons.First(), png),
              "adding an image leaves an existing first-sticker fallback in place");
        var nonImage = Directory.CreateDirectory(Path.Combine(data, "预览备注")).FullName;
        string note = Path.Combine(nonImage, "preview.txt");
        File.WriteAllText(note, "leave untouched");
        Add(Get("预览备注"), gif);
        Check(File.ReadAllText(note) == "leave untouched" && Same(Path.Combine(nonImage, "preview.gif"), gif),
              "a non-image preview file is neither overwritten nor treated as a cover");
        await CheckFailures(basePath, data, png, gif, profile, renamed);
        await PanelWindow.CheckSeriesFlow(dest, basePath, gif, png);
        await SeriesWindow.CheckViews(dest, png, gif, demo, many);
        await KeywordWindow.CheckTags(dest, renamed.Pictures[0]);
    }

    static Task CheckFailures(string root, string data, string png, string gif, Profile profile, Series renamed)
    {
        var badPath = Path.Combine(root, "写入失败");
        File.WriteAllText(badPath, "unchanged");
        var badStore = new Storage(badPath);
        string blocked = Directory.CreateDirectory(Path.Combine(root, "不可替换偏好")).FullName;
        Directory.CreateDirectory(Path.Combine(blocked, "偏好.json"));
        var retry = new Storage(blocked);
        Check(!retry.Write(profile) && !Directory.EnumerateFiles(blocked).Any(),
              "temporary profile file is cleaned when the destination cannot be replaced");
        var legacy = new Profile {Notes = new() {["foo"]="旧值", ["FOO"]="保留", ["empty"]=" "} };
        legacy.Clean();
        Check(legacy.Notes.Count == 1 && legacy.Notes["foo"] == "保留", "legacy note keys with duplicate casing do not reset preferences");
        var input = new SeriesRequest(renamed, "不应保留", "changed", true, CoverImage.Read(gif));
        Reject(() => SeriesFiles.Commit(data, profile, badStore, input), "simulate preference write failure after rename and cover change");
        Check(Directory.Exists(renamed.Folder) && Same(renamed.Covers.Single(), png) &&
              !Directory.Exists(Path.Combine(data, "不应保留")) && !Directory.GetFiles(renamed.Folder).Any(f => f.EndsWith(".tmp")),
              "restore folder and cover after preferences fail");
        using (var source = PictureTransfer.Capture(Desktop.ForFile(png)))
        {
            Reject(() => SeriesFiles.Commit(data, profile, badStore, new(null, "临时新建", "", false, null), source),
                "preference error also aborts new set import");
            Check(!Directory.Exists(Path.Combine(data, "临时新建")) && !Directory.EnumerateDirectories(data).Any(d =>
                Path.GetFileName(d).StartsWith(".new-")), "rollback removes only new sticker files and empty staging folder");
        }
        var store = new Storage(Path.Combine(root, "数据"));
        var extra = Directory.CreateDirectory(Path.Combine(root, "旧版图片")).FullName;
        File.Copy(png, Path.Combine(extra, "原有.png"));
        profile.Folders.Add(extra);
        var group = Library.Scan(data, [extra], []).Sets.Single(s => !s.InData);
        var alias = SeriesFiles.Commit(data, profile, store, new(group, "额外表情", "别名测试", false, CoverImage.Read(gif)));
        var read = store.Read();
        var scan = Library.Scan(data, [extra], [], default, read.Info());
        var set = scan.Sets.Single(s => !s.InData);
        Check(set.Name == "额外表情" && set.Id == alias.Id && set.Folder == extra && set.Pictures.Count == 1 &&
              Same(set.Covers.Single(), gif) && Library.FindSeries(scan.Sets,"别名测试").Single() == set,
              "external directory uses a display alias and its own preview without moving the directory");
        using var offer = PictureTransfer.Capture(Desktop.ForFile(gif));
        var pick = SeriesRequest.Collect(set, read);
        var saved = SeriesFiles.Commit(data, read, store, pick, offer);
        Check(saved.Pictures?.Saved == 1 && !Directory.Exists(Path.Combine(extra, "emotion")) &&
              Library.Scan(data,[extra],[]).Sets.Single(s => !s.InData).Pictures.Count == 2,
              "flat extra folder remains flat and a matching cover never hides the actual sticker");
        var gone = set with { Folder = root, ContentPath = root };
        Reject(() => SeriesFiles.Commit(data, read, store, SeriesRequest.Collect(gone, read), offer),
               "reject stale external source");
        var outside = renamed with { Folder = extra, ContentPath = extra };
        Reject(() => SeriesFiles.Commit(data, read, store, SeriesRequest.Collect(outside, read), offer),
               "reject managed folder pointing outside data");
        Check(File.ReadAllText(badPath) == "unchanged" && Same(Path.Combine(extra, "原有.png"), png),
              "source files preserved after rejected edits");
        return Task.CompletedTask;
    }
}

public partial class PanelWindow
{
    internal static async Task CheckSeriesFlow(string dest, string root, string gif, string png)
    {
        string local = Path.Combine(root, "面板验收", "data");
        var other = Directory.CreateDirectory(Path.Combine(local, "别的系列", "emotion")).FullName;
        var window = new PanelWindow(new Storage(Path.Combine(root, "面板偏好")), local, true);
        var body = (FrameworkElement)window.Content;
        window.Content = null;
        body.Measure(new Size(670,504));
        body.Arrange(new Rect(0,0,670,504));
        body.UpdateLayout();
        window.started = true;
        await window.Reload();
        Check(window.EmptyButton.Content.ToString() == "添加表情图片…" && window.active?.Name == "别的系列",
              "an empty non-default series has its own file picker");
        window.state.InboxName = "别的系列";
        window.FilterNow();
        Check(window.EmptyButton.Content.ToString() == "保存剪贴板表情…" && window.EmptyNote.Text.Contains("Ctrl + V"),
              "renaming the empty default collection preserves its clipboard action and hint");
        window.state.InboxName = FriendCollection.Name;
        File.Copy(png, Path.Combine(other, "静态.png"));
        await window.Reload();
        string initial = window.state.LastSeries;
        window.TestSeriesChoice = _ => null;
        var held = PictureTransfer.Capture(Desktop.ForFile(gif));
        await window.Collect(held);
        Check(!window.busy && !window.inDialog && window.state.LastSeries == initial && held.Pictures.Count == 0 &&
              Directory.GetDirectories(local).Length == 1 && !Directory.EnumerateFiles(Path.GetDirectoryName(other)!).Any(),
              "cancel releases original offer without creating any directories or covers");
        var target = window.groups.Single();
        var received = new TaskCompletionSource<SeriesDialog>(TaskCreationOptions.RunContinuationsAsynchronously);
        window.TestSeriesChoice = model => { received.SetResult(model); return null; };
        window.draggingSticker = true;
        Check(window.AcceptPictures(Desktop.ForFile(gif), target, panelDrop: true) && window.localDrop &&
              !window.AcceptPictures(Desktop.ForFile(gif), target, panelDrop: true),
              "only one destination chooser is accepted for a drag from the same panel");
        window.localDrop = window.draggingSticker = false;
        var preview = await received.Task.WaitAsync(TimeSpan.FromSeconds(8));
        Check(preview.Preferred == target && preview.Incoming?.FileName == "preview.gif" && !window.busy &&
              window.state.Recent.Count == 0 && Directory.GetFiles(other).Length == 1,
              "cancel internal drag preserves selection, file count and recent history");
        var outside = new DataObject();
        outside.SetData("image/gif", new MemoryStream(File.ReadAllBytes(gif)));
        outside.SetImage(Previews.Read(png)!);
        var pasted = new TaskCompletionSource<SeriesDialog>(TaskCreationOptions.RunContinuationsAsynchronously);
        window.TestSeriesChoice = model => { pasted.SetResult(model); return null; };
        Check(window.AcceptPictures(outside), "external raw GIF with bitmap fallback is accepted");
        var offered = await pasted.Task.WaitAsync(TimeSpan.FromSeconds(8));
        Check(offered.Preferred == null && offered.Count == 1 && offered.Incoming?.FileName == "preview.gif" &&
              !window.busy && !Directory.Exists(Path.Combine(local, FriendCollection.Name)),
              "external clipboard input reaches chooser as a single GIF before any file is written");
        window.Banner(false, target);
        Check(window.DropHint.Text.Contains(target.Name) && DestinationAt(window.avatars[0]) == target, "dropping over a series tile indicates its name");
        Check(Grid.GetRowSpan(window.DropBanner) == 3 && !window.DropBanner.IsHitTestVisible,
              "picture drag keeps the series dock visible and accepts hits beneath the overlay");
        window.ToggleIndex();
        window.Banner(false, target);
        Check(Grid.GetRowSpan(window.DropBanner) == 1 && window.GalleryDropHint.Text.Contains(target.Name) &&
              window.GalleryDropHint.Visibility == Visibility.Visible, "gallery drag leaves series cards visible");
        await PackChecks.Render(body, 670, 504, Path.Combine(dest,"拖到系列卡片.png"));
        window.ToggleIndex();
        window.Banner(true);
        Check(Grid.GetRowSpan(window.DropBanner) == 4 && window.DropHero.Visibility == Visibility.Visible &&
              window.GalleryDropHint.Visibility == Visibility.Collapsed, "ZIP restores full-size overlay after picture drag");
        window.DropBanner.Visibility = Visibility.Collapsed;
        bool selectionSeen = false;
        window.TestSeriesChoice = m =>
        {
            selectionSeen = m.Preferred == target && m.Incoming?.FileName == "preview.gif";
            return SeriesRequest.Collect(m.Preferred, m.Profile);
        };
        await window.Collect(PictureTransfer.Capture(Desktop.ForFile(gif)), target);
        Check(selectionSeen && window.active?.Name == target.Name && window.result.Count == 2 && window.result.Any(s => s.Gif),
              "existing series preselection, original GIF and immediate active panel refresh");
        window.TestSeriesChoice = _ => new(null, "拖入新系列", "巧克力", true, null);
        await window.Collect(PictureTransfer.Capture(Desktop.ForFile(gif)));
        Check(window.active?.Name == "拖入新系列" && window.groups[0] == window.active &&
              window.MessageText.Text.Contains("已保存 1 张") && window.state.Recent.Count == 0 && window.target == null,
              "new series created from drop becomes active, no accidental outgoing paste or recents");
        Check(window.SaveStickerKeywords(window.result.Single(),"记号一，记号二") &&
              window.store.Read().Notes[window.result.Single().Id] == "记号一 记号二", "single sticker tags persisted");
        window.TestSeriesChoice = m => new(m.Edit, "改名系列", "坚果", false, CoverImage.Read(png));
        await window.SeriesDialogFlow(edit:window.active);
        Check(window.active?.Name == "改名系列" && window.EditBtn.Visibility == Visibility.Visible &&
              window.active.Covers.Single().EndsWith(".png") && window.state.Notes.ContainsKey(window.result.Single().Id),
              "edited series remains active and shows pencil, new cover and original sticker keywords");
        window.EnterSearch("记号二 坚果");
        Check(window.result.Count == 1 && window.result[0].Source == "改名系列", "combined tag search available in live panel");
        window.ExitSearch();
        await PackChecks.Render(body, 670, 504, Path.Combine(dest, "编辑后面板.png"));
        window.ExitApp();
        var empty = Directory.CreateDirectory(Path.Combine(root, "新用户库")).FullName;
        var blank = new PanelWindow(new Storage(Path.Combine(root, "新用户偏好")), empty, true);
        var content = (FrameworkElement)blank.Content;
        blank.Content = null;
        blank.started = true;
        await blank.Reload();
        await PackChecks.Render(content, 436, 318, Path.Combine(dest, "首次使用窄屏.png"));
        Check(blank.issues.Count == 0 && blank.EmptyButton.Content.ToString() == "新建系列…" && blank.EmptyButton.Visibility == Visibility.Visible,
              "first-run empty panel can create a series without using Explorer");
        blank.ExitApp();
    }
}

public partial class SeriesWindow
{
    internal static async Task CheckViews(string dest, string png, string gif, string demo, string many)
    {
        var sample = Library.Scan(demo, [], []).Sets;
        var profile = new Profile();
        var model = new SeriesDialog(demo, profile, sample, Current:sample[1], Incoming:CoverImage.Read(gif), Count:2);
        Task<SeriesResult> NoSave(SeriesRequest request) => throw new InvalidOperationException("unexpected save");
        var pick = new SeriesWindow(model, NoSave);
        var root = pick.Sheet;
        pick.Content = null;
        await PackChecks.Render(root,500,552,Path.Combine(dest,"选择保存系列.png"));
        Check(pick.Picking && pick.choices.First().Source == null && pick.Request().Name == FriendCollection.Name &&
              pick.Destinations.SelectedIndex == 0 && pick.Sample.Source != null && pick.choices[1].Source == model.Current,
              "rendered chooser opens on default beside current series with incoming preview");
        Check(pick.choices.Skip(1).All(c => c.Placeholder == Visibility.Collapsed), "realized series thumbnails load lazily");
        pick.FilterBox.Text = "marisa";
        Check(pick.Destinations.Items.Count == 1 && pick.Request().Name == "雾雨魔理沙" && pick.Confirm.IsEnabled,
              "search aliases can choose a single destination");
        pick.FilterBox.Text = "旅行日记";
        Check(!pick.Confirm.IsEnabled && pick.NoResult.Visibility == Visibility.Visible,
              "zero matches cannot accidentally save to a hidden selection");
        pick.NewSeries(pick, new RoutedEventArgs());
        pick.TagsBox.Text = "出游  放假";
        pick.Pinned.IsChecked = true;
        await PackChecks.Render(root,500,552,Path.Combine(dest,"拖图新建系列.png"));
        Check(!pick.Picking && pick.Request() is { Name: "旅行日记", Source:null, Pinned:true, Cover:null }
              && pick.CoverView.Source == model.Incoming!.Thumbnail, "create in place with search name and incoming sample");
        pick.NameBox.Text = sample[0].Name;
        await pick.Submit();
        Check(pick.Result == null && pick.ErrorLine.Text.Contains("已存在"), "inline collision error keeps selection editable");
        pick.Back();
        Check(pick.Picking && pick.FilterBox.Text == "旅行日记", "back from creation retains filter and original offer");
        pick.FilterBox.Text = "再换个名字";
        pick.NewSeries(pick.UseFilterName, new RoutedEventArgs());
        Check(pick.NameBox.Text == "再换个名字", "use current unmatched query instead of a stale name after returning");
        pick.Stop();
        pick.Close();

        var editModel = new SeriesDialog(demo, profile, sample, Edit: sample[0]);
        var edit = new SeriesWindow(editModel, NoSave);
        var form = edit.Sheet;
        edit.Content = null;
        edit.TagsBox.Text = "安慰、开心、摸鱼";
        await edit.ReadCover(() => CoverImage.Read(png));
        await PackChecks.Render(form,500,552,Path.Combine(dest,"编辑系列信息.png"));
        await PackChecks.Render(form,394,384,Path.Combine(dest,"窄屏编辑系列.png"));
        Check(edit.Request().Cover?.FileName == "preview.png" && edit.RevertButton.Visibility == Visibility.Visible &&
              edit.NameBox.Text == sample[0].Name && !edit.working, "cover preview and edit controls");
        edit.RevertCover(edit,new RoutedEventArgs());
        Check(edit.Request().Cover == null && edit.CoverView.Source != null, "undo cover selection before saving");
        edit.Stop();
        edit.Close();

        var big = Library.Scan(many,[],[]).Sets;
        var full = new SeriesWindow(new SeriesDialog(many,profile,big,Current:big[0],Preferred:big[^1],
            Incoming:CoverImage.Read(png), Count:1), NoSave);
        var body = full.Sheet;
        full.Content = null;
        await PackChecks.Render(body,500,552,Path.Combine(dest,"大量系列选择.png"));
        Check(full.Destinations.Items.Count >= 258 && full.Request().Source == big[^1] &&
              full.choices.Count(c => c.Placeholder == Visibility.Collapsed) is > 0 and < 100,
              "hundreds of targets virtualized and drop preference selected");
        full.FilterBox.Text = "圣诞琪露诺";
        await PackChecks.Render(body,400,385,Path.Combine(dest,"筛选系列窄屏.png"));
        Check(full.Request().Source?.Name.Contains("圣诞琪露诺") == true, "search in large library does not retain hidden default");
        full.Stop();
        full.Close();
    }
}

public partial class KeywordWindow
{
    internal static async Task CheckTags(string dest, Sticker sticker)
    {
        var editor = new KeywordWindow(sticker, "好耶 开心", _ => false);
        var root = (FrameworkElement)editor.Content;
        editor.Content = null;
        editor.Words.Text = "团建  开心，开心、鼓掌,good;oK；OK";
        await PackChecks.Render(root,444,318,Path.Combine(dest,"表情自定义关键词.png"));
        Check(editor.Tags.Children.Count == 5 && editor.WordCount.Text == "5 个", "live keyword preview removes duplicates");
        ((Button)editor.Tags.Children[2]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(editor.Tags.Children.Count == 4 && !editor.Words.Text.Contains("鼓掌"), "remove a single keyword chip");
        editor.SaveClick(editor,new RoutedEventArgs());
        Check(editor.Problem.Visibility == Visibility.Visible && editor.Words.Text.Length > 0, "tag save error keeps text for retry");
        editor.ClearClick(editor,new RoutedEventArgs());
        Check(editor.Tags.Children.Count == 0 && !editor.Clear.IsEnabled, "clear keywords before explicit save");
        editor.Close();
    }
}
#endif
