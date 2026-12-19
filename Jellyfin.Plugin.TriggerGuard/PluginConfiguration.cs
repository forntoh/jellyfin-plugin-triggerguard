using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.TriggerGuard;

public sealed class PluginConfiguration : BasePluginConfiguration
{
    public bool UseEnhancedCache { get; set; } = true;
    public string ApiKey { get; set; } = string.Empty;
    public int RequestsPerMinute { get; set; } = 25;
    // Refresh eligibility is independent of retention; legacy CacheTtlHours XML is safely ignored.
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromDays(30);
    public TimeSpan GetRefreshInterval() => RefreshInterval;
    // Managed through the item endpoints; generic dashboard saves preserve this server-owned list.
    public List<Guid> ExcludedItemIds { get; set; } = [];
    public List<TriggerRule> Rules { get; set; } = [];
}
