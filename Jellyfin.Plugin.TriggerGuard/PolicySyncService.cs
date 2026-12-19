using Jellyfin.Data;
using MediaBrowser.Controller.Drawing;
using MediaBrowser.Model.Entities;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.TriggerGuard;

public static class ManagedTags
{
    public const string Prefix = "triggerguard:rule:";
    public static string ForRule(Guid id) => Prefix + id.ToString("D");
    public static bool IsManaged(string tag) => tag.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
        && Guid.TryParseExact(tag[Prefix.Length..], "D", out _);
    public static string[] Reconcile(IEnumerable<string> existing, IEnumerable<string> desired)
        => existing.Where(tag => !IsManaged(tag)).Concat(desired.Distinct(StringComparer.OrdinalIgnoreCase)).ToArray();
}

/// <summary>Serializes library and policy writes; application itself only reads the persistent cache.</summary>
public sealed class PolicySyncService(ILibraryManager library, IUserManager users, DtddProvider provider, IImageProcessor imageProcessor)
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task SyncMetadataAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        // Import a shared catalogue before considering a remote refresh.
        await SyncItemsAsync(GetItems(), progress, cancellationToken).ConfigureAwait(false);
        await provider.Current.RefreshTopicsAsync(false, cancellationToken).ConfigureAwait(false);
        await ApplyAsync(progress, cancellationToken).ConfigureAwait(false);
    }

    public async Task SyncAddedItemsAsync(IEnumerable<Guid> itemIds, CancellationToken cancellationToken)
    {
        var items = itemIds.Distinct().Select(library.GetItemById).Where(item => item is Movie or Episode or Series).ToArray();
        await SyncItemsAsync(items!, new Progress<double>(), cancellationToken).ConfigureAwait(false);
    }

    private async Task SyncItemsAsync(IEnumerable<BaseItem> items, IProgress<double> progress, CancellationToken cancellationToken)
    {
        var client = provider.Current;
        var batch = items.ToArray();
        var episodeIds = GetItems().OfType<Episode>().Select(ImdbId).Where(id => id is not null).Select(id => id!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        await provider.ImportEnhancedAsync(EnhancedImportTargets.Create(batch, client.IsRefreshDue, episodeIds), cancellationToken).ConfigureAwait(false);
        var ids = EnhancedImportTargets.DirectLookupIds(batch);
        for (var index = 0; index < ids.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Shared by scheduled/manual task runs and newly added items; only targeted force bypasses eligibility.
            await client.LookupAsync(ids[index]!, false, cancellationToken).ConfigureAwait(false);
            progress.Report((index + 1d) / Math.Max(1, ids.Count) * 100);
        }
    }

    public Task<EnhancedImportSummary> ImportEnhancedOnlyAsync(CancellationToken cancellationToken)
    {
        var client = provider.Current;
        return provider.ImportEnhancedAsync(EnhancedImportTargets.Create(GetItems(), client.IsRefreshDue), cancellationToken);
    }

    private IReadOnlyList<BaseItem> GetItems() => library.GetItemList(new InternalItemsQuery
    {
        Recursive = true,
        IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Episode, BaseItemKind.Series]
    });

    public async Task ApplyAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var plugin = Plugin.Instance ?? throw new InvalidOperationException("Plugin is not initialized.");
            var rules = plugin.Configuration.Rules.Where(rule => rule.Enabled).ToArray();
            var items = GetItems();
            var client = provider.Current;
            var desired = PolicyPlanner.Plan(items, rules, (item, rule) => Matches(item, rule, client), plugin.Configuration.ExcludedItemIds.ToHashSet());

            for (var index = 0; index < items.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var item = items[index];
                var tags = ManagedTags.Reconcile(item.Tags, desired[item.Id]);
                if (!item.Tags.SequenceEqual(tags, StringComparer.OrdinalIgnoreCase))
                {
                    item.Tags = tags;
                    await library.UpdateItemAsync(item, item.GetParent(), ItemUpdateType.MetadataEdit, cancellationToken).ConfigureAwait(false);
                }
                progress.Report((index + 1d) / Math.Max(1, items.Count) * 100);
            }

            foreach (var user in users.GetUsers())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var existing = user.GetPreference(PreferenceKind.BlockedTags);
                var tags = ManagedTags.Reconcile(existing, rules.Where(rule => RuleEvaluator.IsUserTargeted(rule, user.Id, user.Username))
                    .Select(rule => ManagedTags.ForRule(rule.Id)));
                if (existing.SequenceEqual(tags, StringComparer.OrdinalIgnoreCase)) continue;
                user.SetPreference(PreferenceKind.BlockedTags, tags);
                await users.UpdateUserAsync(user).ConfigureAwait(false);
            }
            progress.Report(100);
        }
        finally { _gate.Release(); }
    }

    public async Task RegisterNewUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var plugin = Plugin.Instance ?? throw new InvalidOperationException("Plugin is not initialized.");
            lock (plugin.ConfigurationSync)
            {
                bool changed = PolicyPlanner.CaptureNewUser(plugin.Configuration, userId);
                if (changed) plugin.SaveConfiguration();
            }
        }
        finally { _gate.Release(); }
    }

    public async Task<bool> SetExcludedAsync(Guid itemId, bool excluded, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (library.GetItemById(itemId) is not (Movie or Episode or Series)) return false;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var plugin = Plugin.Instance ?? throw new InvalidOperationException("Plugin is not initialized.");
            lock (plugin.ConfigurationSync)
            {
                var ids = plugin.Configuration.ExcludedItemIds;
                if (excluded && !ids.Contains(itemId)) ids.Add(itemId);
                else if (!excluded) ids.RemoveAll(id => id == itemId);
                plugin.SaveConfiguration();
            }
        }
        finally { _gate.Release(); }
        await ApplyAsync(new Progress<double>(), cancellationToken).ConfigureAwait(false);
        return true;
    }

    public TriggerGuardItemPage GetManagedItems(string? searchTerm, int startIndex, int limit, string status)
    {
        var plugin = Plugin.Instance ?? throw new InvalidOperationException("Plugin is not initialized.");
        TriggerRule[] rules;
        HashSet<Guid> excluded;
        lock (plugin.ConfigurationSync)
        {
            rules = plugin.Configuration.Rules.ToArray();
            excluded = plugin.Configuration.ExcludedItemIds.ToHashSet();
        }
        var items = GetItems();
        var client = provider.Current;
        var planned = PolicyPlanner.Plan(items, rules, (item, rule) => Matches(item, rule, client));
        return ManagedItemListing.Create(items, rules, excluded, planned, searchTerm, startIndex, limit, status, item =>
        {
            var source = item is Episode episode && library.GetItemById(episode.SeriesId) is Series series && series.HasImage(ImageType.Primary, 0) ? series : item;
            var image = source.GetImageInfo(ImageType.Primary, 0);
            return image is null ? (null, null) : (source.Id, imageProcessor.GetImageCacheTag(source, image));
        }, item =>
        {
            var series = item is Episode episode ? library.GetItemById(episode.SeriesId) : null;
            var source = TitleCardImages.Select(item, series);
            if (source is null) return null;
            var image = source.Item.GetImageInfo(source.Type, 0);
            return image is null ? null : new TitleCardImage(source.Item.Id, source.Type.ToString(), imageProcessor.GetImageCacheTag(source.Item, image));
        });
    }

    public TriggerGuardCachePage GetCachedTitles(string? searchTerm, int startIndex, int limit, string status)
        => CacheInspection.List(provider.Current.GetCachedTitles(), GetItems(), searchTerm, startIndex, limit, status);

    public TriggerGuardCachedTitleDetails? GetCachedTitle(string imdbId)
    {
        var client = provider.Current;
        var snapshot = client.GetCachedTitles().FirstOrDefault(entry => string.Equals(entry.ImdbId, imdbId, StringComparison.OrdinalIgnoreCase));
        return snapshot is null ? null : CacheInspection.Details(snapshot, GetItems(), client.GetCachedTopics());
    }

    private static string? ImdbId(BaseItem item)
        => item.ProviderIds.TryGetValue("Imdb", out var id) ? id : null;

    private static bool Matches(BaseItem item, TriggerRule rule, DtddClient client)
    {
        var id = ImdbId(item);
        IReadOnlyDictionary<int, TopicStat>? stats = null;
        if (id is not null && client.TryGetCached(id, out var cached) && cached.IsAvailable)
            stats = cached.Topics.GroupBy(stat => stat.TopicId).ToDictionary(group => group.Key, group => group.First());
        return RuleEvaluator.Evaluate(rule, stats);
    }
}

public static class PolicyPlanner
{
    public static bool CaptureNewUser(PluginConfiguration configuration, Guid userId)
    {
        bool changed = false;
        foreach (var rule in configuration.Rules.Where(rule => rule.ApplyToNewUsersByDefault))
            if (!rule.TargetUserIds.Contains(userId)) { rule.TargetUserIds.Add(userId); changed = true; }
        return changed;
    }

    public static Dictionary<Guid, HashSet<string>> Plan(IReadOnlyList<BaseItem> items,
        IEnumerable<TriggerRule> rules, Func<BaseItem, TriggerRule, bool> matches, IReadOnlySet<Guid>? exclusions = null)
    {
        var desired = items.ToDictionary(item => item.Id, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        foreach (var rule in rules.Where(rule => rule.Enabled))
        {
            var tag = ManagedTags.ForRule(rule.Id);
            foreach (var movie in items.OfType<Movie>())
                if (exclusions?.Contains(movie.Id) != true && matches(movie, rule)) desired[movie.Id].Add(tag);
            if (rule.MediaScope == MediaScope.Episode)
            {
                foreach (var episode in items.OfType<Episode>())
                if (exclusions?.Contains(episode.Id) != true && matches(episode, rule)) desired[episode.Id].Add(tag);
            }
            else
            {
                var matchedSeriesIds = items.OfType<Episode>()
                .Where(episode => exclusions?.Contains(episode.Id) != true && matches(episode, rule)).Select(episode => episode.SeriesId).ToHashSet();
                foreach (var series in items.OfType<Series>())
                if (exclusions?.Contains(series.Id) != true && matchedSeriesIds.Contains(series.Id)) desired[series.Id].Add(tag);
            }
        }

        return desired;
    }
}
