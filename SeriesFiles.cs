using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;

namespace Kiku;

internal sealed record CoverImage(string FileName, byte[] Bytes, BitmapSource Thumbnail)
{
    internal static CoverImage Read(string file)
    {
        var info = new FileInfo(file);
        if (!info.Exists || (info.Attributes & FileAttributes.ReparsePoint) != 0 ||
            info.Length is < 4 or > PackFiles.MaxImage)
            throw new InvalidDataException("请选择可读取的本地图片，最大 100 MB。");
        using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return Read(input, info.Extension);
    }

    static CoverImage Read(Stream input, string extension)
    {
        if (!input.CanSeek || input.Length is < 4 or > PackFiles.MaxImage)
            throw new InvalidDataException("封面文件为空或超过了 100 MB。");
        input.Position = 0;
        byte[] bytes = new byte[(int)input.Length];
        input.ReadExactly(bytes);
        using var stream = new MemoryStream(bytes, false);
        var thumbnail = Previews.Decode(stream, out var format);
        string? name = PackFiles.ImageName("preview" + extension, format, true);
        if (thumbnail == null || name == null)
            throw new InvalidDataException("无法识别这张图片，请尝试其他封面。");
        return new(name.ToLowerInvariant(), bytes, thumbnail);
    }

    internal static CoverImage First(PictureOffer offer)
    {
        foreach (var picture in offer.Pictures)
            foreach (var source in picture.OrderByDescending(FriendCollection.Gif))
                try { return Read(source.Content, source.Extension); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException) { }
        throw new InvalidDataException("没有可读取的图片，请先打开原图再试。");
    }
}

internal sealed record SeriesRequest(Series? Source, string Name, string Keywords, bool Pinned,
                                      CoverImage? Cover, bool Edit = true)
{
    internal static SeriesRequest Collect(Series? group, Profile profile) =>
        new(group, group?.Name ?? profile.InboxName, "", false, null, false);
}

internal sealed record SeriesResult(Profile Settings, string Id, string Name, CollectionResult? Pictures);

internal static class SeriesFiles
{
    internal static string ValidName(string text)
    {
        string name = text.Trim();
        if (name.Length == 0) throw new InvalidDataException("请输入系列名称。");
        try { return PackFiles.Part(name); }
        catch (InvalidDataException)
        {
            throw new InvalidDataException("名称不能使用保留字、末尾的点或 \\ / : * ? \" < > | 等字符。");
        }
    }

    static string Under(string parent, string part) => PackFiles.Under(parent, PackFiles.Part(part));

    static void RequireFolder(string path)
    {
        if (!Directory.Exists(path)) throw new IOException("原系列已移走或被改名，请刷新后再试。");
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("不能修改链接目录，请换成普通文件夹。");
    }

    // Never rename or move a user-added external directory. Its display name is
    // stored in the profile. Writes to it are limited to its own images and cover.
    static void VerifySource(string data, Series source, Profile current)
    {
        if (source.InData)
        {
            if (!Profile.Case.Equals(source.Folder, Under(data, source.Name)) ||
                !Profile.Case.Equals(source.Id, "data/" + source.Name))
                throw new IOException("系列目录与表情库不一致，请刷新后再试。");
        }
        else if (!current.Folders.Any(f => Profile.Case.Equals(Path.TrimEndingDirectorySeparator(f), source.Folder)) ||
            !Profile.Case.Equals(source.Id, "extra/" + source.Folder) ||
            Library.ContainsFolder(data, source.Folder) || Library.ContainsFolder(source.Folder, data))
            throw new IOException("额外文件夹已移出列表，请刷新后再试。");
        RequireFolder(source.Folder);
    }

    // Roll back only operations performed by this save. A directory created here
    // is removed only if still empty. Existing covers are retained outside data.
    internal sealed class Changes
    {
        readonly Stack<Action> undo = new();
        internal void CreatedFile(string path) => undo.Push(() => File.Delete(path));
        internal void Ensure(string path)
        {
            if (Directory.Exists(path)) { RequireFolder(path); return; }
            Directory.CreateDirectory(path);
            RequireFolder(path);
            undo.Push(() => Directory.Delete(path, false));
        }
        internal void CreateSeries(string root)
        {
            var tmp = Path.Combine(Path.GetDirectoryName(root)!, ".new-" + Guid.NewGuid().ToString("N"));
            Ensure(tmp);
            MoveDirectory(tmp, root);
        }
        internal void MoveDirectory(string from, string to)
        {
            Directory.Move(from, to);
            undo.Push(() => Directory.Move(to, from));
        }

        static bool SameBytes(string path, ReadOnlySpan<byte> image)
        {
            using var source = File.OpenRead(path);
            if (source.Length != image.Length) return false;
            Span<byte> buffer = stackalloc byte[8192];
            while (!image.IsEmpty)
            {
                var part = buffer[..Math.Min(buffer.Length, image.Length)];
                source.ReadExactly(part);
                if (!part.SequenceEqual(image[..part.Length])) return false;
                image = image[part.Length..];
            }
            return true;
        }

        internal void ReplaceCover(string root, string data, CoverImage cover)
        {
            string path = Under(root, cover.FileName);
            using var input = new MemoryStream(cover.Bytes, false);
            if (PackFiles.ImageName(cover.FileName, Previews.Validate(input), true) != cover.FileName)
                throw new InvalidDataException("这张图片无法用作封面。");
            string[] prior = Directory.EnumerateFiles(root).Where(Library.IsCover).ToArray();
            foreach (string file in prior)
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("原封面是链接，请换成普通图片后再试。");
            if (prior.Length == 1 && Profile.Case.Equals(prior[0], path) && SameBytes(prior[0], cover.Bytes)) return;
            if (prior.Length > 0)
            {
                string support = Path.Combine(Path.GetDirectoryName(data)!, "数据");
                string backups = Path.Combine(support, "封面备份");
                string copy = Path.Combine(backups, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" +
                    Guid.NewGuid().ToString("N")[..8] + "-" + Path.GetFileName(root));
                bool prepared = false;
                foreach (string file in prior)
                {
                    // A text file with a matching basename isn't an old cover.
                    if (!Profile.Case.Equals(path, file) && Previews.Inspect(file) == null) continue;
                    if (!prepared)
                    {
                        Ensure(support);
                        Ensure(backups);
                        if (Path.GetFileName(copy).Length > 245)
                            copy = Path.Combine(backups, Guid.NewGuid().ToString("N"));
                        Ensure(copy);
                        prepared = true;
                    }
                    string backup = Under(copy, Path.GetFileName(file));
                    File.Move(file, backup);
                    undo.Push(() => File.Move(backup, file));
                }
            }
            string temp = Under(root, ".cover-" + Guid.NewGuid().ToString("N") + ".tmp");
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                CreatedFile(temp);
                stream.Write(cover.Bytes);
            }
            File.Move(temp, path);
            undo.Pop();
            CreatedFile(path);
        }

        internal bool Rollback()
        {
            bool ok = true;
            while (undo.TryPop(out var restore))
                try { restore(); }
                catch (Exception) { ok = false; }
            return ok;
        }
    }

    internal static SeriesResult Commit(string data, Profile current, Storage store, SeriesRequest request,
                                        PictureOffer? incoming = null)
    {
        var source = request.Source;
        var name = request.Edit ? ValidName(request.Name) : PackFiles.Part(request.Name);
        if (!request.Edit && (incoming == null || name != (source?.Name ?? current.InboxName)))
            throw new InvalidDataException("请选择要保存到的系列。");
        data = Path.TrimEndingDirectorySeparator(Path.GetFullPath(data));
        var changes = new Changes();
        try
        {
            changes.Ensure(data);
            if (source != null) VerifySource(data, source, current);
            bool managed = source?.InData != false;
            string root = managed ? Under(data, name) : source!.Folder;
            string id = managed ? "data/" + name : source!.Id;
            var profile = current.Copy();
            if (request.Edit)
                profile.EditSeries(source, id, name, request.Keywords, request.Pinned);
            else profile.LastSeries = id;

            bool rename = managed && source != null && source.Name != name;
            if (source == null || rename)
            {
                bool casing = source != null && Profile.Case.Equals(name, source.Name);
                if (!casing && (Path.Exists(root) || PackFiles.Existing(data).Contains(name)))
                    throw new InvalidDataException("已有同名系列或文件，请换个名称。");
                if (source == null)
                    changes.CreateSeries(root);
                else
                {
                    string origin = source.Folder;
                    if (casing)
                    {
                        string swap = Under(data, ".rename-" + Guid.NewGuid().ToString("N"));
                        changes.MoveDirectory(origin, swap);
                        origin = swap;
                    }
                    changes.MoveDirectory(origin, root);
                }
            }
            RequireFolder(root);
            string payload = Path.Combine(root, "emotion");
            if (!managed && Profile.Case.Equals(source!.ContentPath, root))
            {
                if (Directory.Exists(payload) && incoming != null)
                    throw new IOException("系列目录结构已变化，请刷新后再试。");
                payload = root;
            }
            if (managed) changes.Ensure(payload);
            else if (incoming != null) RequireFolder(payload);

            if (request.Cover != null) changes.ReplaceCover(root, data, request.Cover);
            CollectionResult? result = null;
            if (incoming != null)
            {
                result = FriendCollection.SaveTo(root, incoming, () => payload,
                    managed && request.Cover == null && source is not { Pictures.Count: > 0 }, changes.CreatedFile);
                if (result.Focus == null)
                    throw new InvalidDataException("未读取到有效图片，请打开原图后再试。");
            }
            if (!store.Write(profile)) throw new IOException("无法写入偏好，未保存系列更改。请检查目录权限。");
            return new(profile, id, name, result);
        }
        catch (Exception ex)
        {
            if (!changes.Rollback())
                throw new IOException("操作未完成，部分文件无法还原。请检查系列目录和「数据\\封面备份」。", ex);
            throw;
        }
    }
}
