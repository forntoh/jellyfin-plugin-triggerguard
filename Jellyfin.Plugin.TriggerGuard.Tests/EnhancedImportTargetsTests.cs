using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using Xunit;

namespace Jellyfin.Plugin.TriggerGuard.Tests;

public sealed class EnhancedImportTargetsTests
{
    [Fact]
    public void DirectLookupsDoNotFetchUnusedWholeSeriesStatsAndDeduplicateTitles()
    {
        var episode = new Episode { ProviderIds = new() { ["Imdb"] = "tt3" } };
        Assert.Equal(new[] { "tt1", "tt3" }, EnhancedImportTargets.DirectLookupIds([Movie("tt1", "1"), Movie("TT1", "1"), Series("tt2", "2"), episode]));
    }

    [Fact]
    public void UsesExactMovieAndSeriesProviderIdsAndSkipsFreshItemsAndEpisodes()
    {
        BaseItem[] items = [Movie("tt1", "1"), Movie("tt2", "2"), Series("tt3", "3"),
            new Episode { ProviderIds = new() { ["Imdb"] = "tt4", ["Tmdb"] = "4" } }];
        var targets = EnhancedImportTargets.Create(items, id => id != "tt2");
        Assert.Equal(2, targets.Count);
        Assert.Contains(new EnhancedImportTarget("tt1", "movie", "1"), targets);
        Assert.Contains(new EnhancedImportTarget("tt3", "tv", "3"), targets);
        Assert.DoesNotContain(targets, target => target.ImdbId == "tt4");
    }

    [Fact]
    public void RejectsMissingOrInvalidIdentityAndAmbiguousEpisodeImdbCollision()
    {
        BaseItem[] items = [Movie("tt1", "abc"), Movie("tt2", "-2"), Movie("tt3", "0"), Movie("", "1"),
            Movie("tt4", "4"), new Episode { ProviderIds = new() { ["Imdb"] = "tt4" } }, new Movie()];
        Assert.Empty(EnhancedImportTargets.Create(items, _ => true));
    }

    [Fact]
    public void IntegrationIsOptOutAndPreservedWithOrdinaryConfigurationUpdates()
    {
        Assert.True(new PluginConfiguration().UseEnhancedCache);
        var incoming = new PluginConfiguration { UseEnhancedCache = false };
        Plugin.PreserveServerState(new PluginConfiguration(), incoming);
        Assert.False(incoming.UseEnhancedCache);
    }

    private static Movie Movie(string imdb, string tmdb) => new() { ProviderIds = new() { ["Imdb"] = imdb, ["Tmdb"] = tmdb } };
    private static Series Series(string imdb, string tmdb) => new() { ProviderIds = new() { ["Imdb"] = imdb, ["Tmdb"] = tmdb } };
}
