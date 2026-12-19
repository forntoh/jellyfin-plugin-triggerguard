namespace Jellyfin.Plugin.TriggerGuard;

public sealed partial class DtddClient
{
    private JellyfinEnhancedCache? _enhancedCache;
    public void ConfigureEnhancedCache(JellyfinEnhancedCache? cache) => Volatile.Write(ref _enhancedCache, cache);

    public bool IsRefreshDue(string imdbId) => !_cache.TryGetValue(imdbId, out var entry) || IsDue(entry);
    private bool IsDue(CacheEntry entry) => _clock.GetUtcNow() >= NextRefresh(entry);
    private DateTimeOffset NextRefresh(CacheEntry entry)
    {
        var next = entry.StoredAt + OutcomeInterval(entry);
        return entry.RetryAfter is { } retry && retry > next ? retry : next;
    }

    private TimeSpan OutcomeInterval(CacheEntry entry) => !entry.Confirmed ? JellyfinEnhancedCache.RetryInterval
        : !entry.Found ? JellyfinEnhancedCache.NegativeInterval : Volatile.Read(ref _settings).RefreshInterval;
    private bool IsDataStale(CacheEntry entry) => _clock.GetUtcNow() >= entry.StoredAt + OutcomeInterval(entry);

    private DtddLookupResult Result(CacheEntry entry, string? error = null) => new(entry.Topics.ToArray(), entry.Found && entry.Confirmed,
        IsDataStale(entry),
        entry.Found && entry.Confirmed ? error : entry.Confirmed ? "No matching DTDD title was found." : "DTDD lookup is unavailable.");

    /// <summary>Reads one complete JE snapshot per batch; imports exact movie/series keys supplied by the library.</summary>
    public async Task<EnhancedImportSummary> ImportEnhancedBatchAsync(IReadOnlyList<EnhancedImportTarget> targets, CancellationToken cancellationToken = default)
    {
        var adapter = Volatile.Read(ref _enhancedCache);
        if (adapter is null) return new(0, targets.Count, false);
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = adapter.ReadSnapshot();
        if (snapshot is null) return new(0, targets.Count, true);
        var imported = 0;
        var skipped = 0;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            foreach (var target in targets)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(target.ImdbId) || target.MediaType is not ("movie" or "tv") ||
                    string.IsNullOrEmpty(target.TmdbId) || !target.TmdbId.All(char.IsAsciiDigit) || !IsRefreshDue(target.ImdbId) ||
                    !snapshot.Items.TryGetValue(target.MediaType + "-" + target.TmdbId, out var item) || item.FetchedAt > _clock.GetUtcNow())
                { skipped++; continue; }
                var entry = new CacheEntry(item.FetchedAt, item.Topics.ToArray(), JellyfinEnhancedCache.Source, item.Found, item.Confirmed);
                _cache.TryGetValue(target.ImdbId, out var previous);
                if (previous is { Found: true, Confirmed: true } && (!entry.Found || !entry.Confirmed || previous.StoredAt > entry.StoredAt))
                {
                    // JE may replace its old good entry with a transient failure: retain our good snapshot.
                    var until = NextRefresh(entry);
                    if (until <= _clock.GetUtcNow()) { skipped++; continue; }
                    _cache[target.ImdbId] = previous with { RetryAfter = until };
                }
                else if (previous is not null && previous.StoredAt > entry.StoredAt) { skipped++; continue; }
                else _cache[target.ImdbId] = entry;
                imported++;
            }
            var catalogue = snapshot.Catalogue;
            if (catalogue is not null && catalogue.FetchedAt <= _clock.GetUtcNow() &&
                (Volatile.Read(ref _catalogue) is not { } old || GetTopicCatalogueStatus().IsStale && old.StoredAt < catalogue.FetchedAt))
            {
                // JE has labels but no hierarchy IDs; preserve labels without inventing identities.
                var entry = new CatalogueEntry(catalogue.FetchedAt, catalogue.Topics.ToArray(), JellyfinEnhancedCache.Source);
                try
                {
                    SaveCatalogue(entry);
                    Volatile.Write(ref _catalogue, entry);
                    Volatile.Write(ref _catalogueError, null);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Volatile.Write(ref _catalogueError, "Enhanced catalogue import could not be saved; existing catalogue retained.");
                }
            }
            if (imported > 0) SaveCache();
            return new(imported, skipped, false);
        }
        finally { _gate.Release(); }
    }
}
