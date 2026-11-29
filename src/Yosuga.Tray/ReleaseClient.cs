using System.Net.Http.Headers;
using System.Text.Json;
using System.Net.Http;

namespace Yosuga.Tray;

internal static class ReleaseClient
{
    private const string Repository = "katsushoe/Yosuga";
    private const string Prefix = "Yosuga-";
    private const string Suffix = "-win-x64.zip";
    private static readonly HttpClient Remote = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };
    internal static readonly HttpClient Loopback = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });

    internal static async Task<AvailableRelease?> CheckAsync(string active, CancellationToken cancellation)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases/latest");
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Yosuga", active));
        using var reply = await Remote.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation);
        if (reply.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        reply.EnsureSuccessStatusCode();
        await using var body = await reply.Content.ReadAsStreamAsync(cancellation);
        using var json = await JsonDocument.ParseAsync(body, cancellationToken: cancellation);
        var tag = json.RootElement.GetProperty("tag_name").GetString();
        if (tag is null || !Version.TryParse(tag.TrimStart('v'), out var version) ||
            version <= Version.Parse(active)) return null;
        var name = Prefix + version + Suffix;
        var assets = json.RootElement.GetProperty("assets").EnumerateArray()
            .Select(entry => entry.GetProperty("name").GetString()).ToHashSet();
        if (!assets.Contains(name) || !assets.Contains(name + ".sha256")) return null;
        var path = $"https://github.com/{Repository}/releases/download/{Uri.EscapeDataString(tag)}/{name}";
        return new(new Uri(path), new Uri(path + ".sha256"), version.ToString());
    }

    internal static string VersionFrom(Uri zip)
    {
        var name = zip.Segments[^1];
        if (!name.StartsWith(Prefix, StringComparison.Ordinal) || !name.EndsWith(Suffix, StringComparison.Ordinal))
            throw new InvalidDataException("RELEASE_ASSET_INVALID");
        var version = name[Prefix.Length..^Suffix.Length];
        return Version.TryParse(version, out var parsed) && parsed.ToString() == version
            ? version : throw new InvalidDataException("RELEASE_ASSET_INVALID");
    }

    internal static async Task DownloadAsync(Uri address, string path, long limit, CancellationToken cancellation)
    {
        using var initial = await Remote.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, cancellation);
        var redirect = initial.Headers.Location;
        using var cdn = redirect is { IsAbsoluteUri: true, Scheme: "https", Host: "release-assets.githubusercontent.com" }
            && initial.StatusCode is System.Net.HttpStatusCode.Found or System.Net.HttpStatusCode.TemporaryRedirect
            ? await Remote.GetAsync(redirect, HttpCompletionOption.ResponseHeadersRead, cancellation) : null;
        var reply = cdn ?? initial;
        reply.EnsureSuccessStatusCode();
        if (reply.Content.Headers.ContentLength > limit) throw new InvalidDataException("RELEASE_SIZE_LIMIT");
        await using var source = await reply.Content.ReadAsStreamAsync(cancellation);
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            81920, FileOptions.Asynchronous);
        var buffer = new byte[81920];
        long total = 0;
        int count;
        while ((count = await source.ReadAsync(buffer, cancellation)) != 0)
        {
            total += count;
            if (total > limit) throw new InvalidDataException("RELEASE_SIZE_LIMIT");
            await file.WriteAsync(buffer.AsMemory(0, count), cancellation);
        }
    }

    internal sealed record AvailableRelease(Uri Zip, Uri Digest, string Version);
}
