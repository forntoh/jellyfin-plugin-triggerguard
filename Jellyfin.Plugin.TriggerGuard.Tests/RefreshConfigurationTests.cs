using System.Xml.Serialization;
using Xunit;

namespace Jellyfin.Plugin.TriggerGuard.Tests;

public sealed class RefreshConfigurationTests
{
    [Theory]
    [InlineData("24")]
    [InlineData("0")]
    [InlineData("168")]
    [InlineData("999")]
    public void LegacyTtlDoesNotCarryForwardOrAlterRetainedConfiguration(string oldTtl)
    {
        var excluded = Guid.NewGuid();
        var rule = Guid.NewGuid();
        var xml = $"""
            <PluginConfiguration>
              <ApiKey>preserved-key</ApiKey>
              <RequestsPerMinute>10</RequestsPerMinute>
              <CacheTtlHours>{oldTtl}</CacheTtlHours>
              <ExcludedItemIds><guid>{excluded}</guid></ExcludedItemIds>
              <Rules><TriggerRule><Id>{rule}</Id><Name>Preserved rule</Name><Enabled>true</Enabled></TriggerRule></Rules>
            </PluginConfiguration>
            """;
        var serializer = new XmlSerializer(typeof(PluginConfiguration));
        var config = Assert.IsType<PluginConfiguration>(serializer.Deserialize(new StringReader(xml)));
        Assert.Equal(TimeSpan.FromDays(30), config.GetRefreshInterval());
        Assert.Equal("preserved-key", config.ApiKey);
        Assert.True(config.UseEnhancedCache);
        Assert.Equal(10, config.RequestsPerMinute);
        Assert.Equal(excluded, Assert.Single(config.ExcludedItemIds));
        Assert.Equal(rule, Assert.Single(config.Rules).Id);
        using var output = new StringWriter();
        serializer.Serialize(output, config);
        Assert.DoesNotContain("CacheTtlHours", output.ToString());
    }

    [Fact]
    public void NewConfigurationUsesSharedPositiveRefreshPolicyWithoutAnExpirySetting()
    {
        Assert.Equal(TimeSpan.FromDays(30), new PluginConfiguration().GetRefreshInterval());
        Assert.Null(typeof(PluginConfiguration).GetProperty("CacheTtlHours"));
    }
}
