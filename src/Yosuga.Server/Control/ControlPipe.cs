using System.IO.Pipes;
using System.Text.Json;

namespace Yosuga.Server.Control;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class ControlPipe(string name, string installId, ServerLifecycle lifecycle,
    IHostApplicationLifetime lifetime, ILogger<ControlPipe> logger) : BackgroundService
{
    public static string Name(string sid) => Yosuga.Core.ControlClient.PipeName(sid);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // A new listening instance is created as soon as a client connects, and each connection is served on
        // its own task. With a single instance, one slow client (a CLI process stalled by CPU load) held the
        // pipe, so other callers timed out in Connect and wrongly reported the server as stopped.
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new InvalidOperationException("WINDOWS_IDENTITY_MISSING");
        while (!stoppingToken.IsCancellationRequested)
        {
            var pipe = Yosuga.Core.ControlPipeSecurity.CreateServer(name, user);
            try
            {
                await pipe.WaitForConnectionAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                await pipe.DisposeAsync();
                break;
            }
            catch (IOException ex)
            {
                logger.LogDebug(ex, "Control client disconnected before the request");
                await pipe.DisposeAsync();
                continue;
            }
            _ = ServeAsync(pipe, stoppingToken);
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken stoppingToken)
    {
        var stop = false;
        try
        {
            using var requestCancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            // Each connection has its own pipe instance, so a slow client blocks nobody else; allow a cold CLI
            // process on a loaded machine (scans, updates) time to send its one line.
            requestCancellation.CancelAfter(TimeSpan.FromSeconds(30));
            var requestToken = requestCancellation.Token;
            var (response, stopRequested) = Process(await ReadLineAsync(pipe, requestToken));
            stop = stopRequested;
            await pipe.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(response), requestToken);
            await pipe.WriteAsync("\n"u8.ToArray(), requestToken);
            await pipe.FlushAsync(requestToken);
        }
        catch (OperationCanceledException) { logger.LogDebug("Control request timed out or the server is stopping"); }
        catch (IOException ex) { logger.LogDebug(ex, "Control client disconnected"); }
        catch (JsonException ex) { logger.LogDebug(ex, "Invalid control request"); }
        catch (Exception ex) { logger.LogError(ex, "Control request failed"); }
        finally
        {
            await pipe.DisposeAsync();
            if (stop)
                await StopAfterDrainAsync();
        }
    }

    private (object Response, bool Stop) Process(byte[] request)
    {
        using var json = JsonDocument.Parse(request);
        var root = json.RootElement;
        var id = ReadString(root, "request_id");
        if (!Guid.TryParse(id, out _))
            return (Error(id, "INVALID_ARGUMENT"), false);
        if (ReadString(root, "install_id") != installId)
            return (Error(id, "INSTALLATION_CONFLICT"), false);
        var command = ReadString(root, "command");
        switch (command)
        {
            case "status": break;
            case "pause" when lifecycle.SetPaused(true): break;
            case "resume" when lifecycle.SetPaused(false): break;
            case "stop":
                _ = lifecycle.StopAsync();
                break;
            case "pause" or "resume": return (Error(id, "SERVER_STOPPING"), false);
            default: return (Error(id, "INVALID_ARGUMENT"), false);
        }
        return (new { request_id = id, success = true, data = new { state = lifecycle.State.ToString(),
            pid = Environment.ProcessId },
            error = (object?)null }, command == "stop");
    }

    private async Task StopAfterDrainAsync()
    {
        await lifecycle.StopAsync();
        lifetime.StopApplication();
    }

    private static string? ReadString(JsonElement root, string property) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static object Error(string? id, string code) =>
        new { request_id = id, success = false, data = (object?)null, error = new { code, message = code } };

    private static async Task<byte[]> ReadLineAsync(Stream stream, CancellationToken token)
    {
        using var result = new MemoryStream();
        var buffer = new byte[1024];
        while (true)
        {
            var count = await stream.ReadAsync(buffer, token);
            if (count == 0) throw new IOException("Incomplete control message.");
            var end = Array.IndexOf(buffer, (byte)'\n', 0, count);
            result.Write(buffer, 0, end >= 0 ? end : count);
            if (result.Length > 16 * 1024) throw new IOException("Control message exceeds limit.");
            if (end >= 0) return result.ToArray();
        }
    }
}
