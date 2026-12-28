using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Kiku;

internal static class Keywords
{
    internal const int MaxLength = 260;
    static readonly char[] Separators = [',', '，', '、', ';', '；'];
    internal static string[] Split(string text) => text.Split(Separators, StringSplitOptions.RemoveEmptyEntries)
        .SelectMany(p => p.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        .Distinct(Profile.Case).ToArray();

    internal static string Normalize(string text) => string.Join(" ", Split(text));
    internal static string[] Query(string text)
    {
        var terms = Split(Library.Fold(text));
        // A query consisting solely of punctuation can still be a sticker caption.
        return terms.Length == 0 && !string.IsNullOrWhiteSpace(text) ? [Library.Fold(text.Trim())] : terms;
    }
}

// Snapshot the dictionaries before a worker scans the library.
internal sealed record SeriesInfo(Dictionary<string,string> Aliases, Dictionary<string,string> Keywords);

internal sealed partial class Profile
{
    public string InboxName { get; set; } = FriendCollection.Name;
    public Dictionary<string,string> SeriesKeywords { get; set; } = new(Case);
    public Dictionary<string,string> ExtraNames { get; set; } = new(Case);
    internal string InboxId => "data/" + InboxName;

    void CleanSeries()
    {
        try { PackFiles.Part(InboxName); }
        catch (InvalidDataException) { InboxName = FriendCollection.Name; }
        CleanQQImports();
        SeriesKeywords = CleanMap(SeriesKeywords);
        ExtraNames = CleanMap(ExtraNames);
        foreach (string id in ExtraNames.Keys.ToArray())
        {
            try { PackFiles.Part(ExtraNames[id]); }
            catch (InvalidDataException) { ExtraNames.Remove(id); }
        }
    }

    static Dictionary<string,string> CleanMap(Dictionary<string,string>? values)
    {
        var result = new Dictionary<string,string>(Case);
        if (values != null)
            foreach (var pair in values)
                if (!string.IsNullOrWhiteSpace(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value))
                    result[pair.Key] = pair.Value;
        return result;
    }

    internal SeriesInfo Info() => new(new(ExtraNames, Case), new(SeriesKeywords, Case));

    internal Profile Copy()
    {
        var copy = JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(this))!;
        copy.Clean();
        return copy;
    }

    internal void SetKeywords(string stickerId, string text) => SetValue(Notes, stickerId, Keywords.Normalize(text));

    static void SetValue(Dictionary<string,string> map, string id, string text)
    {
        if (text.Length == 0) map.Remove(id);
        else map[id] = text;
    }

    // All managed sticker IDs are relative to a single data/<series>/emotion/ prefix.
    // External folders keep stable absolute IDs even if their display name changes.
    internal void EditSeries(Series? source, string id, string name, string keywords, bool pinned)
    {
        if (source is { InData: true } && source.Id != id)
        {
            string oldKey = source.Id + "/emotion/", newKey = id + "/emotion/";
            string Remap(string s) => s.StartsWith(oldKey, StringComparison.OrdinalIgnoreCase)
                ? newKey + s[oldKey.Length..] : s;
            if (Case.Equals(InboxId, source.Id)) InboxName = name;
            foreach (var link in QQImports)
                if (Case.Equals(link.Name, source.Name)) link.Name = name;
            Favorites = Favorites.Select(Remap).Distinct(Case).ToList();
            Recent = Recent.Select(Remap).Distinct(Case).ToList();
            var changed = Notes.Where(pair => pair.Key.StartsWith(oldKey, StringComparison.OrdinalIgnoreCase)).ToArray();
            foreach (var pair in changed) Notes.Remove(pair.Key);
            foreach (var pair in changed) Notes[Remap(pair.Key)] = pair.Value;
            SeriesKeywords.Remove(source.Id);
            PinnedSeries = PinnedSeries.Select(x => Case.Equals(x, source.Id) ? id : x).Distinct(Case).ToList();
        }
        if (source is { InData: false })
            SetValue(ExtraNames, id, name == Path.GetFileName(source.Folder) ? "" : name);
        SetValue(SeriesKeywords, id, Keywords.Normalize(keywords));
        if (pinned != PinnedSeries.Contains(id, Case)) Pin(id);
        LastSeries = id;
    }
}
