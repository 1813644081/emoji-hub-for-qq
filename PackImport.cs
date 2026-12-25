using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;

namespace Kiku;

// Decode into a private staging directory on the same volume as data. Only selected
// directories are moved into data, and no pre-existing directory is ever merged.
internal sealed class PackImport : IDisposable
{
    readonly string data;
    readonly string staging;
    readonly HashSet<string> reserved;
    readonly List<PackItem> items = new();
    readonly byte[] buffer = new byte[81920];
    int fileCount, groupCount, archiveCount;
    long totalBytes;
    bool closed, committed;
    internal IReadOnlyList<PackItem> Items => items;
    internal int Skipped { get; private set; }
    internal int UnusedArchives { get; private set; }

    PackImport(string destination)
    {
        data = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        reserved = PackFiles.Existing(data);
        staging = Path.Combine(Path.GetDirectoryName(data)!, ".emoji-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
    }

    internal static PackImport Prepare(string data, IReadOnlyList<string> files,
                                      IProgress<PackProgress>? progress, CancellationToken token)
    {
        if (files.Count is 0 or > PackFiles.MaxArchives)
            throw new InvalidDataException("每次可选择 1 至 100 个 ZIP 压缩包。");
        var batch = new PackImport(data);
        try
        {
            var distinct = files.Select(Path.GetFullPath).Distinct(Profile.Case).ToArray();
            foreach (string file in distinct)
            {
                token.ThrowIfCancellationRequested();
                if (!Profile.Case.Equals(Path.GetExtension(file), ".zip"))
                    throw new InvalidDataException("请选择 ZIP 压缩包。");
                int before = batch.items.Count;
                batch.ReadArchive(file, distinct.Length, progress, token);
                if (batch.items.Count == before) batch.UnusedArchives++;
                batch.archiveCount++;
            }
            token.ThrowIfCancellationRequested();
            if (batch.items.Count == 0)
                throw new InvalidDataException("没有找到可用的表情。请选择包含 emotion 文件夹或图片的 ZIP，确认图片能在本机打开。");
            return batch;
        }
        catch
        {
            batch.Dispose();
            throw;
        }
    }

    sealed record Input(ZipArchiveEntry Entry, string[] Parts)
    {
        internal string FileName => Parts[^1];
        internal string Prefix(int length) => string.Join('/', Parts.Take(length));
    }

    static ZipArchive OpenZip(Stream stream)
    {
        ZipArchive Open(Encoding encoding)
        {
            stream.Position = 0;
            var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true, encoding);
            try
            {
                _ = zip.Entries.Count;
                return zip;
            }
            catch
            {
                zip.Dispose();
                throw;
            }
        }

        try { return Open(new UTF8Encoding(false, true)); }
        catch (DecoderFallbackException)
        {
            // Older Chinese ZIP tools often omit the UTF-8 flag.
            var chinese = CodePagesEncodingProvider.Instance.GetEncoding(936,
                EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            if (chinese == null) throw;
            return Open(chinese);
        }
    }

    void ReadArchive(string file, int count, IProgress<PackProgress>? progress, CancellationToken token)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > PackFiles.MaxZip)
            throw new InvalidDataException("压缩包太大，请分成小于 1 GiB 的 ZIP 文件再试。");
        using var zip = OpenZip(stream);
        if (zip.Entries.Count > PackFiles.MaxFiles - fileCount)
            throw new InvalidDataException("ZIP 内的项目超过 16,000 个，请分批导入。");
        fileCount += zip.Entries.Count;
        var inputs = new List<Input>();
        var names = new HashSet<string>(Profile.Case);
        var roots = new HashSet<string>(Profile.Case);
        foreach (var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            if (entry.IsEncrypted) throw new InvalidDataException("请先移除 ZIP 密码，再导入表情包。");
            int unixType = (entry.ExternalAttributes >> 16) & 0xf000;
            if ((entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0 ||
                unixType is not (0 or 0x8000 or 0x4000))
                throw new InvalidDataException("压缩包包含链接或特殊文件，无法导入。");
            PackFiles.CheckSize(entry.Length, ref totalBytes);
            if (entry.FullName is "./" or ".\\") continue;
            var parts = PackFiles.Parts(entry.FullName);
            if (!names.Add(string.Join('/', parts)))
                throw new InvalidDataException("ZIP 中存在重名路径，请重新打包。");
            if (parts[0] == "__MACOSX" || parts[^1].StartsWith("._", StringComparison.Ordinal)) continue;
            bool directory = entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\');
            for (int i = 0; i < parts.Length - (directory ? 0 : 1); i++)
                if (Profile.Case.Equals(parts[i], "emotion"))
                    roots.Add(string.Join('/', parts.Take(i)));
            if (directory) continue;
            if (!PackFiles.MayBeImage(parts[^1])) { Skipped++; continue; }
            inputs.Add(new Input(entry, parts));
        }

        // Standard layout: [wrapper/]series/{preview.*,emotion/...}. Also accept a
        // single unwrapped pack or one or more plain image folders for interoperability.
        string fallback = Path.GetFileNameWithoutExtension(file);
        var groups = new Dictionary<string, List<(Input File, bool Cover, string[] Folders)>>(Profile.Case);
        foreach (var input in inputs)
        {
            var parts = input.Parts;
            int parent = parts.Length - 1;
            int start;
            string prefix;
            bool cover;
            if (roots.Count != 0)
            {
                int at = Array.FindIndex(parts, 0, parent, p => Profile.Case.Equals(p, "emotion"));
                if (at == 0 && roots.Contains(parts[0]) && parent > 0 &&
                    (parent == 1 && Library.IsCover(input.FileName) ||
                     parent >= 2 && Profile.Case.Equals(parts[1], "emotion")))
                    at = parent == 1 ? -1 : 1;  // A series may itself be called "emotion".
                cover = at < 0 && Library.IsCover(input.FileName) && roots.Contains(input.Prefix(parent));
                if (at < 0 && !cover) { Skipped++; continue; }
                prefix = input.Prefix(cover ? parent : at);
                start = cover ? parent : at + 1;
            }
            else
            {
                start = Math.Min(parent, parent >= 2 && Profile.Case.Equals(parts[0], "data") ? 2 : 1);
                prefix = input.Prefix(start);
                cover = start == parent && Library.IsCover(input.FileName);
            }
            if (parent - start > 32)
                throw new InvalidDataException("表情子文件夹超过 32 层，请简化后重试。");
            if (!groups.TryGetValue(prefix, out var list))
            {
                if (++groupCount > PackFiles.MaxSeries)
                    throw new InvalidDataException("一次最多导入 1,000 个系列，请分批操作。");
                groups.Add(prefix, list = new());
            }
            list.Add((input, cover, parts[start..parent]));
        }

        using var scratch = new MemoryStream();
        int position = 0;
        foreach (var (prefix, entries) in groups)
        {
            token.ThrowIfCancellationRequested();
            string original = prefix.Length == 0 ? fallback : prefix.Split('/')[^1];
            string folder = Path.Combine(staging, $"set-{items.Count:D5}-{Guid.NewGuid():N}");
            string payload = Directory.CreateDirectory(Path.Combine(folder, "emotion")).FullName;
            string? coverPath = null, first = null;
            int pictures = 0;
            foreach (var (input, cover, dirs) in entries.OrderBy(p => p.File.Entry.FullName, Library.Natural))
            {
                token.ThrowIfCancellationRequested();
                position++;
                progress?.Report(new PackProgress(original, archiveCount * 1000 + position * 1000 / inputs.Count, count * 1000));
                if (cover && coverPath != null) { Skipped++; continue; }

                // Do not extract archive paths or use the supplied extension on disk.
                scratch.SetLength(0);
                Extract(input.Entry, scratch, token);
                string? name = PackFiles.ImageName(input.FileName, Previews.Validate(scratch), cover);
                if (name == null)
                {
                    Skipped++;
                    continue;
                }
                string output = cover ? PackFiles.Under(folder, name)
                                      : PackFiles.Under(payload, Path.Combine([.. dirs, name]));
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                if (Path.Exists(output))
                    throw new InvalidDataException($"「{original}」中有同名图片，请重新打包。");
                using (var target = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    scratch.WriteTo(target);
                if (cover) coverPath = output;
                else { first ??= output; pictures++; }
            }
            if (first == null) { if (coverPath != null) Skipped++; continue; }
            string resolved = PackFiles.Reserve(reserved, original, data);
            items.Add(new PackItem(resolved, original, Library.SeriesTerms(original),
                                   [coverPath ?? first], pictures, folder));
        }
    }

    // ZipArchiveEntry exposes the expected CRC, but a short or damaged stream
    // must never be accepted just because a decoder can still read the header.
    static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(value =>
    {
        uint crc = (uint)value;
        for (int bit = 0; bit < 8; bit++)
            crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xedb88320u);
        return crc;
    }).ToArray();

    void Extract(ZipArchiveEntry entry, Stream output, CancellationToken token)
    {
        using var input = entry.Open();
        long actual = 0;
        uint crc = uint.MaxValue;
        int n;
        while ((n = input.Read(buffer)) > 0)
        {
            token.ThrowIfCancellationRequested();
            actual += n;
            if (actual > entry.Length)
                throw new InvalidDataException("压缩包的实际大小与目录不符，已中止导入。");
            for (int i = 0; i < n; i++) crc = CrcTable[(crc ^ buffer[i]) & 255] ^ (crc >> 8);
            output.Write(buffer, 0, n);
        }
        if (actual != entry.Length || ~crc != entry.Crc32)
            throw new InvalidDataException("ZIP 文件校验失败，请重新获取完整的压缩包。");
    }

    internal string[] Commit(IReadOnlyList<PackItem> selected, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        if (committed || selected.Count == 0 || selected.Distinct().Count() != selected.Count ||
            selected.Any(row => !items.Contains(row)))
            throw new InvalidOperationException("请选择待导入的系列。");

        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(data);
        var taken = PackFiles.Existing(data);
        var moves = new List<(string Source, string Target)>();
        var installed = new List<string>();
        try
        {
            foreach (var row in selected)
            {
                token.ThrowIfCancellationRequested();
                // Keep the name shown in the preview unless it became occupied meanwhile.
                string proposed = taken.Contains(row.Name) ? row.OriginalName : row.Name;
                string name = PackFiles.Reserve(taken, proposed, data);
                string target = PackFiles.Under(data, name);
                Directory.Move(row.Folder, target);
                moves.Add((row.Folder, target));
                installed.Add(name);
            }
            token.ThrowIfCancellationRequested();
            committed = true;
            return installed.ToArray();
        }
        catch
        {
            // Only reverse moves made by this call. Never remove a destination tree.
            bool partial = false;
            for (int i = moves.Count - 1; i >= 0; i--)
            {
                try { Directory.Move(moves[i].Target, moves[i].Source); }
                catch (IOException) { partial = true; }
                catch (UnauthorizedAccessException) { partial = true; }
            }
            if (partial) throw new IOException("部分新系列被占用，无法撤回。请按 F5 并检查 data 文件夹。");
            throw;
        }
    }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        try
        {
            // This is the private, randomly named sibling of data created in our constructor.
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
