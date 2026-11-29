using System.Diagnostics;
using System.Text.Json;
using Yosuga.Core;

namespace Yosuga.Tray;

internal sealed class ServerControl(string root)
{
    internal async Task<ServerStatus> SendAsync(string command, CancellationToken cancellation)
    {
        var start = new ProcessStartInfo(Installation.ResolveApplication(root, "Yosuga.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add("--root");
        start.ArgumentList.Add(root);
        start.ArgumentList.Add("server");
        start.ArgumentList.Add(command);
        using var child = Process.Start(start) ?? throw new InvalidOperationException("SERVER_CONTROL_START_FAILED");
        var output = child.StandardOutput.ReadToEndAsync(cancellation);
        var error = child.StandardError.ReadToEndAsync(cancellation);
        await child.WaitForExitAsync(cancellation);
        var response = await output;
        var diagnostic = await error;
        if (command == "status" && child.ExitCode == 3) return new("Stopped", null);
        if (command == "start" && child.ExitCode == 5) return await SendAsync("status", cancellation);
        if (child.ExitCode != 0)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(diagnostic)
                ? "SERVER_CONTROL_FAILED" : diagnostic.Trim());
        if (string.IsNullOrWhiteSpace(response)) return new("Stopped", null);
        using var reply = JsonDocument.Parse(response);
        var data = reply.RootElement.GetProperty("data");
        return new(data.GetProperty("state").GetString() ?? "Unknown",
            data.TryGetProperty("pid", out var pid) ? pid.GetInt32() : null);
    }

    internal Uri ReadWebAddress()
    {
        using var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "config", "settings.json")));
        var port = settings.RootElement.GetProperty("server").GetProperty("port").GetInt32();
        if (port is < 1 or > 65535) throw new InvalidOperationException("CONFIG_INVALID");
        return new UriBuilder(Uri.UriSchemeHttp, "127.0.0.1", port).Uri;
    }
}

internal sealed record ServerStatus(string State, int? ProcessId);
