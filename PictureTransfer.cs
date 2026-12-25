using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Kiku;

// Called on the UI thread only during the user's paste or drop. No polling or network access.
internal static class PictureTransfer
{
    static readonly string[] RawFormats =
        ["image/gif", "GIF", "image/webp", "WebP", "image/apng", "PNG", "image/png",
         "image/x-png", "JFIF", "image/jpeg", "image/bmp", "image/avif", "image/tiff"];
    static readonly string[] RichFormats = ["QQ_Unicode_RichEdit_Format", "QQ_RichEdit_Format", DataFormats.Html];
    static readonly Regex ImageRefs = new(
        """<(?:EditElement|img)\b[^>]*?\b(?:filepath|src)\s*=\s*["']([^"']+)["']""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(150));
    static readonly Regex Thumb = new(@"^([0-9a-f]{32})(?:[_-].*)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static T? Get<T>(IDataObject data, string format, bool convert = false) where T : class
    {
        try
        {
            if (data is ITypedDataObject typed)
                return typed.TryGetData<T>(format, convert, out var value) ? value : null;
            return data.GetData(format, convert) as T;
        }
        catch (Exception) { return null; }
    }

    internal static string[] Files(IDataObject input) =>
        Get<string[]>(input, DataFormats.FileDrop) ?? [];

    static bool Local(string path) => path.Length >= 3 && char.IsAsciiLetter(path[0]) &&
        path[1] == ':' && Path.IsPathFullyQualified(path) && path.IndexOf(':', 2) < 0 &&
        path.IndexOf('\0') < 0;

    internal static bool ImageName(string path) => !string.IsNullOrWhiteSpace(path) &&
        (PackFiles.MayBeImage(path) || Path.GetExtension(path).ToLowerInvariant() is ".suf" or ".tmp");

    static bool ImagePath(string path) => Local(path) && ImageName(path);

    internal static bool CanTake(IDataObject data)
    {
        try
        {
            var formats = new HashSet<string>(data.GetFormats(false), Profile.Case);
            if (formats.Contains(DataFormats.FileDrop))
            {
                var files = Files(data);
                if (files.Any(f => Profile.Case.Equals(Path.GetExtension(f), ".zip"))) return false;
                if (files.Any(ImagePath)) return true;
            }
            return RawFormats.Any(formats.Contains) || formats.Contains(DataFormats.Bitmap) ||
                   formats.Contains(DataFormats.Dib) || formats.Contains("Format17") ||
                   formats.Contains("FileContents") || (!formats.Contains(DataFormats.FileDrop) && formats.Contains("FileNameW")) ||
                   formats.Contains("QQ_Unicode_RichEdit_Format") || formats.Contains("QQ_RichEdit_Format") ||
                   formats.Contains(DataFormats.Html);
        }
        catch (Exception) { return false; }
    }

    static MemoryStream? Bytes(IDataObject data, string format, long limit = PackFiles.MaxImage)
    {
        var bytes = Get<MemoryStream>(data, format);
        if (bytes != null && bytes.Length > 0 && bytes.Length <= limit)
            return new MemoryStream(bytes.ToArray(), false);
        var array = Get<byte[]>(data, format);
        return array is { Length: > 0 } && array.Length <= limit ? new MemoryStream(array, false) : null;
    }

    static string? Markup(IDataObject data, string format)
    {
        const int limit = 4 * 1024 * 1024;
        string? text = Get<string>(data, format);
        if (text != null) return text.Length <= limit ? text : null;
        using var stream = Bytes(data, format, limit);
        if (stream == null) return null;
        var raw = stream.ToArray();
        bool wide = raw.Length > 1 && (raw[1] == 0 || (raw[0] == 0xff && raw[1] == 0xfe));
        return (wide ? Encoding.Unicode : Encoding.UTF8).GetString(raw).TrimEnd('\0');
    }

    // Rich text is not an instruction to open arbitrary files. Only accept explicit
    // image references in QQ's media/temporary folders. Plain text and URLs are ignored.
    internal static string? QQPath(string raw)
    {
        try
        {
            var value = WebUtility.HtmlDecode(raw).Trim();
            if (value.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                if (!Uri.TryCreate(value, UriKind.Absolute, out var file) ||
                    !file.IsFile || file.IsUnc || !string.IsNullOrEmpty(file.Host)) return null;
                value = file.LocalPath;
            }
            if (!ImagePath(value)) return null;
            string full = Path.GetFullPath(value);
            if (full.Contains(@"\nt_qq\nt_data\Emoji\", StringComparison.OrdinalIgnoreCase) ||
                full.Contains(@"\nt_qq\nt_data\Pic\", StringComparison.OrdinalIgnoreCase) ||
                (full.Contains(@"\Tencent Files\", StringComparison.OrdinalIgnoreCase) &&
                 full.Contains(@"\Image\", StringComparison.OrdinalIgnoreCase))) return full;
            return Profile.Case.Equals(Path.GetDirectoryName(full), Path.TrimEndingDirectorySeparator(Path.GetTempPath())) &&
                   Path.GetFileName(full).StartsWith("QQ", StringComparison.OrdinalIgnoreCase) ? full : null;
        }
        catch (Exception) { return null; }
    }

    // Only try a sibling original of the exact thumbnail the user supplied.
    static string? Original(string path)
    {
        string? folder = Path.GetDirectoryName(path);
        if (folder == null || QQPath(path) == null) return null;
        string stem = Path.GetFileNameWithoutExtension(path);
        if (Profile.Case.Equals(Path.GetFileName(folder), "Thumb") && Thumb.Match(stem) is { Success: true } match)
        {
            string root = Path.Combine(Path.GetDirectoryName(folder)!, "Ori", match.Groups[1].Value);
            foreach (string ext in new[] { ".gif", ".png", ".jpg", ".jpeg", ".webp", ".suf", "" })
                if (File.Exists(root + ext)) return root + ext;
        }
        if (stem.StartsWith("QQ_", StringComparison.OrdinalIgnoreCase) &&
            stem.EndsWith("_thumb", StringComparison.OrdinalIgnoreCase))
        {
            string other = Path.Combine(folder, stem[..^6] + Path.GetExtension(path));
            if (File.Exists(other)) return other;
        }
        return null;
    }

    static void OpenLocal(List<PictureSource> options, string path)
    {
        try
        {
            if (!ImagePath(path)) return;
            var info = new FileInfo(path);
            if (!info.Exists || (info.Attributes & FileAttributes.ReparsePoint) != 0 ||
                info.Length is < 4 or > PackFiles.MaxImage) return;
            // Keep temporary QQ files available even if removed as soon as the drag ends.
            var stream = new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            options.Add(new PictureSource(stream, info.Extension));
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException) { }
    }

    static void AddFile(PictureOffer offer, string path)
    {
        List<PictureSource> options = new();
        string? original = Original(path);
        if (original != null) OpenLocal(options, original);
        OpenLocal(options, path);
        if (options.Count == 0) offer.Rejected++;
        else offer.Pictures.Add(options);
    }

    static void FromFiles(PictureOffer offer, IEnumerable<string> files)
    {
        foreach (var path in files.Distinct(Profile.Case))
        {
            if (!ImagePath(path) || offer.Pictures.Count >= PictureOffer.Limit)
            {
                offer.Rejected++;
                continue;
            }
            AddFile(offer, path);
        }
    }

    static void FromMarkup(PictureOffer offer, string markup)
    {
        var seen = new HashSet<string>(Profile.Case);
        foreach (Match item in ImageRefs.Matches(markup))
        {
            if (offer.Pictures.Count >= PictureOffer.Limit) { offer.Rejected++; continue; }
            string source = item.Groups[1].Value;
            if (source.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
            {
                int start = source.IndexOf(";base64,", StringComparison.OrdinalIgnoreCase);
                if (start is < 11 or > 64) continue;
                try
                {
                    var raw = Convert.FromBase64String(source[(start + 8)..]);
                    offer.Pictures.Add([new PictureSource(new MemoryStream(raw, false), "")]);
                }
                catch (FormatException) { }
            }
            else if (QQPath(source) is string path && seen.Add(path)) AddFile(offer, path);
        }
    }

    static PictureSource? EncodeBitmap(BitmapSource? image)
    {
        if (image == null || image.PixelWidth < 1 || image.PixelHeight < 1 ||
            (long)image.PixelWidth * image.PixelHeight > 80_000_000) return null;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        var stream = new MemoryStream();
        encoder.Save(stream);
        stream.Position = 0;
        return new PictureSource(stream, ".png", true);
    }

    // A DIB has no BMP file header. Include masks and palette in the pixel offset.
    static PictureSource? Dib(MemoryStream dib)
    {
        var raw = dib.ToArray();
        if (raw.Length < 40) return null;
        int header = BitConverter.ToInt32(raw);
        if (header is not (40 or 52 or 56 or 108 or 124)) return null;
        int width = BitConverter.ToInt32(raw, 4), height = BitConverter.ToInt32(raw, 8);
        if (width <= 0 || height == 0 || width * Math.Abs((long)height) > 80_000_000) return null;
        int bits = BitConverter.ToUInt16(raw, 14);
        int mode = BitConverter.ToInt32(raw, 16);
        if (bits is not (1 or 4 or 8 or 16 or 24 or 32) || mode is not (0 or 3 or 6)) return null;
        uint colors = BitConverter.ToUInt32(raw, 32);
        if (colors == 0 && bits <= 8) colors = 1u << bits;
        int masks = header == 40 ? mode switch { 3 => 12, 6 => 16, _ => 0 } : 0;
        long offset = header + masks + colors * 4L;
        if (offset >= raw.Length) return null;
        using var bmp = new MemoryStream(raw.Length + 14);
        using var writer = new BinaryWriter(bmp, Encoding.UTF8, true);
        writer.Write((ushort)0x4d42);
        writer.Write(raw.Length + 14);
        writer.Write(0);
        writer.Write((int)offset + 14);
        writer.Write(raw);
        bmp.Position = 0;
        var decoder = new BmpBitmapDecoder(bmp, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
        return EncodeBitmap(decoder.Frames[0]);
    }

    static PictureSource? Bitmap(IDataObject data, HashSet<string> formats)
    {
        try
        {
            if (Get<BitmapSource>(data, DataFormats.Bitmap, true) is { } image)
                return EncodeBitmap(image);
        }
        catch (Exception) { }
        foreach (var name in new[] { "Format17", DataFormats.Dib })
        {
            if (!formats.Contains(name)) continue;
            try
            {
                using var bytes = Bytes(data, name);
                if (bytes != null && Dib(bytes) is { } png) return png;
            }
            catch (Exception) { }
        }
        return null;
    }

    // Snapshot transferable bytes or file handles before returning to the drag source.
    // Do not touch the OLE object from the background decoder.
    internal static PictureOffer Capture(IDataObject input)
    {
        var offer = new PictureOffer();
        try
        {
            var formats = new HashSet<string>(input.GetFormats(false), Profile.Case);
            string[] files = formats.Contains(DataFormats.FileDrop) ? Files(input) : [];
            if (files.Length == 0 && formats.Contains("FileNameW"))
                files = Get<string[]>(input, "FileNameW") ??
                        (Get<string>(input, "FileNameW") is string file ? [file] : []);
            if (files.Any(f => Profile.Case.Equals(Path.GetExtension(f), ".zip"))) return offer;
            if (files.Length != 0) FromFiles(offer, files);
            bool indexed = offer.Pictures.Count == 0 && formats.Contains("FileContents") &&
                (formats.Contains("FileGroupDescriptorW") || formats.Contains("FileGroupDescriptor")) &&
                input is System.Runtime.InteropServices.ComTypes.IDataObject ole &&
                VirtualPictures.Add(ole, offer, formats.Contains("FileGroupDescriptorW"));
            if (offer.Pictures.Count == 0)
            {
                foreach (var format in RichFormats.Where(formats.Contains))
                {
                    if (Markup(input, format) is not string text) continue;
                    try { FromMarkup(offer, text); }
                    catch (RegexMatchTimeoutException) { }
                    if (offer.Pictures.Count > 0) break;
                }
            }
            else if (files.Length == 1 && offer.Pictures.Count == 1)
            {
                // QQ may put a temporary still in HDROP while referencing the
                // animated file in its own rich format. Treat both as one item.
                foreach (var format in RichFormats.Take(2).Where(formats.Contains))
                {
                    if (Markup(input, format) is not string text) continue;
                    using var rich = new PictureOffer();
                    try { FromMarkup(rich, text); }
                    catch (RegexMatchTimeoutException) { continue; }
                    if (rich.Pictures.Count != 1) continue;
                    offer.Pictures[0].AddRange(rich.Pictures[0]);
                    rich.Pictures.Clear(); // ownership transferred to the main offer
                    break;
                }
            }
            if (offer.Pictures.Count > 1) return offer;

            // Some QQ versions supply a static thumbnail and also an encoded GIF.
            // Multiple formats of one logical picture belong in the same list.
            var options = offer.Pictures.FirstOrDefault() ?? new List<PictureSource>();
            bool fallback = options.Count == 0;
            if (fallback) offer.Pictures.Add(options);
            long size = 0;
            var raw = indexed ? RawFormats : RawFormats.Append("FileContents");
            foreach (string name in raw.Where(formats.Contains))
            {
                if (size >= PackFiles.MaxImage) break;
                if (Bytes(input, name, PackFiles.MaxImage - size) is not { } bytes) continue;
                size += bytes.Length;
                options.Add(new PictureSource(bytes, ""));
            }
            if ((formats.Contains(DataFormats.Bitmap) || formats.Contains(DataFormats.Dib) ||
                 formats.Contains("Format17")) && Bitmap(input, formats) is { } bitmap)
                options.Add(bitmap);
            if (options.Count == 0) offer.Pictures.Clear();
            else if (fallback && offer.Rejected > 0) offer.Rejected--; // A missing temp file had another representation.
            return offer;
        }
        catch
        {
            offer.Dispose();
            throw;
        }
    }
}
