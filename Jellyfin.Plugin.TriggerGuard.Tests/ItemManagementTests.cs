using System.Reflection;
using System.Xml.Linq;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using Microsoft.AspNetCore.Authorization;
using Xunit;

namespace Jellyfin.Plugin.TriggerGuard.Tests;

public sealed class ItemManagementTests
{
    [Fact]
    public void ItemRowsExposeJellyfinPosterMetadataWithoutRemotePosterUrls()
    {
        var item = new Movie { Id = Guid.NewGuid(), Name = "Poster", Tags = [ManagedTags.ForRule(Guid.NewGuid())] };
        var posterId = Guid.NewGuid();
        var result = ManagedItemListing.Create([item], [], new HashSet<Guid>(),
            new Dictionary<Guid, HashSet<string>>(), null, 0, 25, "all", _ => (posterId, "cache-tag"));
        var row = Assert.Single(result.Items);
        Assert.Equal(posterId, row.PosterItemId);
        Assert.Equal("cache-tag", row.PrimaryImageTag);
    }

    [Fact]
    public void ExclusionsSuppressExactItemAndEpisodeSeriesContribution()
    {
        var series = new Series { Id = Guid.NewGuid() };
        var episode = new Episode { Id = Guid.NewGuid(), SeriesId = series.Id };
        var movie = new Movie { Id = Guid.NewGuid() };
        var episodeRule = new TriggerRule { MediaScope = MediaScope.Episode };
        var seriesRule = new TriggerRule { MediaScope = MediaScope.Series };
        BaseItem[] items = [series, episode, movie];
        var plan = PolicyPlanner.Plan(items, [episodeRule, seriesRule], (_, _) => true, new HashSet<Guid> { episode.Id, movie.Id });
        Assert.All(plan.Values, tags => Assert.Empty(tags));
        plan = PolicyPlanner.Plan(items, [episodeRule, seriesRule], (_, _) => true, new HashSet<Guid> { series.Id });
        Assert.Empty(plan[series.Id]);
        Assert.Contains(ManagedTags.ForRule(episodeRule.Id), plan[episode.Id]);
        Assert.Equal(2, plan[movie.Id].Count);
    }

    [Fact]
    public void IgnoreAndRestorePlansPreserveManualTags()
    {
        var item = new Movie { Id = Guid.NewGuid(), Tags = ["manual", "manual"] };
        var rule = new TriggerRule();
        var matched = PolicyPlanner.Plan([item], [rule], (_, _) => true);
        var tags = ManagedTags.Reconcile(item.Tags, matched[item.Id]);
        Assert.Equal(3, tags.Length);
        var ignored = PolicyPlanner.Plan([item], [rule], (_, _) => true, new HashSet<Guid> { item.Id });
        Assert.Equal(item.Tags, ManagedTags.Reconcile(tags, ignored[item.Id]));
        Assert.Equal(tags, ManagedTags.Reconcile(item.Tags, matched[item.Id]));
    }

    [Fact]
    public void GenericConfigurationUpdatesPreserveServerOwnedExclusions()
    {
        var excluded = Guid.NewGuid();
        var current = new PluginConfiguration { ExcludedItemIds = [excluded] };
        var stale = new PluginConfiguration { ApiKey = "new-key", ExcludedItemIds = [Guid.NewGuid()] };
        Plugin.PreserveServerState(current, stale);
        Assert.Equal([excluded], stale.ExcludedItemIds);
        Assert.Equal("new-key", stale.ApiKey);
        stale.ExcludedItemIds.Clear();
        Assert.Equal([excluded], current.ExcludedItemIds);
    }

    [Fact]
    public void ListingUsesActualTaggedAndIgnoredItemsWithSearchAndPagination()
    {
        var rule = new TriggerRule { Name = "Violence" };
        var series = new Series { Id = Guid.NewGuid(), Name = "Alpha", Tags = [ManagedTags.ForRule(rule.Id)], ProductionYear = 2020 };
        var episode = new Episode { Id = Guid.NewGuid(), Name = "Beta", SeriesName = "Show", ParentIndexNumber = 2, IndexNumber = 3 };
        var untagged = new Movie { Id = Guid.NewGuid(), Name = "Unapplied hypothetical match" };
        BaseItem[] items = [series, episode, untagged];
        var planned = PolicyPlanner.Plan(items, [rule], (_, _) => true);
        var excluded = new HashSet<Guid> { episode.Id };
        var page = ManagedItemListing.Create(items, [rule], excluded, planned, null, 0, 1, "all");
        Assert.Equal(2, page.TotalRecordCount);
        Assert.Equal(series.Id, Assert.Single(page.Items).Id);
        page = ManagedItemListing.Create(items, [rule], excluded, planned, "Show", 0, 25, "ignored");
        var row = Assert.Single(page.Items);
        Assert.True(row.IsExcluded);
        Assert.False(row.IsTagged);
        Assert.Equal(["Violence"], row.RuleNames);
        Assert.Equal("Show · Season 2 · Episode 3", row.Context);
        Assert.Empty(ManagedItemListing.Create(items, [rule], excluded, planned, null, 2, 25, "all").Items);
    }

    [Fact]
    public void ItemManagementRequiresAdministratorAndEmbedsOfficialLogo()
    {
        Assert.Equal(Policies.RequiresElevation, typeof(TriggerGuardController).GetCustomAttribute<AuthorizeAttribute>()?.Policy);
        Assert.NotNull(typeof(TriggerGuardController).GetMethod(nameof(TriggerGuardController.Logo))?.GetCustomAttribute<AllowAnonymousAttribute>());
        using var logo = typeof(Plugin).Assembly.GetManifestResourceStream("Jellyfin.Plugin.TriggerGuard.Branding.doesthedogdie.svg");
        Assert.NotNull(logo);
        var svg = XDocument.Load(logo);
        Assert.Null(svg.DocumentType);
        var background = Assert.Single(svg.Descendants(), element => element.Name.LocalName == "rect");
        Assert.Equal("#ffffff", background.Attribute("fill")?.Value);
        Assert.Equal("-24 -24 560 560", svg.Root?.Attribute("viewBox")?.Value);
        Assert.Equal("560", background.Attribute("width")?.Value);
        Assert.Equal("560", background.Attribute("height")?.Value);
        Assert.All(svg.Descendants(), element =>
        {
            Assert.Contains(element.Name.LocalName, new[] { "svg", "g", "path", "metadata", "rect" });
            Assert.All(element.Attributes(), attribute =>
            {
                Assert.False(attribute.Name.LocalName.StartsWith("on", StringComparison.OrdinalIgnoreCase));
                Assert.DoesNotContain("href", attribute.Name.LocalName, StringComparison.OrdinalIgnoreCase);
            });
        });
    }
}
