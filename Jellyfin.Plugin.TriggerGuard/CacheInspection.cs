using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;

namespace Jellyfin.Plugin.TriggerGuard;

public sealed record CachedTitleSnapshot(string ImdbId, DateTimeOffset StoredAt, bool IsStale, IReadOnlyList<TopicStat> Topics, DateTimeOffset? NextRefreshAt = null, string Source = "DoesTheDogDie", bool Found = true, bool Confirmed = true);
public record TriggerGuardCachedTitle(string ImdbId, string Name, string Context, Guid? LibraryItemId,
    string? Type, DateTimeOffset StoredAt, bool IsStale, int TopicCount, DateTimeOffset? NextRefreshAt = null, string Source = "DoesTheDogDie", bool Found = true, bool Confirmed = true);
public sealed record TriggerGuardCachedTitleDetails : TriggerGuardCachedTitle
{
    public TriggerGuardCachedTitleDetails(TriggerGuardCachedTitle title, IReadOnlyList<TriggerGuardCachedTopic> topics) : base(title)
    {
        Topics = topics;
    }
    public IReadOnlyList<TriggerGuardCachedTopic> Topics { get; init; }
}
public sealed record TriggerGuardCachedTopic(int TopicId, string Name, int YesSum, int NoSum, long TotalReports, double? YesPercentage);
public sealed record TriggerGuardCachePage(IReadOnlyList<TriggerGuardCachedTitle> Items, int TotalRecordCount, int StartIndex);

public sealed partial class DtddClient
{
    /// <summary>Returns isolated local snapshots; never acquires the remote request gate or performs HTTP.</summary>
    public IReadOnlyList<CachedTitleSnapshot> GetCachedTitles()
    {
        return _cache.ToArray().Select(entry => new CachedTitleSnapshot(entry.Key, entry.Value.StoredAt,
            IsDataStale(entry.Value), entry.Value.Topics.ToArray(), NextRefresh(entry.Value), entry.Value.Source, entry.Value.Found, entry.Value.Confirmed)).ToArray();
    }

    public IReadOnlyList<DtddTopic> GetCachedTopics() => Volatile.Read(ref _catalogue)?.Topics.ToArray() ?? [];
}

/// <summary>Projects every cached IMDb key independently of tagging or library availability.</summary>
public static class CacheInspection
{
    public static TriggerGuardCachePage List(IReadOnlyList<CachedTitleSnapshot> snapshots, IReadOnlyList<BaseItem> library,
        string? searchTerm, int startIndex, int limit, string status)
    {
        var titles = library.Where(item => item.ProviderIds.TryGetValue("Imdb", out var imdb) && !string.IsNullOrWhiteSpace(imdb))
            .GroupBy(item => item.ProviderIds["Imdb"], StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var rows = snapshots.Select(entry => Summary(entry, titles.TryGetValue(entry.ImdbId, out var item) ? item : null))
            .Where(row => status == "all" || (status == "stale" ? row.IsStale : !row.IsStale))
            .Where(row => string.IsNullOrWhiteSpace(searchTerm) || row.ImdbId.Contains(searchTerm, StringComparison.OrdinalIgnoreCase)
                || row.Name.Contains(searchTerm, StringComparison.OrdinalIgnoreCase) || row.Context.Contains(searchTerm, StringComparison.OrdinalIgnoreCase))
            .OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.ImdbId, StringComparer.OrdinalIgnoreCase).ToArray();
        return new(rows.Skip(startIndex).Take(limit).ToArray(), rows.Length, startIndex);
    }

    public static TriggerGuardCachedTitleDetails Details(CachedTitleSnapshot snapshot, IReadOnlyList<BaseItem> library,
        IReadOnlyList<DtddTopic> catalogue)
    {
        var names = catalogue.GroupBy(topic => topic.Id).ToDictionary(group => group.Key, group => group.First().Name);
        var topics = snapshot.Topics.Select(topic =>
        {
            long total = (long)topic.YesSum + topic.NoSum;
            return new TriggerGuardCachedTopic(topic.TopicId, names.TryGetValue(topic.TopicId, out var name) ? name : $"Topic #{topic.TopicId}",
                topic.YesSum, topic.NoSum, total, total > 0 ? (double)topic.YesSum / total * 100 : null);
        }).ToArray();
        return new(Summary(snapshot, library.FirstOrDefault(item => item.ProviderIds.TryGetValue("Imdb", out var imdb)
            && string.Equals(imdb, snapshot.ImdbId, StringComparison.OrdinalIgnoreCase))), topics);
    }

    private static TriggerGuardCachedTitle Summary(CachedTitleSnapshot snapshot, BaseItem? item)
    {
        return new(snapshot.ImdbId, item?.Name ?? snapshot.ImdbId, ItemContext.For(item), item?.Id, item?.GetType().Name,
            snapshot.StoredAt, snapshot.IsStale, snapshot.Topics.Count, snapshot.NextRefreshAt, snapshot.Source, snapshot.Found, snapshot.Confirmed);
    }
}

public static class ItemContext
{
    public static string For(BaseItem? item) => item is Episode episode
        ? string.Join(" · ", new[] { episode.SeriesName, episode.ParentIndexNumber.HasValue ? $"Season {episode.ParentIndexNumber}" : null,
            episode.IndexNumber.HasValue ? $"Episode {episode.IndexNumber}" : null }.Where(value => !string.IsNullOrEmpty(value)))
        : string.Empty;
}
