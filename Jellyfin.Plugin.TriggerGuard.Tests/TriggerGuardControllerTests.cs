using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Xunit;

namespace Jellyfin.Plugin.TriggerGuard.Tests;

public sealed class TriggerGuardControllerTests
{
    [Fact]
    public void EveryManagementEndpointRequiresAdministratorElevation()
    {
        var auth = typeof(TriggerGuardController).GetCustomAttribute<AuthorizeAttribute>();
        Assert.Equal("RequiresElevation", auth?.Policy);
        var anonymous = Assert.Single(typeof(TriggerGuardController).GetMethods(), method => method.IsDefined(typeof(AllowAnonymousAttribute)));
        Assert.Equal(nameof(TriggerGuardController.Logo), anonymous.Name);
    }

    [Fact]
    public void PreviewReturnsOnlyMatchingUsers()
    {
        var child = new TriggerGuardUser(Guid.NewGuid(), "kid-1");
        var adult = new TriggerGuardUser(Guid.NewGuid(), "adult");
        Assert.Equal(child, Assert.Single(TriggerGuardController.MatchUsers(new[] { child, adult }, "^kid-")));
    }

    [Fact]
    public void PreviewRejectsInvalidRegexAndEmptyPatternMatchesNobody()
    {
        var users = new[] { new TriggerGuardUser(Guid.NewGuid(), "any") };
        Assert.ThrowsAny<ArgumentException>(() => TriggerGuardController.MatchUsers(users, "["));
        Assert.Empty(TriggerGuardController.MatchUsers(users, ""));
    }
}
