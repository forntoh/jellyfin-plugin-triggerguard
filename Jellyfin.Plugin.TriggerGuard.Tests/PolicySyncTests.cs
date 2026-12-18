using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using Xunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MediaBrowser.Controller.Events;
using Jellyfin.Data.Events.Users;

namespace Jellyfin.Plugin.TriggerGuard.Tests;

public sealed class PolicySyncTests
{
    [Fact]
    public void RegistratorRegistersExactlyOneUserConsumerAndHostedWorker()
    {
        var services = new ServiceCollection();
        new PluginServiceRegistrator().RegisterServices(services, null!);
        Assert.Single(services, service => service.ServiceType == typeof(IEventConsumer<UserCreatedEventArgs>));
        Assert.Single(services, service => service.ServiceType == typeof(IHostedService));
        Assert.Single(services, service => service.ServiceType == typeof(DtddProvider));
    }

    [Fact]
    public void ScheduledTasksExposeStableNamesAndSafeDefaults()
    {
        var sync = new SyncMetadataTask(null!);
        var apply = new ApplyPoliciesTask(null!);
        Assert.Equal("Sync DoesTheDogDie Metadata", sync.Name);
        Assert.Equal("Apply TriggerGuard Rules & Policies", apply.Name);
        Assert.Equal("TriggerGuardSyncMetadata", sync.Key);
        var trigger = Assert.Single(sync.GetDefaultTriggers());
        Assert.Equal(MediaBrowser.Model.Tasks.TaskTriggerInfoType.WeeklyTrigger, trigger.Type);
        Assert.Equal(DayOfWeek.Sunday, trigger.DayOfWeek);
        Assert.Equal(TimeSpan.FromHours(3).Ticks, trigger.TimeOfDayTicks);
        Assert.Null(trigger.IntervalTicks);
        Assert.Empty(apply.GetDefaultTriggers());
    }

    [Fact]
    public void ReconcileRemovesDeletedRuleTagsAndPreservesManualTagsIncludingDuplicates()
    {
        var oldTag = ManagedTags.ForRule(Guid.NewGuid());
        var nextTag = ManagedTags.ForRule(Guid.NewGuid());
        var existing = new[] { "manual", "manual", "triggerguard:rule:not-a-guid", "other:tag", oldTag };
        var result = ManagedTags.Reconcile(existing, [nextTag]);
        Assert.Equal(new[] { "manual", "manual", "triggerguard:rule:not-a-guid", "other:tag", nextTag }, result);
        Assert.Equal(result, ManagedTags.Reconcile(result, [nextTag]));
        Assert.Equal(existing.Take(4), ManagedTags.Reconcile(existing, []));
    }

    [Fact]
    public void EpisodeAndSeriesRulesApplyToTheirOwnScopeAndMovies()
    {
        var series = new Series { Id = Guid.NewGuid() };
        var yes = new Episode { Id = Guid.NewGuid(), SeriesId = series.Id };
        var no = new Episode { Id = Guid.NewGuid(), SeriesId = series.Id };
        var movie = new Movie { Id = Guid.NewGuid() };
        BaseItem[] items = [series, yes, no, movie];
        var episodeRule = new TriggerRule { MediaScope = MediaScope.Episode };
        var seriesRule = new TriggerRule { MediaScope = MediaScope.Series };
        var disabled = new TriggerRule { Enabled = false };
        var result = PolicyPlanner.Plan(items, [episodeRule, seriesRule, disabled], (item, _) => item == yes || item == movie);
        Assert.Equal([ManagedTags.ForRule(seriesRule.Id)], result[series.Id]);
        Assert.Equal([ManagedTags.ForRule(episodeRule.Id)], result[yes.Id]);
        Assert.Empty(result[no.Id]);
        Assert.Equal(2, result[movie.Id].Count);
        Assert.DoesNotContain(result.Values, tags => tags.Contains(ManagedTags.ForRule(disabled.Id)));
    }

    [Fact]
    public void SeriesWithoutMatchingEpisodesDoesNotReceiveRuleTag()
    {
        var series = new Series { Id = Guid.NewGuid() };
        var episode = new Episode { Id = Guid.NewGuid(), SeriesId = series.Id };
        var rule = new TriggerRule { MediaScope = MediaScope.Series };
        Assert.Empty(PolicyPlanner.Plan([series, episode], [rule], (item, _) => item == series)[series.Id]);
        Assert.Empty(PolicyPlanner.Plan([series], [rule], (_, _) => true)[series.Id]);
    }

    [Fact]
    public void NewUserTargetingPersistsInExplicitUserIdsAndIsIdempotent()
    {
        var user = Guid.NewGuid();
        var target = new TriggerRule { ApplyToNewUsersByDefault = true };
        var other = new TriggerRule();
        var config = new PluginConfiguration { Rules = [target, other] };
        Assert.True(PolicyPlanner.CaptureNewUser(config, user));
        Assert.False(PolicyPlanner.CaptureNewUser(config, user));
        Assert.Equal([user], target.TargetUserIds);
        Assert.Empty(other.TargetUserIds);
        Assert.True(RuleEvaluator.IsUserTargeted(target, user, "Later login", false));
        target.ApplyToNewUsersByDefault = false;
        Assert.True(RuleEvaluator.IsUserTargeted(target, user, "Later login", false));
    }
}
