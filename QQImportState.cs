using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Kiku;

internal sealed class QQImportLink
{
    public string Folder { get; set; } = "";
    public string Name { get; set; } = "";
    public HashSet<string> Imported { get; set; } = new(Profile.Case);
}

internal sealed partial class Profile
{
    // Most recently selected account comes first. The ledger stays in 数据,
    // outside data/ and the user-facing ZIP export.
    public List<QQImportLink> QQImports { get; set; } = new();
    public bool AutoImportQQ { get; set; }

    void CleanQQImports()
    {
        var links = new List<QQImportLink>();
        foreach (var link in QQImports ?? [])
        {
            if (link == null || !QQFavorites.IsOriginals(link.Folder) || string.IsNullOrWhiteSpace(link.Name)) continue;
            try
            {
                link.Folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(link.Folder));
                PackFiles.Part(link.Name);
            }
            catch (Exception e) when (e is InvalidDataException or ArgumentException or IOException or NotSupportedException) { continue; }
            if (links.Any(l => Case.Equals(l.Folder, link.Folder) || Case.Equals(l.Name, link.Name))) continue;
            link.Imported = new((link.Imported ?? []).Where(x => x is { Length: 64 } && x.All(char.IsAsciiHexDigit)), Case);
            links.Add(link);
        }
        if (links.Count == 0 || QQImports?.FirstOrDefault() != links[0]) AutoImportQQ = false;
        QQImports = links;
    }
}

// Only the UI thread commits the ledger on top of the latest preferences,
// so a background import cannot discard changes to favorites or keywords.
internal sealed class QQBatch(QQImportLink link) : IDisposable
{
    internal readonly SeriesFiles.Changes Changes = new();
    internal readonly QQImportLink Link = link;
    internal string? Focus;
    internal int Added, Known, Skipped, Gifs;
    internal bool Changed;
    bool finished;

    internal Profile Commit(Profile current, Storage store, bool auto)
    {
        if (finished) throw new InvalidOperationException();
        if (!Changed && current.AutoImportQQ == auto && current.QQImports.Count > 0 &&
            Profile.Case.Equals(current.QQImports[0].Folder, Link.Folder))
        {
            finished = true;
            return current;
        }
        var updated = current.Copy();
        updated.QQImports.RemoveAll(x => Profile.Case.Equals(x.Folder, Link.Folder));
        updated.QQImports.Insert(0, Link);
        updated.AutoImportQQ = auto;
        if (!store.Write(updated)) throw new IOException("无法保存 QQ 收藏导入记录，请检查程序目录权限。");
        finished = true;
        return updated;
    }

    internal string Message()
    {
        string result = Added > 0 ? $"「{Link.Name}」新增 {Added} 张" :
            Known > 0 ? "QQ 收藏没有新增" : Skipped > 0 ? "本次未导入表情" : "还没有缓存原图，请在 QQ 收藏中向下翻动";
        if (Gifs > 0) result += $"（含 {Gifs} 张 GIF）";
        if (Known > 0) result += $"  ·  已有 {Known} 张";
        if (Skipped > 0) result += $"  ·  {Skipped} 张未就绪，可稍后重试";
        return result;
    }

    public void Dispose()
    {
        if (finished) return;
        finished = true;
        if (!Changes.Rollback()) throw new IOException("导入未完成，请检查「" + Link.Name + "」系列后重试。");
    }
}
