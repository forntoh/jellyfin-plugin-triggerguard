using System.Net;
using System.Text;
using Xunit;

namespace Jellyfin.Plugin.TriggerGuard.Tests;

public sealed class RefreshEligibilityTests
{
    [Fact]
    public async Task TitlesSkipYoungerThanThirtyDaysAndRefreshAtExactBoundary()
    {
        var clock = new ManualClock();
        var calls = 0;
        using var http = Http(request => { calls++; return Response(request); });
        using var client = Client(http, clock);
        await client.LookupAsync("tt1");
        var storedAt = Assert.Single(client.GetCachedTitles()).StoredAt;
        clock.Now += TimeSpan.FromDays(30) - TimeSpan.FromTicks(1);
        await client.LookupAsync("tt1");
        Assert.Equal(2, calls);
        Assert.False(Assert.Single(client.GetCachedTitles()).IsStale);
        Assert.Equal(storedAt + TimeSpan.FromDays(30), Assert.Single(client.GetCachedTitles()).NextRefreshAt);
        clock.Now += TimeSpan.FromTicks(1);
        Assert.True(Assert.Single(client.GetCachedTitles()).IsStale);
        await client.LookupAsync("tt1");
        Assert.Equal(4, calls);
        Assert.Equal(clock.Now, Assert.Single(client.GetCachedTitles()).StoredAt);
        await client.LookupAsync("tt1");
        Assert.Equal(4, calls);
        await client.LookupAsync("tt1", refresh: true);
        Assert.Equal(6, calls);
    }

    [Fact]
    public async Task CatalogueSkipsYoungerThanThirtyDaysAndRefreshesAtExactBoundary()
    {
        var clock = new ManualClock();
        var calls = 0;
        using var http = Http(request => { calls++; return Response(request); });
        using var client = Client(http, clock);
        await client.RefreshTopicsAsync();
        Assert.Equal(clock.Now + TimeSpan.FromDays(30), client.GetTopicCatalogueStatus().NextRefreshAt);
        clock.Now += TimeSpan.FromDays(30) - TimeSpan.FromTicks(1);
        await client.RefreshTopicsAsync();
        Assert.Equal(3, calls);
        clock.Now += TimeSpan.FromTicks(1);
        Assert.True(client.GetTopicCatalogueStatus().IsStale);
        await client.RefreshTopicsAsync();
        Assert.Equal(6, calls);
        await client.RefreshTopicsAsync();
        Assert.Equal(6, calls);
        await client.RefreshTopicsAsync(refresh: true);
        Assert.Equal(9, calls);
    }

    [Fact]
    public async Task IndefiniteOfflineRetentionPreservesLegacyDiskDataAndSuccessDates()
    {
        var path = Path.Combine(Path.GetTempPath(), "triggerguard-retention-" + Guid.NewGuid() + ".json");
        var clock = new ManualClock();
        try
        {
            using var online = Http(Response);
            using (var client = Client(online, clock, path))
            {
                await client.LookupAsync("tt1");
                await client.LookupAsync("tt2");
                await client.RefreshTopicsAsync();
            }
            var titleDisk = await File.ReadAllTextAsync(path);
            var catalogueDisk = await File.ReadAllTextAsync(path + ".catalogue.json");
            clock.Now += TimeSpan.FromDays(3650);
            using var offline = Http(_ => new(HttpStatusCode.ServiceUnavailable));
            using (var restored = Client(offline, clock, path))
            {
                Assert.True(restored.TryGetCached("tt1", out var cached));
                Assert.True(cached.IsStale);
                Assert.True((await restored.LookupAsync("tt1")).IsAvailable);
                var catalogue = await restored.RefreshTopicsAsync();
                Assert.True(catalogue.Available);
                Assert.True(catalogue.IsStale);
                Assert.Equal(clock.Now - TimeSpan.FromDays(3650), catalogue.UpdatedAt);
                using var originalTitles = System.Text.Json.JsonDocument.Parse(titleDisk);
                using var retainedTitles = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(path));
                Assert.Equal(originalTitles.RootElement.GetProperty("tt1").GetProperty("StoredAt").GetString(), retainedTitles.RootElement.GetProperty("tt1").GetProperty("StoredAt").GetString());
                Assert.True(System.Text.Json.JsonElement.DeepEquals(originalTitles.RootElement.GetProperty("tt1").GetProperty("Topics"), retainedTitles.RootElement.GetProperty("tt1").GetProperty("Topics")));
                using var originalCatalogue = System.Text.Json.JsonDocument.Parse(catalogueDisk);
                using var retainedCatalogue = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(path + ".catalogue.json"));
                Assert.Equal(originalCatalogue.RootElement.GetProperty("StoredAt").GetString(), retainedCatalogue.RootElement.GetProperty("StoredAt").GetString());
                Assert.True(System.Text.Json.JsonElement.DeepEquals(originalCatalogue.RootElement.GetProperty("Topics"), retainedCatalogue.RootElement.GetProperty("Topics")));
                Assert.Equal(2, restored.GetCachedTitles().Count);
                await restored.ClearCacheEntryAsync("tt1");
                Assert.False(restored.TryGetCached("tt1", out _));
                Assert.True(restored.TryGetCached("tt2", out _));
                Assert.True(restored.GetTopicCatalogueStatus().Available);
            }
            using var restarted = Client(offline, clock, path);
            Assert.False(restarted.TryGetCached("tt1", out _));
            Assert.True(restarted.TryGetCached("tt2", out _));
            Assert.True(restarted.GetTopicCatalogueStatus().Available);
        }
        finally { File.Delete(path); File.Delete(path + ".catalogue.json"); }
    }

    private static DtddClient Client(HttpClient http, TimeProvider clock, string? path = null) =>
        new(http, "test-key", 60000000, cachePath: path, timeProvider: clock);
    private static HttpResponseMessage Response(HttpRequestMessage request) => Json(request.RequestUri!.AbsolutePath switch
    {
        "/dddsearch" => """{"items":[{"id":42}]}""",
        "/media/42" => """{"topicItemStats":[{"topicId":153,"yesSum":3,"noSum":1}]}""",
        "/api/v3/topics" => """[{"id":153,"name":"a dog dies","topicCategoryId":1}]""",
        "/api/v3/topiccategories" => """[{"id":1,"name":"Animals","topicSuperCategoryId":1}]""",
        "/api/v3/topicsupercategories" => """[{"id":1,"name":"Content"}]""",
        _ => throw new InvalidOperationException("Unexpected request")
    });
    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
        { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    private static HttpClient Http(Func<HttpRequestMessage, HttpResponseMessage> respond) => new(new Handler(respond));
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(respond(request));
    }
    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
