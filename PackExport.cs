using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;

namespace Kiku;

internal static class PackExport
{
    internal static List<PackItem> Choices(IEnumerable<Series> series)
    {
        var result = new List<PackItem>();
        var used = new HashSet<string>(Profile.Case);
        foreach (var group in series)
        {
            if (group.Pictures.Count == 0) continue;
            var name = PackFiles.Reserve(used, group.Name);
            result.Add(new PackItem(name, group.Name, group.Terms, group.Icons.ToArray(),
                                    group.Pictures.Count, group.Folder, group));
        }
        return result;
    }

    // Do not follow a junction or a symlink added since the last library scan.
    static void VerifyPath(string root, string path)
    {
        if (!Library.ContainsFolder(root, path))
            throw new InvalidDataException("原图已经移出系列，请刷新表情库。");
        for (string? part = path; part != null; part = Path.GetDirectoryName(part))
        {
            if ((File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("为避免分享其他文件夹中的内容，请用原图替代链接。");
            if (Profile.Case.Equals(part, root)) return;
        }
        throw new InvalidDataException("无法确认原图所在目录。");
    }

    // Write beside the destination and publish only a completely closed ZIP.
    internal static void Write(IReadOnlyList<PackItem> selected, string output, bool replace,
                               IProgress<PackProgress>? progress, CancellationToken token)
    {
        if (selected.Count is 0 or > PackFiles.MaxSeries)
            throw new InvalidDataException("每次可以导出 1 至 1,000 个系列。");
        int total = selected.Sum(s => s.Count + 1);
        if (total > PackFiles.MaxFiles)
            throw new InvalidDataException("含封面最多可导出 16,000 个文件，请分批选择。");
        output = Path.GetFullPath(output);
        if (!Profile.Case.Equals(Path.GetExtension(output), ".zip"))
            throw new InvalidDataException("请保存为 .zip 文件。");

        string temp = Path.Combine(Path.GetDirectoryName(output)!, ".表情快发-" + Guid.NewGuid().ToString("N") + ".tmp");
        var names = new HashSet<string>(Profile.Case);
        byte[] buffer = new byte[81920];
        long totalBytes = 0;
        int done = 0;
        bool created = false;
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                using var zip = new ZipArchive(file, ZipArchiveMode.Create, false, Encoding.UTF8);
                foreach (var row in selected)
                {
                    token.ThrowIfCancellationRequested();
                    var group = row.Source ?? throw new InvalidOperationException("缺少系列来源。");
                    string folder = PackFiles.Part(row.Name);
                    string? cover = null;
                    foreach (string candidate in group.Covers)
                    {
                        if (!File.Exists(candidate)) continue;
                        VerifyPath(group.Folder, candidate);
                        if (PackFiles.ImageName(candidate, Previews.Inspect(candidate), true) != null &&
                            Previews.Read(candidate) != null)
                        {
                            cover = candidate;
                            break;
                        }
                    }

                    void Add(string path, bool isCover)
                    {
                        token.ThrowIfCancellationRequested();
                        VerifyPath(group.Folder, path);
                        using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                        PackFiles.CheckSize(source.Length, ref totalBytes);
                        string? safe = PackFiles.ImageName(Path.GetFileName(path), Previews.Validate(source), isCover);
                        if (safe == null)
                            throw new InvalidDataException($"「{group.Name}」有无法读取的图片，请按 F5 刷新后重试。");

                        string relative = safe;
                        if (!isCover)
                        {
                            var parts = PackFiles.Parts(Path.GetRelativePath(group.ContentPath, path));
                            parts[^1] = safe;
                            relative = "emotion/" + string.Join('/', parts);
                        }
                        string entryName = folder + "/" + relative;
                        PackFiles.Parts(entryName);
                        if (!names.Add(entryName))
                            throw new InvalidDataException($"「{group.Name}」有同名图片，请重命名后再导出。");
                        var entry = zip.CreateEntry(entryName, CompressionLevel.Fastest);
                        using var target = entry.Open();
                        source.Position = 0;
                        int read;
                        while ((read = source.Read(buffer)) != 0)
                        {
                            token.ThrowIfCancellationRequested();
                            target.Write(buffer, 0, read);
                        }
                        progress?.Report(new PackProgress(group.Name, ++done, total));
                    }

                    Add(cover ?? group.Pictures[0].Path, true);
                    foreach (var sticker in group.Pictures) Add(sticker.Path, false);
                }
            }
            token.ThrowIfCancellationRequested();
            File.Move(temp, output, replace);
            created = false;
        }
        finally
        {
            if (created) File.Delete(temp);
        }
    }
}
