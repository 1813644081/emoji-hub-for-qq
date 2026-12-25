using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace Kiku;

internal abstract class ThumbnailRow(IEnumerable<string> icons, CancellationToken token) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Notify(string property) => PropertyChanged?.Invoke(this, new(property));

    bool requested;
    ImageSource? thumbnail;
    public Visibility Placeholder => thumbnail == null ? Visibility.Visible : Visibility.Collapsed;
    public ImageSource? Thumbnail
    {
        get
        {
            // Only realized rows request images. Binding to the row keeps recycled
            // controls from displaying a stale thumbnail after filtering.
            if (!requested) { requested = true; _ = LoadImage(); }
            return thumbnail;
        }
    }

    async Task LoadImage()
    {
        await Task.Yield();
        try
        {
            foreach (var file in icons)
            {
                token.ThrowIfCancellationRequested();
                var result = await Previews.Load(file, token);
                if (token.IsCancellationRequested) return;
                if (result == null) continue;
                thumbnail = result;
                Notify(nameof(Thumbnail));
                Notify(nameof(Placeholder));
                break;
            }
        }
        catch (OperationCanceledException) { }
    }
}

internal sealed class DestinationRow : ThumbnailRow
{
    internal Series? Source { get; }
    public string Name { get; }
    public string Initial => StringInfo.GetNextTextElement(Name);
    public string Detail { get; }
    public string? Tip { get; }
    internal string Search { get; }
    internal string Id { get; }

    DestinationRow(Series? series, Profile profile, string? currentId, CancellationToken token)
        : base(series?.Icons ?? [], token)
    {
        Source = series;
        Name = series?.Name ?? profile.InboxName;
        Id = series?.Id ?? profile.InboxId;
        Search = series?.Terms ?? Library.SeriesTerms(Name);
        List<string> details = [$"{series?.Pictures.Count ?? 0:N0} 张"];
        if (Profile.Case.Equals(Id, profile.InboxId)) details.Add("默认收集");
        if (Profile.Case.Equals(Id, currentId)) details.Add("当前系列");
        if (series is { InData: false }) details.Add("额外文件夹");
        if (profile.PinnedSeries.Contains(Id, Profile.Case)) details.Add("已置顶");
        Detail = string.Join("   ·   ", details);
        Tip = series is { InData: false } ? Name + "\n" + series.ContentPath : Name.Length > 14 ? Name : null;
    }

    internal static List<DestinationRow> Create(IReadOnlyList<Series> groups, Profile profile,
        string? currentId, string? preferredId, CancellationToken token)
    {
        var rows = groups.Select(g => new DestinationRow(g, profile, currentId, token)).ToList();
        if (!rows.Any(r => Profile.Case.Equals(r.Id, profile.InboxId)))
            rows.Add(new DestinationRow(null, profile, currentId, token));
        return rows.OrderBy(r => Profile.Case.Equals(r.Id, preferredId) ? 0 :
            Profile.Case.Equals(r.Id, profile.InboxId) ? 1 :
            Profile.Case.Equals(r.Id, currentId) ? 2 : 3).ToList();
    }
}
