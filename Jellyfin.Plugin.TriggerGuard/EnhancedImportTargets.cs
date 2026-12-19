using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;

namespace Jellyfin.Plugin.TriggerGuard;

public static class EnhancedImportTargets
{
    public static IReadOnlyList<EnhancedImportTarget> Create(IReadOnlyList<BaseItem> items, Func<string, bool> isRefreshDue, IReadOnlySet<string>? knownEpisodeIds = null)
    {
        // An episode's provider identifiers must never be treated as identifiers for a whole TV series.
        var episodeIds = items.OfType<Episode>().Select(Imdb).Where(id => id is not null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return items.Where(item => item is Movie or Series)
            .Where(item => Imdb(item) is { } id && !episodeIds.Contains(id) && knownEpisodeIds?.Contains(id) != true && isRefreshDue(id))
            .Where(item => item.ProviderIds.TryGetValue("Tmdb", out var tmdb) && long.TryParse(tmdb, out var number) && number > 0 && tmdb.All(char.IsAsciiDigit))
            .Select(item => new EnhancedImportTarget(Imdb(item)!, item is Movie ? "movie" : "tv", item.ProviderIds["Tmdb"]))
            .Distinct().GroupBy(target => target.ImdbId, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() == 1).Select(group => group.Single()).ToArray();
    }

    // Series-scope policies aggregate episodes; a separate series HTTP lookup cannot affect those decisions.
    public static IReadOnlyList<string> DirectLookupIds(IEnumerable<BaseItem> items)
        => items.Where(item => item is Movie or Episode).Select(Imdb).Where(id => id is not null)
            .Select(id => id!).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private static string? Imdb(BaseItem item) => item.ProviderIds.TryGetValue("Imdb", out var id) && !string.IsNullOrWhiteSpace(id) ? id : null;
}
