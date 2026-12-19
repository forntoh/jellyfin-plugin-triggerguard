using MediaBrowser.Common.Configuration;

namespace Jellyfin.Plugin.TriggerGuard;

/// <summary>Shares the request budget and disk cache across tasks and admin requests.</summary>
public sealed class DtddProvider : IDisposable
{
    // Do not forward the custom API key to a redirect target.
    private readonly HttpClient _http = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10)
    }) { Timeout = TimeSpan.FromSeconds(30) };

    private readonly DtddClient _client;
    private readonly JellyfinEnhancedCache _enhanced;
    private ImportState? _lastImport;

    public DtddProvider(IApplicationPaths paths)
    {
        _enhanced = new JellyfinEnhancedCache(Path.Combine(paths.PluginsPath, "configurations", "Jellyfin.Plugin.JellyfinEnhanced", "ddd-cache.json"));
        _client = new DtddClient(_http, string.Empty,
            cachePath: Path.Combine(paths.DataPath, "TriggerGuard", "topics.json"));
    }

    public DtddClient Current
    {
        get
        {
            var config = Plugin.Instance?.Configuration ?? throw new InvalidOperationException("TriggerGuard is not initialized.");
            _client.ConfigureEnhancedCache(config.UseEnhancedCache ? _enhanced : null);
            _client.Configure(config.ApiKey?.Trim() ?? string.Empty,
                Math.Clamp(config.RequestsPerMinute, 1, 600), config.GetRefreshInterval());
            return _client;
        }
    }

    public EnhancedIntegrationStatus GetEnhancedStatus()
    {
        var status = _enhanced.GetStatus();
        var previous = Volatile.Read(ref _lastImport);
        return new(Plugin.Instance?.Configuration.UseEnhancedCache ?? true, status.Detected, status.Available, status.Error,
            previous?.At, previous?.Summary);
    }

    public async Task<EnhancedImportSummary> ImportEnhancedAsync(IReadOnlyList<EnhancedImportTarget> targets, CancellationToken cancellationToken)
    {
        var result = await Current.ImportEnhancedBatchAsync(targets, cancellationToken).ConfigureAwait(false);
        Volatile.Write(ref _lastImport, new(DateTimeOffset.UtcNow, result));
        return result;
    }

    private sealed record ImportState(DateTimeOffset At, EnhancedImportSummary Summary);

    public void Dispose()
    {
        _http.Dispose();
        _client.Dispose();
    }
}

public sealed record EnhancedIntegrationStatus(bool Enabled, bool Detected, bool Available, string? Error,
    DateTimeOffset? LastImportAt, EnhancedImportSummary? LastImport);
