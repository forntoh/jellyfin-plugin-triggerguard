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

    public DtddProvider(IApplicationPaths paths)
    {
        _client = new DtddClient(_http, string.Empty,
            cachePath: Path.Combine(paths.DataPath, "TriggerGuard", "topics.json"));
    }

    public DtddClient Current
    {
        get
        {
            var config = Plugin.Instance?.Configuration ?? throw new InvalidOperationException("TriggerGuard is not initialized.");
            _client.Configure(config.ApiKey?.Trim() ?? string.Empty,
                Math.Clamp(config.RequestsPerMinute, 1, 600), config.GetRefreshInterval());
            return _client;
        }
    }

    public void Dispose()
    {
        _http.Dispose();
        _client.Dispose();
    }
}
