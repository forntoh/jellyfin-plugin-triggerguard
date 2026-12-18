using System.Net;
using System.Text;
using Xunit;

namespace Jellyfin.Plugin.TriggerGuard.Tests;

public sealed class DtddClientTests
{
    [Fact]
    public async Task LooksUpMatchingImdbAndCachesVotesWithAuthentication()
    {
        var paths = new List<string>();
        using var http = CreateHttp(request =>
        {
            Assert.Equal("test-key", request.Headers.GetValues("X-API-KEY").Single());
            paths.Add(request.RequestUri!.PathAndQuery);
            return Json(paths.Count == 1
                ? "{\"items\":[{\"id\":99,\"imdbId\":\"ttOther\"},{\"id\":42,\"imdbId\":\"tt123\"}]}"
                : "{\"topicItemStats\":[{\"topicId\":153,\"yesSum\":\"7\",\"noSum\":2}]}");
        });
        using var client = FastClient(http);
        var first = await client.LookupAsync("tt123");
        var second = await client.LookupAsync("tt123");
        Assert.True(first.IsAvailable);
        Assert.False(second.IsStale);
        Assert.Equal(new TopicStat(153, 7, 2), Assert.Single(second.Topics));
        Assert.Equal(new[] { "/dddsearch?imdb=tt123", "/media/42" }, paths);
    }

    [Fact]
    public async Task PersistsAndReadsExpiredDataOfflineAndClearsIt()
    {
        var file = Path.Combine(Path.GetTempPath(), "triggerguard-" + Guid.NewGuid() + ".json");
        try
        {
            using (var online = CreateHttp(request => Json(request.RequestUri!.AbsolutePath == "/dddsearch"
                ? "{\"items\":[{\"id\":42}]}" : "{\"topicItemStats\":[{\"topicId\":1,\"yesSum\":3,\"noSum\":0}]}")))
            using (var client = FastClient(online, file))
                Assert.True((await client.LookupAsync("tt123")).IsAvailable);
            Assert.DoesNotContain("test-key", await File.ReadAllTextAsync(file));
            using var offline = CreateHttp(_ => throw new HttpRequestException("secret response details"));
            using var cached = FastClient(offline, file, TimeSpan.Zero);
            Assert.True(cached.TryGetCached("tt123", out var disk));
            Assert.True(disk.IsStale);
            var fallback = await cached.LookupAsync("tt123", refresh: true);
            Assert.True(fallback.IsAvailable);
            Assert.True(fallback.IsStale);
            Assert.DoesNotContain("secret", fallback.Error!);
            await cached.ClearCacheAsync();
            Assert.False(cached.TryGetCached("tt123", out _));
            using var reloaded = FastClient(offline, file);
            Assert.False(reloaded.TryGetCached("tt123", out _));
        }
        finally { File.Delete(file); }
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"items\":[]}")]
    [InlineData("invalid json")]
    public async Task FailedLookupIsUnavailableRatherThanSafe(string response)
    {
        using var http = CreateHttp(_ => Json(response));
        using var client = FastClient(http);
        var result = await client.LookupAsync("tt123");
        Assert.False(result.IsAvailable);
        Assert.Empty(result.Topics);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public async Task ManualRefreshReplacesFreshCache()
    {
        var calls = 0;
        using var http = CreateHttp(request =>
        {
            calls++;
            return Json(request.RequestUri!.AbsolutePath == "/dddsearch"
                ? "{\"items\":[{\"id\":42}]}" : "{\"topicItemStats\":[]}");
        });
        using var client = FastClient(http);
        await client.LookupAsync("tt123");
        await client.LookupAsync("tt123", refresh: true);
        Assert.Equal(4, calls);
    }

    [Fact]
    public async Task CancellationIsPropagated()
    {
        using var http = CreateHttp(_ => throw new HttpRequestException());
        using var client = FastClient(http);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.LookupAsync("tt123", cancellationToken: cancellation.Token));
    }

    [Fact]
    public async Task CorruptCacheDoesNotPreventLookup()
    {
        var file = Path.Combine(Path.GetTempPath(), "triggerguard-" + Guid.NewGuid() + ".json");
        try
        {
            await File.WriteAllTextAsync(file, "bad json");
            using var http = CreateHttp(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
            using var client = FastClient(http, file);
            Assert.False((await client.LookupAsync("tt123")).IsAvailable);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task DefaultLimiterAlsoGatesMediaRequest()
    {
        using var cancellation = new CancellationTokenSource();
        var calls = 0;
        using var http = CreateHttp(_ =>
        {
            calls++;
            cancellation.CancelAfter(TimeSpan.FromMilliseconds(50));
            return Json("{\"items\":[{\"id\":42}]}");
        });
        using var client = new DtddClient(http, "test-key");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.LookupAsync("tt123", cancellationToken: cancellation.Token));
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData("[{\"topicId\":1,\"yesSum\":1,\"noSum\":0},{\"topicId\":1,\"yesSum\":2,\"noSum\":0}]")]
    [InlineData("[{\"topicId\":1,\"yesSum\":-1,\"noSum\":0}]")]
    [InlineData("[{\"topicId\":1}]")]
    public async Task RejectsMalformedStatistics(string stats)
    {
        using var http = CreateHttp(request => Json(request.RequestUri!.AbsolutePath == "/dddsearch"
            ? "{\"items\":[{\"id\":42}]}" : "{\"topicItemStats\":" + stats + "}"));
        using var client = FastClient(http);
        Assert.False((await client.LookupAsync("tt123")).IsAvailable);
    }

    private static DtddClient FastClient(HttpClient http, string? file = null, TimeSpan? ttl = null) =>
        new(http, "test-key", 60000000, ttl, file);
    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
        { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    private static HttpClient CreateHttp(Func<HttpRequestMessage, HttpResponseMessage> respond) =>
        new(new StubHandler(respond)) { BaseAddress = new Uri("https://example.invalid/") };
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
