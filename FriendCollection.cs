using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace Kiku;

// A single picture can have several clipboard representations. Save just one of them.
internal sealed record PictureSource(Stream Content, string Extension, bool BitmapOnly = false);

internal sealed class PictureOffer : IDisposable
{
    internal const int Limit = 100;
    internal List<List<PictureSource>> Pictures { get; } = new();
    internal int Rejected { get; set; }
    internal bool HasData => Pictures.Count > 0 || Rejected > 0;

    public void Dispose()
    {
        foreach (var source in Pictures.SelectMany(p => p)) source.Content.Dispose();
        Pictures.Clear();
    }
}

internal sealed record CollectionResult(int Saved, int Duplicates, int Skipped, int Bitmaps,
                                        string? Focus, bool CoverFailed);

internal static class FriendCollection
{
    internal const string Name = "群友表情包";
    internal const string Id = "data/" + Name;

    internal static void EnsureDirectory(string path)
    {
        var info = Directory.CreateDirectory(path);
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("系列目录是链接，请换成普通文件夹。");
    }

    internal static string Ensure(string data, string name = Name)
    {
        string root = PackFiles.Under(data, PackFiles.Part(name));
        string payload = Path.Combine(root, "emotion");
        EnsureDirectory(data);
        EnsureDirectory(root);
        EnsureDirectory(payload);
        return payload;
    }

    // Ignore filenames when comparing. This also recognizes files the user renamed.
    internal sealed class Contents
    {
        readonly ILookup<long, FileInfo> bySize;
        readonly Dictionary<long, Dictionary<string, string>> indexed = new();

        public Contents(string directory, bool flat)
        {
            var options = new EnumerationOptions
            {
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
                RecurseSubdirectories = true,
                MaxRecursionDepth = 32
            };
            bySize = new DirectoryInfo(directory).EnumerateFiles("*", options)
                .Where(file => !flat || !Library.IsCover(file.Name)).ToLookup(file => file.Length);
        }

        Dictionary<string, string> OfSize(long size)
        {
            if (indexed.TryGetValue(size, out var hashes)) return hashes;
            hashes = new Dictionary<string, string>();
            foreach (var file in bySize[size])
            {
                try
                {
                    using var input = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                    hashes.TryAdd(Convert.ToHexString(SHA256.HashData(input)), file.FullName);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            indexed.Add(size, hashes);
            return hashes;
        }

        // Both drag-and-drop and QQ import use the same, content-based index.
        internal string Save(string root, string payload, MemoryStream bytes, string extension,
            string hash, Action<string>? created, out bool duplicate)
        {
            var known = OfSize(bytes.Length);
            if (known.TryGetValue(hash, out string? existing) && File.Exists(existing))
            {
                duplicate = true;
                return existing;
            }
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            string stem = stamp + "-" + hash[..12];
            string target = Path.Combine(payload, stem + extension);
            for (int n = 2; Path.Exists(target); n++) target = Path.Combine(payload, stem + "-" + n + extension);
            Publish(root, target, bytes);
            created?.Invoke(target);
            known[hash] = target;
            duplicate = false;
            return target;
        }
    }

    // The temporary file is outside emotion. The watcher cannot see a partial sticker.
    internal static void Publish(string root, string destination, MemoryStream bytes)
    {
        string temp = Path.Combine(root, ".receiving-" + Guid.NewGuid().ToString("N") + ".tmp");
        bool owned = false;
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                owned = true;
                bytes.WriteTo(file);
            }
            File.Move(temp, destination);
            owned = false;
        }
        finally
        {
            if (owned) File.Delete(temp);
        }
    }

    internal static bool Gif(PictureSource source)
    {
        try
        {
            var stream = source.Content;
            if (!stream.CanSeek || stream.Length < 6) return false;
            stream.Position = 0;
            Span<byte> signature = stackalloc byte[6];
            stream.ReadExactly(signature);
            return signature.SequenceEqual("GIF89a"u8) || signature.SequenceEqual("GIF87a"u8);
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    static string? Read(PictureSource source, MemoryStream bytes)
    {
        try
        {
            var stream = source.Content;
            if (!stream.CanSeek || stream.Length is < 4 or > PackFiles.MaxImage) return null;
            int length = (int)stream.Length;
            stream.Position = 0;
            bytes.SetLength(length);
            stream.ReadExactly(bytes.GetBuffer().AsSpan(0, length));
            var format = Previews.Validate(bytes);
            var safe = PackFiles.ImageName("image" + source.Extension, format, false);
            return safe == null ? null : Path.GetExtension(safe).ToLowerInvariant();
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (ArgumentException) { return null; }
    }

    internal static CollectionResult Save(string data, PictureOffer input) =>
        SaveTo(Path.Combine(data, Name), input, () => Ensure(data), true);

    internal static CollectionResult SaveTo(string root, PictureOffer input, Func<string> destination,
                                            bool autoCover, Action<string>? created = null)
    {
        string? payload = null, focus = null;
        int saved = 0, repeats = 0, skipped = input.Rejected, bitmaps = 0;
        long total = 0;
        bool needsCover = false, coverFailed = false;
        Contents? contents = null;
        using var bytes = new MemoryStream();
        foreach (var picture in input.Pictures)
        {
            string? extension = null;
            bool bitmapOnly = false;
            // Prefer an actual GIF over a static preview. For equivalent formats the
            // original file stays ahead of any clipboard conversions.
            IEnumerable<PictureSource> choices = picture.Count > 1 ? picture.OrderByDescending(Gif) : picture;
            foreach (var candidate in choices)
            {
                extension = Read(candidate, bytes);
                if (extension == null) continue;
                bitmapOnly = candidate.BitmapOnly;
                break;
            }
            if (extension == null || bytes.Length + total > PackFiles.MaxBytes)
            {
                skipped++;
                continue;
            }
            total += bytes.Length;
            if (payload == null)
            {
                payload = destination();
                contents = new Contents(payload, Profile.Case.Equals(payload, root));
                needsCover = autoCover && !Directory.EnumerateFiles(root).Any(f => Library.IsCover(f) &&
                    (File.GetAttributes(f) & FileAttributes.ReparsePoint) == 0 && Previews.Inspect(f) != null);
            }
            string hash = Convert.ToHexString(SHA256.HashData(bytes.GetBuffer().AsSpan(0, (int)bytes.Length)));
            var path = contents!.Save(root, payload, bytes, extension, hash, created, out bool duplicate);
            if (duplicate)
            {
                repeats++;
                focus ??= path;
            }
            else
            {
                focus = path;
                saved++;
                if (bitmapOnly) bitmaps++;
            }
            if (needsCover)
            {
                try
                {
                    string cover = Path.Combine(root, "preview" + extension);
                    Publish(root, cover, bytes);
                    created?.Invoke(cover);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { coverFailed = true; }
                needsCover = false;
            }
        }
        return new CollectionResult(saved, repeats, skipped, bitmaps, focus, coverFailed);
    }
}
