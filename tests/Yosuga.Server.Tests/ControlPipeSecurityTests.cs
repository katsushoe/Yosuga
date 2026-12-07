using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Xunit;
using Yosuga.Core;

namespace Yosuga.Server.Tests;

[SupportedOSPlatform("windows")]
public sealed class ControlPipeSecurityTests
{
    private static SecurityIdentifier CurrentUser()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User!;
    }

    [Fact]
    public void Create_ForUser_OwnedByUserAndAllowsOnlyUserLocally()
    {
        var user = CurrentUser();
        var security = ControlPipeSecurity.Create(user);
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();

        Assert.Equal(user, security.GetOwner(typeof(SecurityIdentifier)));
        Assert.True(security.AreAccessRulesProtected);
        Assert.Equal(2, rules.Count);
        Assert.Contains(rules, rule => rule.IdentityReference.Equals(user) &&
            rule.AccessControlType == AccessControlType.Allow);
        Assert.Contains(rules, rule => rule.AccessControlType == AccessControlType.Deny &&
            ((SecurityIdentifier)rule.IdentityReference).IsWellKnown(WellKnownSidType.NetworkSid));
    }

    [Fact]
    public async Task Verify_WhenServerOwnedByUser_Succeeds()
    {
        var user = CurrentUser();
        var name = $"Yosuga.Test.{Guid.NewGuid():N}";
        await using var server = ControlPipeSecurity.CreateServer(name, user);
        await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        var accept = server.WaitForConnectionAsync();
        await client.ConnectAsync(5000);
        await accept;

        ControlPipeSecurity.Verify(client, user);
    }

    [Fact]
    public async Task Verify_WhenOwnerIsAnotherUser_ThrowsUntrusted()
    {
        var name = $"Yosuga.Test.{Guid.NewGuid():N}";
        await using var server = ControlPipeSecurity.CreateServer(name, CurrentUser());
        await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        var accept = server.WaitForConnectionAsync();
        await client.ConnectAsync(5000);
        await accept;

        var other = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var error = Assert.Throws<InvalidOperationException>(() => ControlPipeSecurity.Verify(client, other));
        Assert.Equal("SERVER_CONTROL_UNTRUSTED", error.Message);
    }
}
