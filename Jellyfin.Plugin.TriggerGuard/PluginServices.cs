using System.Threading.Channels;
using Jellyfin.Data.Events.Users;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Events;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.TriggerGuard;

public sealed class PluginServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection services, IServerApplicationHost applicationHost)
    {
        services.AddSingleton<DtddProvider>();
        services.AddSingleton<PolicySyncService>();
        services.AddSingleton<TriggerGuardWorker>();
        services.AddSingleton<IHostedService>(service => service.GetRequiredService<TriggerGuardWorker>());
        services.AddSingleton<IEventConsumer<UserCreatedEventArgs>, UserCreatedConsumer>();
    }
}

/// <summary>Event handlers enqueue work and immediately return; failures stay inside the worker.</summary>
public sealed class TriggerGuardWorker(ILibraryManager library, PolicySyncService sync, ILogger<TriggerGuardWorker> logger) : BackgroundService
{
    private readonly Channel<Guid> _users = Channel.CreateUnbounded<Guid>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Channel<Guid> _items = Channel.CreateUnbounded<Guid>(new UnboundedChannelOptions { SingleReader = true });

    public void EnqueueUser(Guid userId) => _users.Writer.TryWrite(userId);
    private void ItemAdded(object? sender, ItemChangeEventArgs args)
    {
        if (args.Item is Movie or Episode or Series)
            _items.Writer.TryWrite(args.Item.Id);
    }

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        library.ItemAdded += ItemAdded;
        return base.StartAsync(cancellationToken);
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
        => Task.WhenAll(ProcessUsersAsync(stoppingToken), ProcessItemsAsync(stoppingToken));

    private async Task ProcessUsersAsync(CancellationToken cancellationToken)
    {
        await foreach (var userId in _users.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            try
            {
                await sync.RegisterNewUserAsync(userId, cancellationToken).ConfigureAwait(false);
                await sync.ApplyAsync(new Progress<double>(), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "TriggerGuard new-user synchronization failed."); }
        }
    }

    private async Task ProcessItemsAsync(CancellationToken cancellationToken)
    {
        while (await _items.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var itemIds = new HashSet<Guid>();
            while (_items.Reader.TryRead(out var itemId)) itemIds.Add(itemId);
            try
            {
                await sync.SyncAddedItemsAsync(itemIds, cancellationToken).ConfigureAwait(false);
                await sync.ApplyAsync(new Progress<double>(), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "TriggerGuard metadata synchronization failed."); }
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        library.ItemAdded -= ItemAdded;
        _users.Writer.TryComplete();
        _items.Writer.TryComplete();
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
    }
}

public sealed class UserCreatedConsumer(TriggerGuardWorker worker) : IEventConsumer<UserCreatedEventArgs>
{
    public Task OnEvent(UserCreatedEventArgs eventArgs)
    {
        worker.EnqueueUser(eventArgs.Argument.Id);
        return Task.CompletedTask;
    }
}

public sealed class SyncMetadataTask(PolicySyncService sync) : IScheduledTask
{
    public string Name => "Sync DoesTheDogDie Metadata";
    public string Key => "TriggerGuardSyncMetadata";
    public string Description => "Check retained metadata weekly, reusing eligible Enhanced data and refreshing only entries due under the shared cache policy.";
    public string Category => "Trigger Guard";
    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken) => sync.SyncMetadataAsync(progress, cancellationToken);
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() => [new() { Type = TaskTriggerInfoType.WeeklyTrigger, DayOfWeek = DayOfWeek.Sunday, TimeOfDayTicks = TimeSpan.FromHours(3).Ticks }];
}

public sealed class ApplyPoliciesTask(PolicySyncService sync) : IScheduledTask
{
    public string Name => "Apply TriggerGuard Rules & Policies";
    public string Key => "TriggerGuardApplyPolicies";
    public string Description => "Reconcile TriggerGuard tags and user policies from cached metadata without network requests.";
    public string Category => "Trigger Guard";
    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken) => sync.ApplyAsync(progress, cancellationToken);
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() => [];
}
