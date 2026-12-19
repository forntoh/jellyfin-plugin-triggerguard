using System.Text.Json;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Model.Entities;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Jellyfin.Plugin.TriggerGuard.Tests;

public sealed class CacheInspectionTests
{
    [Theory]
    [InlineData(-1, 25, "all")]
    [InlineData(0, 0, "all")]
    [InlineData(0, 101, "all")]
    [InlineData(0, 25, "unknown")]
    public void InspectorRejectsInvalidPaginationAndStatusBeforeAccessingServices(int startIndex, int limit, string status)
    {
        var controller = new TriggerGuardController(null!, null!, null!);
        Assert.IsType<BadRequestObjectResult>(controller.CachedItems(null, startIndex, limit, status).Result);
    }

    [Fact]
    public void ListIncludesUntaggedAndUnmatchedKeysWithSearchPaginationAndFreshness()
    {
        var timestamp = DateTimeOffset.UtcNow;
        var episode = new Episode { Id = Guid.NewGuid(), Name = "Alpha", SeriesName = "Show", ParentIndexNumber = 2, IndexNumber = 4,
            ProviderIds = new() { ["Imdb"] = "tt1" } };
        CachedTitleSnapshot[] entries = [new("tt1", timestamp, false, [new(1, 2, 1)]), new("tt2", timestamp.AddDays(-3), true, [])];
        var page = CacheInspection.List(entries, [episode], null, 0, 1, "all");
        Assert.Equal(2, page.TotalRecordCount);
        var row = Assert.Single(page.Items);
        Assert.Equal("Alpha", row.Name);
        Assert.Equal("Show · Season 2 · Episode 4", row.Context);
        Assert.Equal(episode.Id, row.LibraryItemId);
        Assert.Equal(timestamp, row.StoredAt);
        Assert.Equal("Episode", row.Type);
        Assert.Equal(1, row.TopicCount);
        row = Assert.Single(CacheInspection.List(entries, [episode], "TT2", 0, 25, "stale").Items);
        Assert.Equal("tt2", row.Name);
        Assert.Null(row.LibraryItemId);
        Assert.Null(row.Type);
        Assert.True(row.IsStale);
        Assert.Equal(1, CacheInspection.List(entries, [episode], null, 0, 25, "fresh").TotalRecordCount);
        Assert.Single(CacheInspection.List(entries, [episode], "Show", 0, 25, "all").Items);
        Assert.Empty(CacheInspection.List(entries, [episode], null, 2, 25, "all").Items);
    }

    [Fact]
    public void DetailsResolveCachedNamesAndCalculateSafePercentagesWithoutInventingZeroVoteAnswers()
    {
        var snapshot = new CachedTitleSnapshot("tt1", DateTimeOffset.UtcNow, true,
            [new(1, 2, 1), new(2, 0, 0), new(3, int.MaxValue, int.MaxValue)]);
        var details = CacheInspection.Details(snapshot, [], [new DtddTopic(1, "a dog dies")]);
        Assert.Equal("a dog dies", details.Topics[0].Name);
        Assert.Equal(66.6666667, details.Topics[0].YesPercentage!.Value, 5);
        Assert.Equal(3, details.Topics[0].TotalReports);
        Assert.Equal("Topic #2", details.Topics[1].Name);
        Assert.Null(details.Topics[1].YesPercentage);
        Assert.Equal(4294967294L, details.Topics[2].TotalReports);
        Assert.Equal(50d, details.Topics[2].YesPercentage);
        Assert.True(details.IsStale);
        Assert.Equal(3, details.TopicCount);
    }

    [Fact]
    public async Task ClientInspectionReadsPersistedSnapshotsWithoutHttpOrCredentialsAndReturnsIsolatedArrays()
    {
        var path = Path.Combine(Path.GetTempPath(), "triggerguard-inspect-" + Guid.NewGuid() + ".json");
        try
        {
            var timestamp = DateTimeOffset.UtcNow.AddDays(-31);
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new Dictionary<string, DtddClient.CacheEntry>
                { ["tt42"] = new(timestamp, [new TopicStat(153, 4, 1)]) }));
            using var http = new HttpClient(new NeverSend());
            using var client = new DtddClient(http, "", cachePath: path);
            var snapshot = Assert.Single(client.GetCachedTitles());
            Assert.Equal(timestamp, snapshot.StoredAt);
            Assert.True(snapshot.IsStale);
            Assert.Equal("tt42", snapshot.ImdbId);
            ((TopicStat[])snapshot.Topics)[0] = new(153, 0, 99);
            Assert.Equal(4, Assert.Single(client.GetCachedTitles()).Topics[0].YesSum);
            Assert.Empty(client.GetCachedTopics());
            var json = JsonSerializer.Serialize(CacheInspection.Details(Assert.Single(client.GetCachedTitles()), [], []));
            Assert.DoesNotContain("ApiKey", json);
            Assert.DoesNotContain("CachePath", json);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void LandscapeSelectionPrefersThumbThenBackdropAndEpisodeStillThenSeriesLandscape()
    {
        var movie = new Movie { Id = Guid.NewGuid() };
        var episode = new Episode { Id = Guid.NewGuid() };
        var series = new Series { Id = Guid.NewGuid() };
        Assert.Equal(ImageType.Thumb, TitleCardImages.Select(movie, hasImage: (_, type) => type is ImageType.Thumb or ImageType.Backdrop)?.Type);
        Assert.Equal(ImageType.Backdrop, TitleCardImages.Select(movie, hasImage: (_, type) => type == ImageType.Backdrop)?.Type);
        Assert.Null(TitleCardImages.Select(movie, hasImage: (_, type) => type == ImageType.Primary));
        Assert.Equal(episode.Id, TitleCardImages.Select(episode, series, (_, type) => type == ImageType.Primary)?.Item.Id);
        Assert.Equal(series.Id, TitleCardImages.Select(episode, series, (item, type) => item == series && type == ImageType.Thumb)?.Item.Id);
        Assert.Empty(ItemContext.For(new Movie { ProductionYear = 2024 }));
    }

    private sealed class NeverSend : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => throw new InvalidOperationException("Cache inspection must never send HTTP.");
    }
}
