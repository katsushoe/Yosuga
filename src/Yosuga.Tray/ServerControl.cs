using System.Diagnostics;
using System.Text.Json;
using Yosuga.Core;

namespace Yosuga.Tray;

internal sealed class ServerControl(string root)
{
    internal async Task<ServerStatus> SendAsync(string command, CancellationToken cancellation)
    {
        // Only start (it launches the server process) and stop-wait (the update worker waits for the server
        // process to exit; the control pipe has no such command) need the CLI. Status polls every 2 seconds and
        // the other commands talk to the control pipe in-process: a CLI process per poll cost a cold start and a
        // malware scan each time, and on a loaded machine sometimes missed the reply timeout.
        if (command is "start" or "stop-wait") return await RunCliAsync(command, cancellation);
        JsonElement? reply;
        try { reply = await ControlClient.SendAsync(root, command, TimeSpan.FromSeconds(30), cancellation); }
        catch (TimeoutException error) { throw new InvalidOperationException(error.Message, error); }
        if (reply is not { } result)
        {
            if (command is "status" or "stop") return new("Stopped", null);
            throw new InvalidOperationException("SERVER_CONTROL_FAILED");
        }
        if (!result.GetProperty("success").GetBoolean())
            throw new InvalidOperationException(result.GetProperty("error").GetProperty("code").GetString()
                ?? "SERVER_CONTROL_FAILED");
        var data = result.GetProperty("data");
        return new(data.GetProperty("state").GetString() ?? "Unknown",
            data.TryGetProperty("pid", out var pid) ? pid.GetInt32() : null);
    }

    private async Task<ServerStatus> RunCliAsync(string command, CancellationToken cancellation)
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
        if (command == "start" && child.ExitCode == 5) return await SendAsync("status", cancellation);
        // On a loaded machine the launcher can give up waiting while the new server is still coming up: the
        // start succeeded, so report the server's own state instead of a start failure.
        if (command == "start" && child.ExitCode != 0 &&
            diagnostic.Contains("SERVER_START_TIMEOUT", StringComparison.Ordinal))
        {
            var current = await SendAsync("status", cancellation);
            if (current.State is "Starting" or "Running" or "Paused") return current;
        }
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
