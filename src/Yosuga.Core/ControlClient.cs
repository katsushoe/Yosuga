using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace Yosuga.Core;

/// <summary>
/// One request on the per-user control pipe of the running server. Shared by the CLI and the Tray, so that the
/// Tray polls the server in-process instead of starting a CLI process every two seconds.
/// </summary>
public static class ControlClient
{
    public static string PipeName(string sid) => $"Yosuga.Control.{sid}";

    /// <summary>
    /// Returns the server reply, or null when no server listens. Throws <see cref="TimeoutException"/> with
    /// SERVER_CONTROL_TIMEOUT when the reply does not arrive within <paramref name="replyTimeout"/>.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static async Task<JsonElement?> SendAsync(string root, string command, TimeSpan replyTimeout,
        CancellationToken cancellation = default)
    {
        using var identity = WindowsIdentity.GetCurrent();
        // Build the request before connecting: the reply timeout starts at the connection, and file I/O and
        // first-use JSON work in a cold process can be slow on a busy machine.
        var path = Installation.StatePath(root);
        var installed = File.Exists(path);
        var id = Guid.NewGuid().ToString();
        string? request = null;
        if (installed)
        {
            using var state = JsonDocument.Parse(await File.ReadAllTextAsync(path, cancellation));
            request = JsonSerializer.Serialize(new { request_id = id,
                install_id = state.RootElement.GetProperty("install_id").GetString(), command });
        }
        var user = identity.User!;
        await using var pipe = ControlPipeSecurity.CreateClient(user);
        try { await pipe.ConnectAsync(500, cancellation); }
        catch (TimeoutException) { return null; }
        catch (UnauthorizedAccessException) { throw new InvalidOperationException("SERVER_CONTROL_DENIED"); }
        ControlPipeSecurity.Verify(pipe, user);
        if (!installed) throw new InvalidOperationException("INSTALLATION_CONFLICT");
        await using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true);
        using var reader = new StreamReader(pipe, leaveOpen: true);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(replyTimeout);
        try
        {
            await writer.WriteLineAsync(request!.AsMemory(), timeout.Token);
            await writer.FlushAsync(timeout.Token);
            var response = await reader.ReadLineAsync(timeout.Token)
                ?? throw new IOException("No server response.");
            using var document = JsonDocument.Parse(response);
            if (document.RootElement.GetProperty("request_id").GetString() != id)
                throw new IOException("Mismatched server response.");
            return document.RootElement.Clone();
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellation.IsCancellationRequested)
        {
            throw new TimeoutException("SERVER_CONTROL_TIMEOUT");
        }
    }
}
