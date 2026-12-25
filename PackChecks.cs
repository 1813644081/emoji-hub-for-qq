#if VERIFY
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static Kiku.Verification;

namespace Kiku;

internal static class PackChecks
{
    static bool Fails<T>(Action run) where T : Exception
    {
        try { run(); }
        catch (T) { return true; }
        return false;
    }

    internal static async Task Run(string dest, string png, string gif, List<Series> demo)
    {
        string root = Directory.CreateDirectory(Path.Combine(dest, "表情包测试")).FullName;
        string data = Directory.CreateDirectory(Path.Combine(root, "data")).FullName;
        string Zip(string name, params (string Path, string Image)[] files)
        {
            var path = Path.Combine(root, name + ".zip");
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var item in files)
                zip.CreateEntryFromFile(item.Image, item.Path, CompressionLevel.NoCompression);
            return path;
        }
        static bool Same(string a, string b) => File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b));
        bool Clean() => !Directory.EnumerateDirectories(root, ".emoji-import-*").Any();

        var input = Path.Combine(root, "src", "测试图集✨");
        var folder = Directory.CreateDirectory(Path.Combine(input, "emotion", "动态")).FullName;
        File.Copy(gif, Path.Combine(input, "preview.gif"));
        File.Copy(png, Path.Combine(input, "emotion", "01 收到.png"));
        File.Copy(gif, Path.Combine(folder, "02 嗯.gif"));
        File.Copy(png, Path.Combine(input, "私人图.png"));
        File.WriteAllText(Path.Combine(input, "emotion", "备注.txt"), "not a sticker");
        Directory.CreateDirectory(Path.Combine(root, "src", "空系列"));
        var source = Library.Scan(Path.Combine(root, "src"), [], []);
        var rows = PackExport.Choices(source.Sets.Concat(demo.Take(1)));
        Check(rows.Count == 2 && rows[0].Count == 2, "ZIP chooses populated series only");
        var saved = Path.Combine(root, "分享.zip");
        await Task.Run(() => PackExport.Write(rows, saved, false, null, default));
        using (var zip = ZipFile.OpenRead(saved))
        {
            var names = zip.Entries.Select(e => e.FullName).ToArray();
            Check(names.Length == 16 && names.Contains("测试图集✨/preview.gif") &&
                names.Contains("测试图集✨/emotion/动态/02 嗯.gif") &&
                names.All(n => !n.Contains("私人") && !n.Contains("备注") && !n.Contains('\\') &&
                               !n.Contains(':') && !n.Contains("偏好")), "ZIP includes only covers and original images");
        }
        Check(Library.SeriesTerms("雾雨魔理沙 (2)").Contains("marisa"), "duplicate series retain search aliases");
        Check(Library.Make("test", "样例", "", "１２ 微笑_博丽灵梦.png", "PNG").Caption.Length > 0,
              "imported filenames with non-ASCII digits cannot interrupt scanning");
        var before = File.ReadAllBytes(saved);
        Check(Fails<IOException>(() => PackExport.Write(rows, saved, false, null, default)) &&
              before.SequenceEqual(File.ReadAllBytes(saved)), "ZIP does not overwrite without consent");
        Check(Fails<OperationCanceledException>(() =>
              PackExport.Write(rows, saved, true, null, new CancellationToken(true))) &&
              before.SequenceEqual(File.ReadAllBytes(saved)) && !Directory.EnumerateFiles(root, "*.tmp").Any(),
              "cancelling ZIP creation preserves previous file and removes partial output");

        var existing = Directory.CreateDirectory(Path.Combine(data, "测试图集✨")).FullName;
        var keep = Path.Combine(existing, "保留.txt");
        File.WriteAllText(keep, "keep");
        using (var preview = PackImport.Prepare(data, [saved], null, default))
        {
            Check(preview.Items.Count == 2 && preview.Items.Any(i => i.Name == "测试图集✨ (2)") &&
                  Directory.GetDirectories(data).Length == 1, "ZIP preview reserves a new name without editing data");
            await PackWindow.CheckView(dest, data, demo, preview);
        }
        Check(Clean() && Directory.GetDirectories(data).Length == 1, "closing ZIP preview discards staging only");
        string[] imported;
        using (var preview = PackImport.Prepare(data, [saved, saved], null, default))
        {
            Check(preview.Items.Count == 2, "duplicate dropped paths import once");
            imported = preview.Commit(preview.Items, default);
            Check(Fails<InvalidOperationException>(() => preview.Commit(preview.Items, default)), "cannot import selection twice");
        }
        var read = Library.Scan(data, [], []);
        var copy = read.Sets.Single(s => s.Name == "测试图集✨ (2)");
        Check(Clean() && read.Items.Count == 14 && imported.Length == 2 && File.ReadAllText(keep) == "keep",
              "two-series ZIP import keeps original directory");
        Check(Same(copy.Covers.Single(), gif) && Same(copy.Pictures.Single(x => !x.Gif).Path, png) &&
              Same(Path.Combine(copy.ContentPath, "动态", "02 嗯.gif"), gif) &&
              Previews.MotionFor(copy.Pictures.Single(x => x.Gif).Path, default)?.Images.Count == 30,
              "ZIP round trip keeps nested names, stills, covers and all GIF frames byte for byte");

        var loose = Zip("朋友的表情", ("preview.png", png), ("01.gif", gif), ("02.png", png), ("readme.txt", keep));
        var ordinary = Zip("散图", ("同学/一.png", png), ("同学/二.gif", gif), ("同事/表情.gif", gif));
        var plain = Zip("直接压缩", ("preview", png), ("emotion/动图.gif", gif), ("不要导入.png", png));
        var wrapped = Zip("多层", ("表情存档/data/组名/PREVIEW.PNG", png),
                          ("表情存档/data/组名/EMOTION/hello.gif", gif), ("__MACOSX/._x", png));
        using (var preview = PackImport.Prepare(data, [loose, ordinary, plain, wrapped], null, default))
        {
            Check(preview.Items.Count == 5 && preview.Items.Sum(i => i.Count) == 7 && preview.Skipped == 2 &&
                  preview.Items.Single(i => i.Name == "组名").Count == 1,
                  "multiple ZIPs, plain images, unwrapped emotion, wrappers, case and ignored files");
            var wanted = preview.Items.Single(i => i.Name == "朋友的表情");
            Directory.CreateDirectory(Path.Combine(data, wanted.Name));
            var actual = preview.Commit([wanted], default);
            Check(actual.Single() == "朋友的表情 (2)" && !Directory.Exists(Path.Combine(data, "同学")) &&
                  !Directory.Exists(Path.Combine(data, "直接压缩")), "confirmed subset only, new collision at commit");
            await PanelWindow.CheckActivation(dest, data, actual);
        }

        string legacy = Path.Combine(root, "旧编码.zip");
        using (var zip = ZipFile.Open(legacy, ZipArchiveMode.Create, CodePagesEncodingProvider.Instance.GetEncoding(936)))
            zip.CreateEntryFromFile(png, "中文名/emotion/你好.png");
        using (var preview = PackImport.Prepare(data, [legacy], null, default))
            Check(preview.Items.Single().Name == "中文名", "ZIP legacy Chinese filenames");

        var external = Directory.CreateDirectory(Path.Combine(root, "单独文件夹")).FullName;
        File.Copy(png, Path.Combine(external, "图片.png"));
        var ext = Library.Scan(Path.Combine(root, "不存在"), [external], []).Sets.Single();
        string one = Path.Combine(root, "单独分享.zip");
        PackExport.Write(PackExport.Choices([ext]), one, false, null, default);
        using (var preview = PackImport.Prepare(data, [one], null, default))
            Check(preview.Items.Single().Count == 1 && Same(preview.Items.Single().Icons[0], png),
                  "export secondary folders and use the first picture for a missing cover");

        var drag = Desktop.ForFile(saved);
        Check(PanelWindow.ZipDrops(drag).Single() == saved && PanelWindow.ZipDrops(Desktop.ForFile(png)).Length == 0,
              "accept ZIP file drop and keep sticker dragging distinct");
        var both = new DataObject();
        both.SetData(DataFormats.FileDrop, new[] { plain, wrapped });
        Check(PanelWindow.ZipDrops(both).Length == 2, "multi-file ZIP drop");

        var invalid = Zip("坏图", ("fake.jpg", keep), ("工具.exe", png), ("普通.png", png));
        using (var preview = PackImport.Prepare(data, [invalid], null, default))
            Check(preview.Items.Single().Count == 1 && preview.Skipped == 2, "only genuine allowed images reach the library");
        var mislabeled = Zip("扩展名", ("普通.png", gif), ("另一张.jpg", png));
        using (var preview = PackImport.Prepare(data, [mislabeled], null, default))
        {
            var dir = Path.Combine(preview.Items.Single().Folder, "emotion");
            Check(Same(Path.Combine(dir, "普通.gif"), gif) && Same(Path.Combine(dir, "另一张.png"), png),
                  "correct misleading extensions without changing image bytes");
        }
        var lone = Zip("无图", ("readme.txt", keep));
        Check(Fails<InvalidDataException>(() => PackImport.Prepare(data, [lone], null, default)),
            "ZIP with no stickers is rejected");

        foreach (string name in new[] { "../outside.png", @"bad\..\outside.png", "/root.png",
                                         "C:/bad.png", "image:stream.png", "CON.png", "name./bad.png" })
        {
            var unsafeZip = Zip("危险名-" + Guid.NewGuid().ToString("N"), (name, png));
            Check(Fails<InvalidDataException>(() => PackImport.Prepare(data, [one, unsafeZip], null, default)) &&
                Clean() && !File.Exists(Path.Combine(root, "outside.png")), "reject unsafe ZIP path " + name);
        }
        string wrong = Path.Combine(root, "非压缩包.zip");
        File.WriteAllText(wrong, "not a ZIP");
        Check(Fails<InvalidDataException>(() => PackImport.Prepare(data, [wrong], null, default)) && Clean(),
              "invalid archives do not leave partial folders");
        var dup = Zip("重复", ("p.png", png), ("P.PNG", png));
        Check(Fails<InvalidDataException>(() => PackImport.Prepare(data, [dup], null, default)),
            "ZIP paths are unique on Windows");
        string link = Path.Combine(root, "链接.zip");
        using (var zip = ZipFile.Open(link, ZipArchiveMode.Create))
            zip.CreateEntry("链接.png").ExternalAttributes = unchecked((int)0xA1FF0000);
        Check(Fails<InvalidDataException>(() => PackImport.Prepare(data, [link], null, default)), "reject link entries");
        var damaged = Zip("损坏", ("image.png", png));
        byte[] bytes = File.ReadAllBytes(damaged);
        int offset = bytes.AsSpan().LastIndexOf("PK\x01\x02"u8);
        bytes[offset + 16] ^= 1;
        File.WriteAllBytes(damaged, bytes);
        Check(Fails<InvalidDataException>(() => PackImport.Prepare(data, [damaged], null, default)), "reject bad CRC");
        long size = PackFiles.MaxBytes;
        Check(Fails<InvalidDataException>(() => PackFiles.CheckSize(1, ref size)) &&
              Fails<InvalidDataException>(() => PackFiles.CheckSize(PackFiles.MaxImage + 1, ref size)),
              "per-file and per-batch byte limits");
        Check(Fails<OperationCanceledException>(() => PackImport.Prepare(data, [one], null, new CancellationToken(true))),
              "cancel archive extraction");
        using (var preview = PackImport.Prepare(data, [ordinary], null, default))
        {
            var selected = preview.Items;
            Directory.Move(selected[1].Folder, selected[1].Folder + "-moved");
            Check(Fails<IOException>(() => preview.Commit(selected, default)) &&
                  !Directory.Exists(Path.Combine(data, "同学")) && Directory.Exists(selected[0].Folder),
                  "failed multi-series commit rolls back only newly installed folders");
        }
        Check(Clean() && File.ReadAllText(keep) == "keep", "all ZIP staging cleaned, existing files intact");
    }

    internal static async Task Render(FrameworkElement root, int width, int height, string file)
    {
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();
        await Task.Delay(180);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        root.UpdateLayout();
        var surface = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        var drawing = new DrawingVisual();
        using (var g = drawing.RenderOpen())
            g.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
        surface.Render(drawing);
        surface.Render(root);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(surface));
        using var output = File.Create(file);
        png.Save(output);
    }
}

public partial class PackWindow
{
    internal static async Task CheckView(string dest, string data, List<Series> demo, PackImport preview)
    {
        var export = new PackWindow(data, null, demo, demo[1]);
        var panel = export.PackRoot;
        export.Content = null;
        await PackChecks.Render(panel, 508, 554, Path.Combine(dest, "导出表情包.png"));
        Check(export.choices.Count(c => c.Selected) == 1 && export.choices[0].Item.Source == demo[1] &&
              export.Rows.ItemContainerGenerator.ContainerFromIndex(0) != null, "export preselects current series and renders list");
        Check(export.choices.All(c => c.Placeholder == Visibility.Collapsed), "visible export thumbnails decoded");
        export.SearchPack.Text = "Marisa";
        Check(export.visible.Count == 1 && export.visible.Single().Item.Name == "雾雨魔理沙", "export search aliases");
        export.ToggleResults(export, new RoutedEventArgs());
        export.SearchPack.Clear();
        Check(export.choices.Count(c => c.Selected) == 2, "filtered select all preserves earlier picks");
        export.ToggleResults(export, new RoutedEventArgs());
        export.ToggleResults(export, new RoutedEventArgs());
        Check(!export.ConfirmBtn.IsEnabled && export.choices.All(c => !c.Selected), "disable empty export");
        export.Close();

        var import = new PackWindow(data, ["已分享.zip"], [], null);
        import.batch = preview;
        import.Present(preview.Items, null);
        var receiving = import.PackRoot;
        import.Content = null;
        await PackChecks.Render(receiving, 452, 474, Path.Combine(dest, "导入表情包.png"));
        Check(import.choices.All(c => c.Selected) && import.Advisory.Text.Contains("编号") &&
              import.SelectedCount.Text.Contains("14 张"), "import selection, counts and duplicate notice");
        Check(import.choices.All(c => c.Placeholder == Visibility.Collapsed), "visible ZIP thumbnails decoded");
        import.Close();
    }
}

public partial class PanelWindow
{
    internal static async Task CheckActivation(string dest, string data, string[] names)
    {
        var window = new PanelWindow(new Storage(Path.Combine(dest, "pack-state")), data, true);
        var root = (FrameworkElement)window.Content;
        window.Content = null;
        root.Measure(new Size(670,504));
        root.Arrange(new Rect(0,0,670,504));
        root.UpdateLayout();
        window.started = true;
        await window.ActivateImport(names, 2);
        Check(window.active?.Name == names[0] && window.result.Count == 2 && window.result.Any(s => s.Gif) &&
              window.state.LastSeries == "data/" + names[0], "successful import switches to first installed series");
        window.DropBanner.Visibility = Visibility.Visible;
        await PackChecks.Render(root, 670, 504, Path.Combine(dest, "拖拽预览.png"));
        window.ExitApp();
    }
}
#endif
