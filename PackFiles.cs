using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Kiku;

// Shared by the selection window and the two ZIP operations. Source is present only on export.
internal sealed record PackItem(string Name, string OriginalName, string Terms, string[] Icons,
                                int Count, string Folder, Series? Source = null);
internal readonly record struct PackProgress(string Text, int Done, int Total);

internal static class PackFiles
{
    internal const int MaxFiles = 16_000;
    internal const int MaxSeries = 1_000;
    internal const int MaxArchives = 100;
    internal const long MaxImage = 100_000_000;
    internal const long MaxBytes = 1L << 30;
    internal const long MaxZip = MaxBytes + (32L << 20);

    static readonly Regex Devices = new(
        @"^(?:CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[0-9¹²³])(?: *\.|$)",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    static readonly char[] Invalid = Path.GetInvalidFileNameChars();

    internal static string Part(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 255 ||
            value.IndexOfAny(Invalid) >= 0 || value.EndsWith('.') || value.EndsWith(' ') ||
            value.Any(c => char.IsControl(c) || c is >= '\u202a' and <= '\u202e'
                                                 or >= '\u2066' and <= '\u2069' or '\ufffd') ||
            Devices.IsMatch(value))
            throw new InvalidDataException("压缩包内有无效或不安全的文件名。请检查文件名和文件夹名。");
        return value;
    }

    // Use the same Windows rules even if the author created the ZIP on another OS.
    internal static string[] Parts(string raw)
    {
        string path = raw.Replace('\\', '/');
        while (path.StartsWith("./", StringComparison.Ordinal)) path = path[2..];
        if (path.EndsWith('/')) path = path[..^1];
        if (path.Length > 2048 || path.StartsWith('/') || path.Contains(':'))
            throw new InvalidDataException("压缩包内有无效的路径。");
        var components = path.Split('/');
        if (components.Length > 36)
            throw new InvalidDataException("文件夹层级过多，请简化目录再试。");
        foreach (var part in components) Part(part);
        return components;
    }

    internal static string Under(string root, string relative)
    {
        string path = Path.GetFullPath(Path.Combine(root, relative));
        if (!Library.ContainsFolder(root, path) || Profile.Case.Equals(root, path))
            throw new InvalidDataException("文件路径超出了系列目录。");
        return path;
    }

    internal static HashSet<string> Existing(string data)
    {
        var names = new HashSet<string>(Profile.Case);
        if (Directory.Exists(data))
            foreach (var entry in Directory.EnumerateFileSystemEntries(data))
                names.Add(Path.GetFileName(entry));
        return names;
    }

    // The original directory is never reused, including for an empty or hidden series.
    internal static string Reserve(HashSet<string> names, string requested, string? parent = null)
    {
        Part(requested);
        for (int index = 1; ; index++)
        {
            string suffix = index == 1 ? "" : $" ({index})";
            int n = Math.Min(requested.Length, 255 - suffix.Length);
            if (char.IsHighSurrogate(requested[n - 1])) n--;
            string candidate = requested[..n].TrimEnd(' ', '.') + suffix;
            if (!names.Add(candidate)) continue;
            if (parent != null && Path.Exists(Path.Combine(parent, candidate))) continue;
            return candidate;
        }
    }

    internal static void CheckSize(long length, ref long total)
    {
        if (length < 0 || length > MaxImage)
            throw new InvalidDataException("单个文件不能超过 100 MB。请缩小图片或拆分压缩包。");
        total += length;
        if (total > MaxBytes)
            throw new InvalidDataException("一次处理的文件总量不能超过 1 GiB。请分批操作。");
    }

    // Choose a harmless, image-only extension from the decoded content, never from a script name.
    internal static string? ImageName(string name, string? format, bool cover)
    {
        string[]? endings = format?.ToUpperInvariant() switch
        {
            "PNG" => [".png", ".apng"],
            "GIF" => [".gif"],
            "JPEG" or "JPG" => [".jpg", ".jpeg", ".jfif", ".jpe"],
            "BMP" => [".bmp", ".dib"],
            "ICO" => [".ico"],
            "TIFF" or "TIF" => [".tif", ".tiff"],
            "WEBP" => [".webp"],
            "HEIF" or "HEIC" or "AVIF" => [".heic", ".heif", ".avif", ".avifs", ".heics", ".heifs"],
            "JXR" or "WDP" or "HDP" => [".jxr", ".wdp", ".hdp"],
            "DDS" => [".dds"],
            _ => null
        };
        if (endings == null) return null;
        string current = Path.GetExtension(name);
        string ending = endings.Contains(current, Profile.Case) ? current : endings[0];
        string stem = cover ? "preview" : Path.GetFileNameWithoutExtension(name);
        if (string.IsNullOrWhiteSpace(stem)) stem = "image";
        return Part(stem + ending);
    }

    internal static bool MayBeImage(string name) =>
        Library.IsCover(name) || Path.GetExtension(name).ToLowerInvariant() is
        "" or ".png" or ".apng" or ".gif" or ".bmp" or ".dib" or ".jpg" or ".jpeg" or ".jfif"
        or ".jpe" or ".ico" or ".tif" or ".tiff" or ".webp" or ".heic" or ".heif" or ".avif"
        or ".avifs" or ".heics" or ".heifs" or ".jxr" or ".wdp" or ".hdp" or ".dds";
}
