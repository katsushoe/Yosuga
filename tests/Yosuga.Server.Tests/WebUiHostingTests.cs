using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Xunit;
using Yosuga.Server.Api;

namespace Yosuga.Server.Tests;

public sealed class WebUiHostingTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("yosuga-webui-").FullName;

    [Fact]
    public async Task ServesIndexAndAssetsWithSecurityHeaders()
    {
        File.WriteAllText(Path.Combine(root, "index.html"), "<!doctype html><div id=\"root\"></div>");
        Directory.CreateDirectory(Path.Combine(root, "assets"));
        File.WriteAllText(Path.Combine(root, "assets", "app-1234.js"), "export {};");
        await using var app = await Start();
        using var client = app.GetTestClient();

        using var index = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, index.StatusCode);
        Assert.Equal("text/html", index.Content.Headers.ContentType?.MediaType);
        Assert.Contains("default-src 'self'", index.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("nosniff", index.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("no-cache", index.Headers.CacheControl?.ToString());

        using var asset = await client.GetAsync("/assets/app-1234.js");
        Assert.Equal(HttpStatusCode.OK, asset.StatusCode);
        Assert.True(asset.Headers.CacheControl?.Public);

        using var api = await client.GetAsync("/api/v1/unknown");
        Assert.Equal(HttpStatusCode.NotFound, api.StatusCode);
        Assert.False(api.Headers.Contains("Content-Security-Policy"));
    }

    [Fact]
    public async Task MissingBuildServesNothing()
    {
        await using var app = await Start();
        using var client = app.GetTestClient();
        using var response = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private async Task<WebApplication> Start()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { WebRootPath = root });
        builder.WebHost.UseTestServer();
        var app = builder.Build();
        app.UseYosugaWebUi();
        await app.StartAsync();
        return app;
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}
