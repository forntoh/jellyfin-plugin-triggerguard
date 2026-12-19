using System.Net;
using System.Text.Json;
using Xunit;

namespace Jellyfin.Plugin.TriggerGuard.Tests;

public sealed class EnhancedCacheTests
{
    [Theory]
    [InlineData(true, true, 30)]
    [InlineData(false, true, 14)]
    public async Task OriginalTimestampSourceAndOutcomeSurviveRestartAndSuppressRequests(bool found, bool confirmed, int days)
    {
        var path = Temp();
        var own = Temp();
        var clock = new Clock();
        try
        {
            Write(path, clock.Now, found, confirmed);
            var original = File.ReadAllText(path);
            using var http = NoRequests();
            using (var client = Client(http, clock, own, path))
            {
                var result = await client.ImportEnhancedBatchAsync([new("tt1", "movie", "42")]);
                Assert.Equal(1, result.Imported);
                var lookup = await client.LookupAsync("tt1");
                Assert.Equal(found, lookup.IsAvailable);
                var title = Assert.Single(client.GetCachedTitles());
                Assert.Equal(JellyfinEnhancedCache.Source, title.Source);
                Assert.Equal(clock.Now, title.StoredAt);
                Assert.Equal(clock.Now.AddDays(days), title.NextRefreshAt);
                clock.Now = title.NextRefreshAt!.Value.AddTicks(-1);
                Assert.False(client.IsRefreshDue("tt1"));
                await client.LookupAsync("tt1");
            }
            using var restored = Client(http, clock, own, path);
            Assert.False(restored.IsRefreshDue("tt1"));
            clock.Now += TimeSpan.FromTicks(1);
            Assert.True(restored.IsRefreshDue("tt1"));
            Assert.Equal(original, File.ReadAllText(path));
        }
        finally { Clean(path, own); }
    }

    [Fact]
    public async Task UnconfirmedFailureSuppressesForOneHourAndNeverReplacesPriorGoodData()
    {
        var path = Temp(); var own = Temp(); var clock = new Clock();
        try
        {
            Write(path, clock.Now, true, true);
            using var http = NoRequests();
            using var client = Client(http, clock, own, path);
            await client.ImportEnhancedBatchAsync([new("tt1", "movie", "42")]);
            var successAt = clock.Now;
            clock.Now += TimeSpan.FromDays(31);
            Write(path, clock.Now, false, false);
            await client.ImportEnhancedBatchAsync([new("tt1", "movie", "42"), new("tt2", "movie", "42")]);
            Assert.True((await client.LookupAsync("tt1")).IsAvailable);
            Assert.False((await client.LookupAsync("tt2")).IsAvailable);
            Assert.Equal(successAt, client.GetCachedTitles().Single(title => title.ImdbId == "tt1").StoredAt);
            clock.Now += TimeSpan.FromHours(1) - TimeSpan.FromTicks(1);
            Assert.False(client.IsRefreshDue("tt1"));
            Assert.False(client.IsRefreshDue("tt2"));
            clock.Now += TimeSpan.FromTicks(1);
            Assert.True(client.IsRefreshDue("tt1"));
            Assert.True(client.IsRefreshDue("tt2"));
        }
        finally { Clean(path, own); }
    }

    [Theory]
    [InlineData("{\"SchemaVersion\":2,\"Items\":{}}")]
    [InlineData("{\"SchemaVersion\":1}")]
    [InlineData("{\"schemaVersion\":1,\"items\":{}}")]
    [InlineData("not-json")]
    public void UnsupportedOrMalformedSnapshotsAreUnavailable(string json)
    {
        var path = Temp();
        try
        {
            File.WriteAllText(path, json);
            var adapter = new JellyfinEnhancedCache(path);
            Assert.True(adapter.GetStatus().Detected);
            Assert.False(adapter.GetStatus().Available);
            Assert.Null(adapter.ReadSnapshot());
            Assert.Equal(json, File.ReadAllText(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ExactTypedTmdbKeysAndValidFutureSafeEntriesOnly()
    {
        var path = Temp(); var own = Temp(); var clock = new Clock();
        try
        {
            Write(path, clock.Now, true, true);
            using var http = NoRequests();
            using var client = Client(http, clock, own, path);
            var result = await client.ImportEnhancedBatchAsync([new("tt1", "tv", "42"), new("tt2", "episode", "42"), new("tt3", "movie", "43")]);
            Assert.Equal(0, result.Imported);
            Assert.Empty(client.GetCachedTitles());
            Write(path, clock.Now.AddHours(1), true, true);
            Assert.Equal(0, (await client.ImportEnhancedBatchAsync([new("tt1", "movie", "42")])).Imported);
            Write(path, clock.Now, true, true, malformedVotes: true);
            Assert.Equal(0, (await client.ImportEnhancedBatchAsync([new("tt1", "movie", "42")])).Imported);
        }
        finally { Clean(path, own); }
    }

    [Fact]
    public async Task LegacyOwnCacheDefaultsToDirectPositiveAndEnhancedCataloguePersistsWithoutInventedIds()
    {
        var path = Temp(); var own = Temp(); var clock = new Clock();
        try
        {
            File.WriteAllText(own, JsonSerializer.Serialize(new { ttOld = new { StoredAt = clock.Now, Topics = new[] { new TopicStat(153, 2, 1) } } }));
            Write(path, clock.Now, true, true);
            using var http = NoRequests();
            using (var client = Client(http, clock, own, path))
            {
                var old = Assert.Single(client.GetCachedTitles());
                Assert.Equal("DoesTheDogDie", old.Source);
                Assert.True(old.Found && old.Confirmed);
                await client.ImportEnhancedBatchAsync([]);
                Assert.Equal(JellyfinEnhancedCache.Source, client.GetTopicCatalogueStatus().Source);
                Assert.Equal(clock.Now.AddDays(30), client.GetTopicCatalogueStatus().NextRefreshAt);
                await client.RefreshTopicsAsync();
            }
            using var restored = Client(http, clock, own, path);
            var topic = Assert.Single(await restored.SearchTopicsAsync("dog"));
            Assert.Null(topic.CategoryId);
            Assert.Equal("Animals", topic.Category);
            Assert.Equal(JellyfinEnhancedCache.Source, restored.GetTopicCatalogueStatus().Source);
        }
        finally { Clean(path, own); }
    }

    [Fact]
    public async Task ExplicitForceBypassesImportedNegativeAndFreshCache()
    {
        var path = Temp(); var own = Temp(); var clock = new Clock();
        try
        {
            Write(path, clock.Now, false, true);
            var calls = 0;
            using var http = new HttpClient(new ReplyHandler(request =>
            {
                calls++;
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(request.RequestUri!.AbsolutePath == "/dddsearch"
                    ? "{\"items\":[{\"id\":42}]}" : "{\"topicItemStats\":[{\"topicId\":153,\"yesSum\":1,\"noSum\":2}]}") };
            }));
            using var client = Client(http, clock, own, path);
            await client.ImportEnhancedBatchAsync([new("tt1", "movie", "42")]);
            Assert.False((await client.LookupAsync("tt1")).IsAvailable);
            Assert.Equal(0, calls);
            client.Configure("test-key", 60000000, TimeSpan.FromDays(30));
            Assert.True((await client.LookupAsync("tt1", refresh: true)).IsAvailable);
            Assert.Equal(2, calls);
            Assert.Equal("DoesTheDogDie", Assert.Single(client.GetCachedTitles()).Source);
            Assert.True((await client.LookupAsync("tt1", refresh: true)).IsAvailable);
            Assert.Equal(4, calls);
        }
        finally { Clean(path, own); }
    }

    private sealed class ReplyHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(respond(request));
    }

    [Fact]
    public async Task ColdCatalogueFailureRetriesAfterOneHourAndReportsDueAccuratelyAcrossRestart()
    {
        var own = Temp(); var clock = new Clock(); var calls = 0;
        try
        {
            using var http = new HttpClient(new ReplyHandler(_ => { calls++; return new(HttpStatusCode.ServiceUnavailable); }));
            using (var client = new DtddClient(http, "test-key", 60000000, cachePath: own, timeProvider: clock))
            {
                var failed = await client.RefreshTopicsAsync();
                Assert.False(failed.Available);
                Assert.False(failed.IsStale);
                Assert.Null(failed.UpdatedAt);
                Assert.Equal(clock.Now.AddHours(1), failed.NextRefreshAt);
                clock.Now += TimeSpan.FromHours(1) - TimeSpan.FromTicks(1);
                await client.RefreshTopicsAsync();
                Assert.Equal(1, calls);
            }
            using var restored = new DtddClient(http, "test-key", 60000000, cachePath: own, timeProvider: clock);
            Assert.False(restored.GetTopicCatalogueStatus().IsStale);
            Assert.NotNull(restored.GetTopicCatalogueStatus().Error);
            clock.Now += TimeSpan.FromTicks(1);
            Assert.True(restored.GetTopicCatalogueStatus().IsStale);
            Assert.Null(restored.GetTopicCatalogueStatus().UpdatedAt);
            var retried = await restored.RefreshTopicsAsync();
            Assert.Equal(2, calls);
            Assert.False(retried.Available);
            Assert.False(retried.IsStale);
            Assert.Equal(clock.Now.AddHours(1), retried.NextRefreshAt);
            await restored.RefreshTopicsAsync();
            Assert.Equal(2, calls);
        }
        finally { Clean(Temp(), own); }
    }

    private static void Write(string path, DateTimeOffset at, bool found, bool confirmed, bool malformedVotes = false)
    {
        var topics = found ? new object[] { new { Id = 153, Name = "a dog dies", Yes = malformedVotes ? -1 : 7, No = 2 } } : [];
        File.WriteAllText(path, JsonSerializer.Serialize(new
        {
            SchemaVersion = 1,
            Items = new Dictionary<string, object> { ["movie-42"] = new { Found = found, Confirmed = confirmed, ItemId = 123, Name = "Example", Topics = topics, FetchedAtUnixMs = at.ToUnixTimeMilliseconds() } },
            Catalog = new { Topics = new[] { new { Id = 153, Name = "a dog dies", Category = "Animals", Group = "Content" } }, FetchedAtUnixMs = at.ToUnixTimeMilliseconds() }
        }));
    }
    private static DtddClient Client(HttpClient http, TimeProvider clock, string own, string enhanced)
    {
        var client = new DtddClient(http, "", 60000000, cachePath: own, timeProvider: clock);
        client.ConfigureEnhancedCache(new(enhanced));
        return client;
    }
    private static string Temp() => Path.Combine(Path.GetTempPath(), "tg-enhanced-" + Guid.NewGuid() + ".json");
    private static void Clean(string path, string own) { File.Delete(path); File.Delete(own); File.Delete(own + ".catalogue.json"); }
    private static HttpClient NoRequests() => new(new NeverHandler());
    private sealed class NeverHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => throw new Xunit.Sdk.XunitException("Unexpected external request");
    }
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
