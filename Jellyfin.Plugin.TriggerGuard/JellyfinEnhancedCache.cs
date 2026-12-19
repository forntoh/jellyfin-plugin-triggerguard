using System.Collections.ObjectModel;
using System.Text.Json;

namespace Jellyfin.Plugin.TriggerGuard;

public sealed record EnhancedImportTarget(string ImdbId, string MediaType, string TmdbId);
public sealed record EnhancedImportSummary(int Imported, int Skipped, bool Unavailable);
public sealed record EnhancedCacheStatus(bool Detected, bool Available, string? Error);
public sealed record EnhancedTitleSnapshot(DateTimeOffset FetchedAt, bool Found, bool Confirmed, IReadOnlyList<TopicStat> Topics);
public sealed record EnhancedCatalogueSnapshot(DateTimeOffset FetchedAt, IReadOnlyList<DtddTopic> Topics);
public sealed record EnhancedCacheSnapshot(IReadOnlyDictionary<string, EnhancedTitleSnapshot> Items, EnhancedCatalogueSnapshot? Catalogue);

/// <summary>Reads JE schema 1 disk snapshots only. Never calls JE, writes its files, or uses its credentials.</summary>
public sealed class JellyfinEnhancedCache(string path)
{
    public const string Source = "JellyfinEnhanced";
    public static readonly TimeSpan PositiveInterval = TimeSpan.FromDays(30);
    public static readonly TimeSpan NegativeInterval = TimeSpan.FromDays(14);
    public static readonly TimeSpan RetryInterval = TimeSpan.FromHours(1);
    public static readonly TimeSpan CatalogueInterval = TimeSpan.FromDays(30);
    public bool IsDetected => File.Exists(path);

    public EnhancedCacheStatus GetStatus()
    {
        var detected = IsDetected;
        var available = detected && ReadSnapshot() is not null;
        return new(detected, available, detected && !available ? "Enhanced cache is unreadable or has an unsupported schema." : null);
    }

    public EnhancedCacheSnapshot? ReadSnapshot()
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > 64 * 1024 * 1024) return null;
            using var json = JsonDocument.Parse(stream);
            var root = json.RootElement;
            if (Int(root, "SchemaVersion") != 1 || !root.TryGetProperty("Items", out var entries) || entries.ValueKind != JsonValueKind.Object) return null;
            var items = new Dictionary<string, EnhancedTitleSnapshot>(StringComparer.Ordinal);
            foreach (var item in entries.EnumerateObject())
            {
                try
                {
                    var found = Bool(item.Value, "Found");
                    var confirmed = Bool(item.Value, "Confirmed");
                    var at = Timestamp(item.Value);
                    if (found && !confirmed) continue;
                    if (!item.Value.TryGetProperty("Topics", out var topics) || topics.ValueKind != JsonValueKind.Array) continue;
                    var stats = topics.EnumerateArray().Select(topic => new TopicStat(Int(topic, "Id"), Int(topic, "Yes"), Int(topic, "No"))).ToArray();
                    if (stats.Any(stat => stat.TopicId <= 0 || stat.YesSum < 0 || stat.NoSum < 0) || stats.Select(stat => stat.TopicId).Distinct().Count() != stats.Length) continue;
                    if (!found && stats.Length > 0) continue;
                    if (!items.TryAdd(item.Name, new(at, found, confirmed, Array.AsReadOnly(stats)))) return null;
                }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentOutOfRangeException) { }
            }
            EnhancedCatalogueSnapshot? catalogue = null;
            if (root.TryGetProperty("Catalog", out var catalog) && catalog.ValueKind == JsonValueKind.Object)
            {
                try
                {
                    var at = Timestamp(catalog);
                    var topics = catalog.GetProperty("Topics").EnumerateArray().Select(topic =>
                        new DtddTopic(Int(topic, "Id"), Text(topic, "Name"), Category: Text(topic, "Category"), SuperCategory: Text(topic, "Group"))).ToArray();
                    if (topics.Length > 0 && topics.All(topic => topic.Id > 0 && !string.IsNullOrWhiteSpace(topic.Name)) && topics.Select(topic => topic.Id).Distinct().Count() == topics.Length)
                        catalogue = new(at, Array.AsReadOnly(topics));
                }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentOutOfRangeException or KeyNotFoundException) { }
            }
            return new(new ReadOnlyDictionary<string, EnhancedTitleSnapshot>(items), catalogue);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentOutOfRangeException) { return null; }
    }

    private static int Int(JsonElement item, string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
        ? number : throw new JsonException("Invalid integer field.");
    private static bool Bool(JsonElement item, string name) => item.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
        ? value.GetBoolean() : throw new JsonException("Invalid boolean field.");
    private static string Text(JsonElement item, string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
        ? value.GetString()! : throw new JsonException("Invalid string field.");
    private static DateTimeOffset Timestamp(JsonElement item)
    {
        if (!item.TryGetProperty("FetchedAtUnixMs", out var value) || value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var number) || number <= 0)
            throw new JsonException("Invalid cache timestamp.");
        return DateTimeOffset.FromUnixTimeMilliseconds(number);
    }
}
