using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.TriggerGuard;

public sealed class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    public static Plugin? Instance { get; private set; }
    public override string Name => "Trigger Guard";
    public override string ConfigurationFileName => "Jellyfin.Plugin.TriggerGuard.xml";
    public override Guid Id => Guid.Parse("e43cbdbc-a65f-4f34-8898-b7d08ac7ec26");
    public override string Description => "Filter playback using Does the Dog Die topic rules.";

    public object ConfigurationSync { get; } = new();

    public override void UpdateConfiguration(BasePluginConfiguration configuration)
    {
        lock (ConfigurationSync)
        {
            var incoming = (PluginConfiguration)configuration;
            PreserveServerState(Configuration, incoming);
            base.UpdateConfiguration(incoming);
        }
    }

    public static void PreserveServerState(PluginConfiguration current, PluginConfiguration incoming)
    {
        incoming.ExcludedItemIds = [.. current.ExcludedItemIds];
    }

    public IEnumerable<PluginPageInfo> GetPages()
    {
        yield return new PluginPageInfo
        {
            Name = "TriggerGuard",
            DisplayName = "Trigger Guard",
            EmbeddedResourcePath = GetType().Namespace + ".Configuration.configPage.html",
            EnableInMainMenu = true,
            MenuSection = "server",
            MenuIcon = "shield"
        };
    }
}
