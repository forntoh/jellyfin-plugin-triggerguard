using System.Text.Json;

namespace Jellyfin.Plugin.TriggerGuard;

public sealed record TopicCatalogueStatus(bool Available, bool IsStale, DateTimeOffset? UpdatedAt, int Count, string? Error, DateTimeOffset? NextRefreshAt = null, string Source = "DoesTheDogDie");

public sealed partial class DtddClient
{
    private CatalogueEntry? _catalogue;
    private string? _catalogueError;
    private string? CataloguePath => _cachePath is null ? null : _cachePath + ".catalogue.json";

    /// <summary>Searches only the last complete local catalogue, including data eligible for refresh; cached data never expires.</summary>
    public Task<IReadOnlyList<DtddTopic>> SearchTopicsAsync(string query, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var topics = Volatile.Read(ref _catalogue)?.Topics ?? [];
        IReadOnlyList<DtddTopic> result = topics.Where(topic => string.IsNullOrWhiteSpace(query)
            || topic.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            || topic.Keywords.Contains(query, StringComparison.OrdinalIgnoreCase)
            || topic.Category.Contains(query, StringComparison.OrdinalIgnoreCase)
            || topic.SuperCategory.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        return Task.FromResult(result);
    }

    public TopicCatalogueStatus GetTopicCatalogueStatus()
    {
        var entry = Volatile.Read(ref _catalogue);
        var available = entry is { Topics.Length: > 0 };
        var stale = entry is not null && (available
            ? _clock.GetUtcNow() - entry.StoredAt >= Volatile.Read(ref _settings).RefreshInterval
            : _clock.GetUtcNow() >= CatalogueNextRefresh(entry));
        return new(available, stale,
            available ? entry!.StoredAt : null, entry?.Topics.Length ?? 0, Volatile.Read(ref _catalogueError) ?? (entry is not null && !available ? "Topic catalogue lookup is unavailable." : null),
            entry is null ? null : CatalogueNextRefresh(entry), entry?.Source ?? "DoesTheDogDie");
    }

    /// <summary>Atomically replaces the catalogue only after all official hierarchy endpoints validate.</summary>
    public async Task<TopicCatalogueStatus> RefreshTopicsAsync(bool refresh = false, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!refresh && Volatile.Read(ref _catalogue) is { } cached && _clock.GetUtcNow() < CatalogueNextRefresh(cached)) return GetTopicCatalogueStatus();
            try
            {
                using var topics = await GetAsync("api/v3/topics", cancellationToken).ConfigureAwait(false);
                using var categories = await GetAsync("api/v3/topiccategories", cancellationToken).ConfigureAwait(false);
                using var superCategories = await GetAsync("api/v3/topicsupercategories", cancellationToken).ConfigureAwait(false);
                var parsed = ParseCatalogue(topics.RootElement, categories.RootElement, superCategories.RootElement);
                cancellationToken.ThrowIfCancellationRequested();
                var entry = new CatalogueEntry(_clock.GetUtcNow(), parsed);
                SaveCatalogue(entry);
                Volatile.Write(ref _catalogue, entry);
                Volatile.Write(ref _catalogueError, null);
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException or KeyNotFoundException or TaskCanceledException or IOException or UnauthorizedAccessException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Volatile.Write(ref _catalogueError, "Topic catalogue refresh failed; the last complete local catalogue remains available.");
                var previous = Volatile.Read(ref _catalogue);
                var retained = previous is null ? new CatalogueEntry(_clock.GetUtcNow(), [], RetryAfter: _clock.GetUtcNow() + JellyfinEnhancedCache.RetryInterval)
                    : previous with { RetryAfter = _clock.GetUtcNow() + JellyfinEnhancedCache.RetryInterval };
                Volatile.Write(ref _catalogue, retained);
                try { SaveCatalogue(retained); } catch (Exception saveError) when (saveError is IOException or UnauthorizedAccessException) { }
            }
            return GetTopicCatalogueStatus();
        }
        finally { _gate.Release(); }
    }

    public async Task ClearTopicsAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Delete first: a failed disk operation must not falsely report a durable clear.
            if (CataloguePath is { } path) File.Delete(path);
            Volatile.Write(ref _catalogue, null);
            Volatile.Write(ref _catalogueError, null);
        }
        finally { _gate.Release(); }
    }

    private static DtddTopic[] ParseCatalogue(JsonElement topics, JsonElement categories, JsonElement superCategories)
    {
        static JsonElement Array(JsonElement root, string property)
        {
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty(property, out var value)) root = value;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0) throw new JsonException("Incomplete topic catalogue.");
            return root;
        }
        static string Name(JsonElement value)
        {
            if (!value.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(name.GetString()))
                throw new JsonException("Missing catalogue name.");
            return name.GetString()!;
        }
        var supers = Array(superCategories, "topicsupercategories").EnumerateArray()
            .Select((value, order) => (Id: ReadInt(value, "id"), Name: Name(value), Order: order)).ToArray();
        var cats = Array(categories, "topiccategories").EnumerateArray()
            .Select((value, order) => (Id: ReadInt(value, "id"), Name: Name(value), SuperId: ReadInt(value, "topicSuperCategoryId"), Order: order)).ToArray();
        if (supers.Any(value => value.Id <= 0) || cats.Any(value => value.Id <= 0)
            || supers.Select(value => value.Id).Distinct().Count() != supers.Length || cats.Select(value => value.Id).Distinct().Count() != cats.Length)
            throw new JsonException("Invalid category identities.");
        var result = new List<DtddTopic>();
        foreach (var (value, order) in Array(topics, "topics").EnumerateArray().Select((value, order) => (value, order)))
        {
            var categoryId = ReadInt(value, "topicCategoryId");
            var category = cats.FirstOrDefault(category => category.Id == categoryId);
            var super = supers.FirstOrDefault(super => super.Id == category.SuperId);
            if (category.Name is null || super.Name is null) throw new JsonException("Missing catalogue hierarchy.");
            result.Add(new(ReadInt(value, "id"), Name(value), categoryId, category.Name, category.Order,
                super.Id, super.Name, super.Order, order,
                value.TryGetProperty("keywords", out var keywords) && keywords.ValueKind == JsonValueKind.String ? keywords.GetString() ?? "" : ""));
        }
        var parsed = result.ToArray();
        if (!ValidCatalogue(parsed)) throw new JsonException("Invalid topic catalogue.");
        // API response order is retained within the official supercategory/category hierarchy.
        return parsed.OrderBy(topic => topic.SuperCategoryOrder).ThenBy(topic => topic.CategoryOrder).ThenBy(topic => topic.SortOrder).ToArray();
    }

    private static bool ValidCatalogue(DtddTopic[]? topics) => topics is { Length: > 0 }
        && topics.All(topic => topic is not null && topic.Id > 0 && !string.IsNullOrWhiteSpace(topic.Name)
            && topic.Keywords is not null && topic.CategoryId > 0 && !string.IsNullOrWhiteSpace(topic.Category) && topic.SuperCategoryId > 0 && !string.IsNullOrWhiteSpace(topic.SuperCategory))
        && topics.Select(topic => topic.Id).Distinct().Count() == topics.Length;

    private void LoadCatalogue()
    {
        if (CataloguePath is not { } path) return;
        try
        {
            var entry = JsonSerializer.Deserialize<CatalogueEntry>(File.ReadAllText(path), JsonOptions);
            if (entry is not null && (ValidCatalogue(entry.Topics) || entry.Source == JellyfinEnhancedCache.Source && ValidEnhancedCatalogue(entry.Topics)
                || entry.Topics is { Length: 0 } && entry.RetryAfter is not null)) _catalogue = entry;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
    }

    private void SaveCatalogue(CatalogueEntry entry)
    {
        if (CataloguePath is not { } path) return;
        var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(entry));
            File.Move(temporaryPath, path, true);
        }
        finally { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); }
    }

    private DateTimeOffset CatalogueNextRefresh(CatalogueEntry entry)
    {
        var next = entry.StoredAt + Volatile.Read(ref _settings).RefreshInterval;
        if (entry.Topics.Length == 0) next = entry.StoredAt + JellyfinEnhancedCache.RetryInterval;
        return entry.RetryAfter is { } retry && retry > next ? retry : next;
    }

    private static bool ValidEnhancedCatalogue(DtddTopic[]? topics) => topics is { Length: > 0 }
        && topics.All(topic => topic is not null && topic.Id > 0 && !string.IsNullOrWhiteSpace(topic.Name) && topic.Keywords is not null)
        && topics.Select(topic => topic.Id).Distinct().Count() == topics.Length;

    public sealed record CatalogueEntry(DateTimeOffset StoredAt, DtddTopic[] Topics, string Source = "DoesTheDogDie", DateTimeOffset? RetryAfter = null);
}
