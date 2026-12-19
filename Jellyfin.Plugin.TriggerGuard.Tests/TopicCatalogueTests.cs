using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Jellyfin.Plugin.TriggerGuard.Tests;

public sealed class TopicCatalogueTests
{
    private const string Topics = """[{"id":9,"name":"needles","topicCategoryId":20,"keywords":"injection"},{"id":153,"name":"a dog dies","topicCategoryId":10},{"id":154,"name":"cats die","topicCategoryId":10}]""";
    private const string Categories = """[{"id":10,"name":"Animal Injury or Death","topicSuperCategoryId":3},{"id":20,"name":"Medical","topicSuperCategoryId":2}]""";
    private const string Supers = """[{"id":3,"name":"Disturbing Content"},{"id":2,"name":"Emotional Spoilers"}]""";

    [Fact]
    public async Task CompleteCatalogueUsesOfficialHierarchyOrderAndSearchIsAlwaysLocal()
    {
        var calls = new List<string>();
        using var http = Http(request => { calls.Add(request.RequestUri!.AbsolutePath); return Response(request); });
        using var client = Client(http);
        Assert.Empty(await client.SearchTopicsAsync("dog"));
        Assert.Empty(calls);
        var status = await client.RefreshTopicsAsync();
        Assert.True(status.Available);
        Assert.Equal(3, status.Count);
        Assert.Equal(new[] { "/api/v3/topics", "/api/v3/topiccategories", "/api/v3/topicsupercategories" }, calls);
        var all = await client.SearchTopicsAsync("");
        Assert.Equal(new[] { 153, 154, 9 }, all.Select(topic => topic.Id));
        Assert.Equal("Animal Injury or Death", all[0].Category);
        Assert.Equal("Disturbing Content", all[0].SuperCategory);
        Assert.Equal(9, Assert.Single(await client.SearchTopicsAsync("injection")).Id);
        Assert.Equal(153, Assert.Single(await client.SearchTopicsAsync("DOG")).Id);
        await client.RefreshTopicsAsync(); // Fresh TTL avoids another request.
        Assert.Equal(3, calls.Count);
        client.Configure("key", 60000000, TimeSpan.Zero);
        Assert.True(client.GetTopicCatalogueStatus().IsStale);
        await client.SearchTopicsAsync("cat");
        Assert.Equal(3, calls.Count); // Even stale searches never fetch.
    }

    [Fact]
    public async Task CatalogueSurvivesRestartAndFailedRefreshDoesNotReplaceGoodDiskSnapshot()
    {
        var file = TempFile();
        try
        {
            using (var http = Http(Response))
            using (var client = Client(http, file))
                Assert.True((await client.RefreshTopicsAsync()).Available);
            var disk = await File.ReadAllTextAsync(file + ".catalogue.json");
            var calls = 0;
            using var offline = Http(_ => { calls++; return new(HttpStatusCode.ServiceUnavailable); });
            using var restored = Client(offline, file, TimeSpan.Zero);
            Assert.True(restored.GetTopicCatalogueStatus().IsStale);
            Assert.Equal(3, (await restored.SearchTopicsAsync("")).Count);
            Assert.Equal(0, calls);
            var result = await restored.RefreshTopicsAsync();
            Assert.True(result.Available);
            Assert.True(result.IsStale);
            Assert.NotNull(result.Error);
            using var before = JsonDocument.Parse(disk);
            using var after = JsonDocument.Parse(await File.ReadAllTextAsync(file + ".catalogue.json"));
            Assert.Equal(before.RootElement.GetProperty("StoredAt").GetString(), after.RootElement.GetProperty("StoredAt").GetString());
            Assert.True(JsonElement.DeepEquals(before.RootElement.GetProperty("Topics"), after.RootElement.GetProperty("Topics")));
        }
        finally { Clean(file); }
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[{\"id\":1,\"name\":\"unknown category\",\"topicCategoryId\":999}]")]
    [InlineData("[{\"id\":1,\"name\":\"one\",\"topicCategoryId\":10},{\"id\":1,\"name\":\"duplicate\",\"topicCategoryId\":10}]")]
    public async Task InvalidRefreshPreservesLastCompleteCatalogue(string invalidTopics)
    {
        var broken = false;
        using var http = Http(request => broken && request.RequestUri!.AbsolutePath.EndsWith("/topics") ? Json(invalidTopics) : Response(request));
        using var client = Client(http);
        await client.RefreshTopicsAsync();
        var original = await client.SearchTopicsAsync("");
        broken = true;
        Assert.True((await client.RefreshTopicsAsync(true)).Available);
        Assert.Equal(original, await client.SearchTopicsAsync(""));
        Assert.NotNull(client.GetTopicCatalogueStatus().Error);
    }

    [Fact]
    public async Task MediaClearPreservesCatalogueAndExplicitTopicClearIsDurable()
    {
        var file = TempFile();
        try
        {
            using var http = Http(Response);
            using (var client = Client(http, file))
            {
                await client.RefreshTopicsAsync();
                await client.ClearCacheAsync();
                Assert.Equal(3, (await client.SearchTopicsAsync("")).Count);
                await client.ClearTopicsAsync();
                Assert.False(client.GetTopicCatalogueStatus().Available);
                Assert.Empty(await client.SearchTopicsAsync(""));
            }
            using var restored = Client(http, file);
            Assert.False(restored.GetTopicCatalogueStatus().Available);
        }
        finally { Clean(file); }
    }

    [Fact]
    public async Task CorruptCatalogueAndCancelledRefreshDoNotLoseGoodSnapshot()
    {
        var file = TempFile();
        try
        {
            await File.WriteAllTextAsync(file + ".catalogue.json", "bad-json");
            using var http = Http(Response);
            using var client = Client(http, file);
            Assert.False(client.GetTopicCatalogueStatus().Available);
            await client.RefreshTopicsAsync();
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.RefreshTopicsAsync(true, cancellation.Token));
            Assert.Equal(3, (await client.SearchTopicsAsync("")).Count);
        }
        finally { Clean(file); }
    }

    private static string TempFile() => Path.Combine(Path.GetTempPath(), "triggerguard-topics-" + Guid.NewGuid() + ".json");
    private static void Clean(string file) { File.Delete(file); File.Delete(file + ".catalogue.json"); }
    private static DtddClient Client(HttpClient http, string? path = null, TimeSpan? ttl = null) => new(http, "key", 60000000, ttl, path);
    private static HttpResponseMessage Response(HttpRequestMessage request) => Json(request.RequestUri!.AbsolutePath switch
    {
        "/api/v3/topics" => Topics,
        "/api/v3/topiccategories" => Categories,
        "/api/v3/topicsupercategories" => Supers,
        _ => throw new InvalidOperationException("Unexpected request")
    });
    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    private static HttpClient Http(Func<HttpRequestMessage, HttpResponseMessage> response) => new(new Handler(response));
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(response(request));
    }
}
