using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Xunit;
using Yosuga.Server.Control;

namespace Yosuga.Server.Tests;

public sealed class PortBindingTests
{
    [Fact]
    public void Run_WhenPortIsUsedByAnotherListener_FailsWithPortInUse()
    {
        using var occupant = new TcpListener(IPAddress.Loopback, 0);
        occupant.Start();
        var port = ((IPEndPoint)occupant.LocalEndpoint).Port;
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, port));
        var app = builder.Build();

        var error = Assert.Throws<InvalidOperationException>(() => PortBinding.Run(app));

        Assert.Equal("PORT_IN_USE", error.Message);
    }

    [Fact]
    public void IsUnavailable_OnlyMatchesBindFailures()
    {
        Assert.True(PortBinding.IsUnavailable(new IOException("bind", new SocketException((int)SocketError.AccessDenied))));
        Assert.False(PortBinding.IsUnavailable(new IOException("disk", new SocketException((int)SocketError.ConnectionReset))));
        Assert.False(PortBinding.IsUnavailable(new InvalidOperationException("DATABASE_MISSING")));
    }
}
