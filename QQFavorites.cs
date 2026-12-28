using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace Kiku;

// Only the personal emoji originals are eligible. Never walk a chat store or
// infer favorites from thumbnails, market stickers or received messages.
internal static class QQFavorites
{
    internal const string SeriesName = "QQ 收藏";
    static readonly string[] Personal = ["personal_emoji", "personal-emoji"];
    static readonly EnumerationOptions Direct = new()
    {
        RecurseSubdirectories = false, IgnoreInaccessible = false,
        AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System
    };

    internal static bool IsOriginals(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
            Path.GetPathRoot(path) is not { Length: 3 }) return false;
        try
        {
            var d = new DirectoryInfo(path);
            return Profile.Case.Equals(d.Name, "Ori") && d.Parent != null && Personal.Contains(d.Parent.Name, Profile.Case);
        }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException) { return false; }
    }

    internal static bool Accessible(string folder)
    {
        if (!IsOriginals(folder)) return false;
        try
        {
            for (DirectoryInfo? d = new(folder); d != null; d = d.Parent)
                if (!d.Exists || (d.Attributes & FileAttributes.ReparsePoint) != 0) return false;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    internal static string[] DefaultRoots() => new[]
    {
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents")
    }.Where(Path.IsPathFullyQualified).Select(d => Path.Combine(d, "Tencent Files")).Distinct(Profile.Case).ToArray();

    internal static List<string> Discover(IEnumerable<string> roots)
    {
        var found = new HashSet<string>(Profile.Case);
        void Add(string folder)
        {
            if (Accessible(folder)) found.Add(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)));
        }
        void Account(string folder)
        {
            foreach (string name in Personal)
                Add(Path.Combine(folder, "nt_qq", "nt_data", "Emoji", name, "Ori"));
        }
        foreach (var path in roots.Distinct(Profile.Case))
        {
            try
            {
                if (!Path.IsPathFullyQualified(path) || Path.GetPathRoot(path) is not { Length: 3 }) continue;
                var folder = new DirectoryInfo(path);
                if (!folder.Exists || (folder.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (IsOriginals(path)) { Add(path); continue; }
                if (Personal.Contains(folder.Name, Profile.Case)) { Add(Path.Combine(path, "Ori")); continue; }
                string? parent = folder.Name.ToLowerInvariant() switch
                {
                    "emoji" => path,
                    "nt_data" => Path.Combine(path, "Emoji"),
                    "nt_qq" => Path.Combine(path, "nt_data", "Emoji"),
                    _ => null
                };
                if (parent != null)
                {
                    foreach (string name in Personal) Add(Path.Combine(parent, name, "Ori"));
                    continue;
                }
                Account(path);
                foreach (var account in folder.EnumerateDirectories("*", Direct))
                    if (account.Name.Length is >= 5 and <= 14 && account.Name.All(char.IsAsciiDigit))
                        Account(account.FullName);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        return found.OrderBy(x => x, Profile.Case).ToList();
    }

    internal static string? DefaultFolder(Profile profile, IReadOnlyList<string> found)
    {
        // A missing selected account must never silently switch to another one.
        if (profile.QQImports.Count > 0)
            return found.FirstOrDefault(x => Profile.Case.Equals(profile.QQImports[0].Folder, x));
        return found.Count == 1 ? found[0] : null;
    }

    internal static string Label(string folder)
    {
        string? account = new DirectoryInfo(folder).Parent?.Parent?.Parent?.Parent?.Parent?.Name;
        return account is { Length: >= 5 and <= 14 } && account.All(char.IsAsciiDigit)
            ? "QQ 账号 · 尾号 " + account[^4..] : "QQ 自定义存储目录";
    }

    static string[] Originals(string folder)
    {
        if (!Accessible(folder))
            throw new InvalidDataException("未找到 QQ 收藏原图目录。请打开 QQ 收藏后，在「QQ 收藏设置」中选择目录。");
        return Directory.EnumerateFiles(folder, "*", Direct)
            .Where(f => Path.GetExtension(f).ToLowerInvariant() is not (".tmp" or ".temp" or ".part" or ".download" or ".crdownload" or ".bak"))
            .OrderBy(f => f, Profile.Case).ToArray();
    }

    internal static int Count(string folder)
    {
        try { return Originals(folder).Length; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return 0; }
    }

    internal static QQImportLink Link(Profile state, string data, string folder)
    {
        var known = state.QQImports.FirstOrDefault(x => Profile.Case.Equals(x.Folder, folder));
        // An empty first scan records a source, but has not created a series yet.
        // An identically named series created in the meantime belongs to the user.
        if (known != null && (known.Imported.Count > 0 || !Path.Exists(Path.Combine(data, known.Name))))
            return new() { Folder = folder, Name = known.Name, Imported = new(known.Imported, Profile.Case) };
        var names = PackFiles.Existing(data);
        names.Add(state.InboxName);
        foreach (var link in state.QQImports) names.Add(link.Name);
        return new() { Folder = folder, Name = PackFiles.Reserve(names, SeriesName, data) };
    }

    // WIC can decode a first frame before QQ finishes the rest of a GIF.
    // Require end markers for the cache's three usual formats.
    static bool Complete(ReadOnlySpan<byte> buffer)
    {
        ReadOnlySpan<byte> jpegEnd = [0xff, 0xd9], pngEnd = [0x49, 0x45, 0x4e, 0x44, 0xae, 0x42, 0x60, 0x82];
        while (buffer.Length > 4 && buffer[^1] is 0x00 or 0x0a or 0x0d) buffer = buffer[..^1];
        if (buffer.StartsWith("GIF89a"u8) || buffer.StartsWith("GIF87a"u8))
            return buffer.EndsWith("\0;"u8);
        if (buffer[0] == 0x89 && buffer[1..4].SequenceEqual("PNG"u8))
            return buffer.LastIndexOf(pngEnd) >= 0;
        if (buffer[0] == 0xff && buffer[1] == 0xd8)
            return buffer.LastIndexOf(jpegEnd) >= 0;
        return true;
    }

    // QQ may put a GIF or PNG in a .jpg file. Identify by content and only keep
    // a single original in memory. Locked/incomplete files are retried next time.
    static string? ReadFile(string path, MemoryStream bytes, CancellationToken token)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0) return null;
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                65536, FileOptions.SequentialScan);
            if (input.Length is < 4 or > PackFiles.MaxImage) return null;
            int length = (int)input.Length;
            bytes.SetLength(length);
            var buffer = bytes.GetBuffer().AsSpan(0, length);
            for (int offset = 0; offset < length; offset += 131072)
            {
                token.ThrowIfCancellationRequested();
                input.ReadExactly(buffer.Slice(offset, Math.Min(length - offset, 131072)));
            }
            if (input.Length != length || !Complete(buffer)) return null;
            return Convert.ToHexString(SHA256.HashData(buffer));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static QQBatch Prepare(string data, Profile snapshot, string folder, CancellationToken token,
        Action<PackProgress>? progress = null)
    {
        token.ThrowIfCancellationRequested();
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        data = Path.TrimEndingDirectorySeparator(Path.GetFullPath(data));
        if (Library.ContainsFolder(data, folder) || Library.ContainsFolder(folder, data))
            throw new InvalidDataException("QQ 收藏原图目录不能和表情库重叠。");
        string[] files = Originals(folder);
        var link = Link(snapshot, data, folder);
        var batch = new QQBatch(link);
        try
        {
            string root = PackFiles.Under(data, PackFiles.Part(link.Name));
            string payload = Path.Combine(root, "emotion");
            FriendCollection.Contents? index = null;
            using var bytes = new MemoryStream();
            for (int i = 0; i < files.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                if (i % 12 == 0 || i + 1 == files.Length) progress?.Invoke(new("正在检查 QQ 收藏", i + 1, files.Length));
                var digest = ReadFile(files[i], bytes, token);
                if (digest == null) { batch.Skipped++; continue; }
                if (link.Imported.Contains(digest)) { batch.Known++; continue; }
                var safe = PackFiles.ImageName("image", Previews.Validate(bytes), false);
                if (safe == null) { batch.Skipped++; continue; }
                token.ThrowIfCancellationRequested();
                bool newSeries = false;
                if (index == null)
                {
                    batch.Changes.Ensure(data);
                    newSeries = !Directory.Exists(root);
                    if (newSeries) batch.Changes.CreateSeries(root);
                    else batch.Changes.Ensure(root);
                    batch.Changes.Ensure(payload);
                    index = new FriendCollection.Contents(payload, false);
                }
                string extension = Path.GetExtension(safe);
                string target = index.Save(root, payload, bytes, extension, digest, batch.Changes.CreatedFile, out bool duplicate);
                link.Imported.Add(digest);
                batch.Changed = true;
                if (duplicate) { batch.Known++; continue; }
                batch.Added++;
                if (extension == ".gif") batch.Gifs++;
                batch.Focus ??= target;
                if (newSeries)
                {
                    string cover = Path.Combine(root, "preview" + extension);
                    FriendCollection.Publish(root, cover, bytes);
                    batch.Changes.CreatedFile(cover);
                }
            }
            token.ThrowIfCancellationRequested();
            return batch;
        }
        catch { batch.Dispose(); throw; }
    }
}
