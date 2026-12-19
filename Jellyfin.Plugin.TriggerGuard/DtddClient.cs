using System.Collections.Concurrent;
using System.Net.Http;
using System.Text.Json;

namespace Jellyfin.Plugin.TriggerGuard;

public sealed record TopicStat(int TopicId, int YesSum, int NoSum);
public sealed record DtddTopic(int Id, string Name, int? CategoryId = null, string Category = "",
    int CategoryOrder = int.MaxValue, int? SuperCategoryId = null, string SuperCategory = "",
    int SuperCategoryOrder = int.MaxValue, int SortOrder = 0, string Keywords = "");
public sealed record DtddLookupResult(IReadOnlyList<TopicStat> Topics, bool IsAvailable, bool IsStale, string? Error);

/// <summary>DTDD transport with bounded request rate and an optional persistent, permanent cache and refresh-on-age eligibility.</summary>
public sealed partial class DtddClient : IDisposable
{
    private readonly HttpClient _http;
    private Settings _settings = new(string.Empty, TimeSpan.FromMinutes(1d / 25), TimeSpan.FromDays(30));
    private readonly string? _cachePath;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<string, CacheEntry> _cache = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset _lastRequest = DateTimeOffset.MinValue;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public DtddClient(HttpClient http, string apiKey, int requestsPerMinute = 25,
        TimeSpan? cacheTtl = null, string? cachePath = null, TimeProvider? timeProvider = null)
    {
        _clock = timeProvider ?? TimeProvider.System;
        _http = http ?? throw new ArgumentNullException(nameof(http));
        Configure(apiKey, requestsPerMinute, cacheTtl ?? TimeSpan.FromDays(30));
        _cachePath = cachePath;
        LoadCache();
        LoadCatalogue();
    }

    public void Configure(string apiKey, int requestsPerMinute, TimeSpan cacheTtl)
    {
        if (requestsPerMinute <= 0) throw new ArgumentOutOfRangeException(nameof(requestsPerMinute));
        if (cacheTtl < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(cacheTtl));
        Volatile.Write(ref _settings, new(apiKey ?? string.Empty, TimeSpan.FromMinutes(1d / requestsPerMinute), cacheTtl));
    }

    /// <summary>Skips successful entries younger than the interval; refresh=true is an explicit manual force.</summary>
    public async Task<DtddLookupResult> LookupAsync(string imdbId, bool refresh = false,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(imdbId)) throw new ArgumentException("IMDb ID is required.", nameof(imdbId));
        cancellationToken.ThrowIfCancellationRequested();
        // Fresh local reads never wait behind another title's remote refresh.
        if (!refresh && _cache.TryGetValue(imdbId, out var local) &&
            !IsDue(local))
            return Result(local);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _cache.TryGetValue(imdbId, out var cached);
            if (!refresh && cached is not null && !IsDue(cached))
                return Result(cached);
            try
            {
                using var search = await GetAsync("dddsearch?imdb=" + Uri.EscapeDataString(imdbId), cancellationToken).ConfigureAwait(false);
                var mediaId = FindMediaId(search.RootElement, imdbId);
                if (mediaId is null)
                {
                    var root = search.RootElement;
                    if (root.ValueKind == JsonValueKind.Array || root.ValueKind == JsonValueKind.Object && root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
                    {
                        var miss = new CacheEntry(_clock.GetUtcNow(), [], Found: false);
                        _cache[imdbId] = cached is { Found: true, Confirmed: true } ? cached with { RetryAfter = NextRefresh(miss) } : miss;
                        SaveCache();
                        return cached is { Found: true, Confirmed: true } ? Result(_cache[imdbId]) : Result(miss);
                    }
                    throw new JsonException("No matching media was returned.");
                }
                using var media = await GetAsync("media/" + mediaId.Value, cancellationToken).ConfigureAwait(false);
                var topics = ParseStats(media.RootElement);
                _cache[imdbId] = new(_clock.GetUtcNow(), topics);
                SaveCache();
                return new(topics.ToArray(), true, false, null);
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or InvalidOperationException or KeyNotFoundException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // Never expose request URLs, response bodies, or credentials through diagnostics.
                var failure = new CacheEntry(_clock.GetUtcNow(), [], Found: false, Confirmed: false);
                var retained = cached is { Found: true, Confirmed: true } ? cached with { RetryAfter = NextRefresh(failure) } : failure;
                _cache[imdbId] = retained;
                SaveCache();
                return Result(retained, "Using cached DTDD data because refresh failed.");
            }
        }
        finally { _gate.Release(); }
    }

    /// <summary>Reads disk-loaded data without contacting DTDD, including entries eligible for refresh.</summary>
    public bool TryGetCached(string imdbId, out DtddLookupResult result)
    {
            if (_cache.TryGetValue(imdbId, out var entry))
            {
                result = Result(entry);
                return true;
            }
            result = new(Array.Empty<TopicStat>(), false, false, "No cached DTDD data is available.");
            return false;
    }

    public async Task ClearCacheAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { _cache.Clear(); SaveCache(); }
        finally { _gate.Release(); }
    }

    /// <summary>Explicitly removes one title without affecting other titles or the catalogue.</summary>
    public async Task<bool> ClearCacheEntryAsync(string imdbId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(imdbId)) throw new ArgumentException("IMDb ID is required.", nameof(imdbId));
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var removed = _cache.TryRemove(imdbId, out _);
            if (removed) SaveCache();
            return removed;
        }
        finally { _gate.Release(); }
    }

    private async Task<JsonDocument> GetAsync(string path, CancellationToken cancellationToken)
    {
        var settings = Volatile.Read(ref _settings);
        if (string.IsNullOrWhiteSpace(settings.ApiKey)) throw new InvalidOperationException("DTDD API key is not configured.");
        var delay = settings.Interval - (DateTimeOffset.UtcNow - _lastRequest);
        if (delay > TimeSpan.Zero) await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        using var request = new HttpRequestMessage(HttpMethod.Get,
            new Uri(_http.BaseAddress ?? new Uri("https://www.doesthedogdie.com/"), path));
        request.Headers.Add("X-API-KEY", settings.ApiKey);
        request.Headers.Accept.ParseAdd("application/json");
        _lastRequest = DateTimeOffset.UtcNow;
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private static int? FindMediaId(JsonElement root, string imdbId)
    {
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("items", out var items)) root = items;
        if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in root.EnumerateArray())
                if (item.TryGetProperty("imdbId", out var id) &&
                    string.Equals(id.GetString(), imdbId, StringComparison.OrdinalIgnoreCase)) return ReadInt(item, "id");
            // Some legacy responses omit IMDb IDs; accept only an unambiguous single result.
            return root.GetArrayLength() == 1 && !root[0].TryGetProperty("imdbId", out _) ? ReadInt(root[0], "id") : null;
        }
        return root.ValueKind == JsonValueKind.Object && root.TryGetProperty("id", out _) ? ReadInt(root, "id") : null;
    }

    private static TopicStat[] ParseStats(JsonElement root)
    {
        if (!root.TryGetProperty("topicItemStats", out var stats) || stats.ValueKind != JsonValueKind.Array)
            throw new JsonException("Missing topic statistics.");
        var parsed = stats.EnumerateArray().Select(item => new TopicStat(
            item.TryGetProperty("topicId", out _) ? ReadInt(item, "topicId") : ReadInt(item.GetProperty("topic"), "id"), ReadInt(item, "yesSum"), ReadInt(item, "noSum"))).ToArray();
        if (!ValidStats(parsed))
            throw new JsonException("Invalid or duplicate topic statistics.");
        return parsed;
    }

    private static bool ValidStats(TopicStat[] stats) =>
        stats.All(stat => stat is not null && stat.TopicId > 0 && stat.YesSum >= 0 && stat.NoSum >= 0) &&
        stats.Select(stat => stat.TopicId).Distinct().Count() == stats.Length;

    private static int ReadInt(JsonElement item, string name)
    {
        if (!item.TryGetProperty(name, out var value)) throw new JsonException("Missing numeric field.");
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)) return number;
        if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out number)) return number;
        throw new JsonException("Invalid numeric field.");
    }

    private void LoadCache()
    {
        if (_cachePath is null) return;
        try
        {
            var entries = JsonSerializer.Deserialize<Dictionary<string, CacheEntry>>(File.ReadAllText(_cachePath), JsonOptions);
            if (entries is not null)
                foreach (var pair in entries)
                    if (pair.Value?.Topics is not null && ValidStats(pair.Value.Topics)) _cache[pair.Key] = pair.Value;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
    }

    private void SaveCache()
    {
        if (_cachePath is null) return;
        var temporaryPath = _cachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_cachePath))!);
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(_cache));
            File.Move(temporaryPath, _cachePath, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        finally { try { File.Delete(temporaryPath); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
    }

    public void Dispose() => _gate.Dispose();
    private sealed record Settings(string ApiKey, TimeSpan Interval, TimeSpan RefreshInterval);
    public sealed record CacheEntry(DateTimeOffset StoredAt, TopicStat[] Topics,
        string Source = "DoesTheDogDie", bool Found = true, bool Confirmed = true, DateTimeOffset? RetryAfter = null);
}
