using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace Yosuga.Server.Control;

[SupportedOSPlatform("windows")]
internal static class ServerLauncher
{
    internal static void CheckCanStart(string root)
    {
        var path = Path.Combine(root, "config", "install-state.json");
        if (!File.Exists(path)) return;
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var state = document.RootElement;
        var stage = state.TryGetProperty("update", out var update) &&
            update.TryGetProperty("stage", out var value) ? value.GetString() : null;
        if (stage is "Stopping" or "Switching" or "Starting" or "RollingBack")
        {
            var executable = Yosuga.Core.Installation.ResolveApplication(root, "Yosuga.Tray.exe");
            if (File.Exists(executable))
            {
                var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true };
                start.ArgumentList.Add("--install-root");
                start.ArgumentList.Add(root);
                start.ArgumentList.Add("--resume-update");
                using var worker = Process.Start(start);
            }
            throw new InvalidOperationException("UPDATE_IN_PROGRESS");
        }
        if (stage is not (null or "Idle" or "Staged"))
            throw new InvalidOperationException("UPDATE_RECOVERY_REQUIRED");
    }

    public static void Start(string root)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        CheckCanStart(root);
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User ?? throw new InvalidOperationException("WINDOWS_IDENTITY_MISSING");
        var timeout = TimeSpan.FromSeconds(60);
        var elapsed = Stopwatch.StartNew();
        using var mutex = InstalledServer.CreateUserMutex("Launch", sid);
        try
        {
            if (!mutex.WaitOne(timeout))
                throw new TimeoutException("SERVER_START_TIMEOUT");
        }
        catch (AbandonedMutexException)
        {
            // The previous launcher has exited. Check the server and pending process below.
        }

        try
        {
            StartOwned(root, sid.Value, timeout - elapsed.Elapsed);
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    private static void StartOwned(string root, string sid, TimeSpan remaining)
    {
        var state = Path.Combine(root, "config", "install-state.json");
        var installId = ReadInstallId(state);
        var started = Stopwatch.StartNew();
        if (Probe(sid, installId, remaining))
            return;
        // Only when a new process is launched (a running server keeps the settings it started with):
        // report CONFIG_INVALID instead of a child that exits with SERVER_START_FAILED.
        InstalledServer.ValidateSettings(root);

        var pendingFile = Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "Yosuga", "pending-server.json");
        using var pending = OpenPending(pendingFile, root);
        using var running = InstalledServer.CreateUserMutex("Server", new SecurityIdentifier(sid));
        bool held;
        try { held = running.WaitOne(0); }
        catch (AbandonedMutexException) { held = true; }
        if (held) running.ReleaseMutex();
        if (!held || pending is not null)
        {
            WaitForServer(root, sid, state, pending, remaining - started.Elapsed);
            if (pending is not null) File.Delete(pendingFile);
            return;
        }

        var executable = Path.ChangeExtension(typeof(ServerLauncher).Assembly.Location, ".exe");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(Path.GetDirectoryName(pendingFile)!);
        Yosuga.Core.StartFailure.Clear(root);
        using var child = WindowsProcess.StartServer(executable, root);
        var marker = new PendingLaunch(root, child.Id, child.StartTime.ToUniversalTime().Ticks);
        var temporary = pendingFile + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(marker));
            File.Move(temporary, pendingFile, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
        WaitForServer(root, sid, state, child, remaining - started.Elapsed);
        File.Delete(pendingFile);
    }

    private static Process? OpenPending(string file, string root)
    {
        if (!File.Exists(file)) return null;
        var pending = JsonSerializer.Deserialize<PendingLaunch>(File.ReadAllText(file)) ??
            throw new InvalidOperationException("INSTALL_STATE_INVALID");
        Process? process = null;
        try
        {
            process = Process.GetProcessById(pending.ProcessId);
            if (process.HasExited || process.StartTime.ToUniversalTime().Ticks != pending.StartTicks)
            {
                process.Dispose();
                return null;
            }
            if (!string.Equals(pending.Root, root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("INSTALLATION_CONFLICT");
            return process;
        }
        catch (ArgumentException)
        {
            process?.Dispose();
            return null;
        }
        catch
        {
            process?.Dispose();
            throw;
        }
    }

    private static void WaitForServer(string root, string sid, string state, Process? child, TimeSpan remaining)
    {
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < remaining)
        {
            // The child cannot pass its error through stderr (no console, detached); report the code it recorded.
            if (child?.HasExited == true)
                throw new InvalidOperationException(Yosuga.Core.StartFailure.ReadCode(root) ?? "SERVER_START_FAILED");
            if (Probe(sid, ReadInstallId(state), remaining - timer.Elapsed))
                return;
            var delay = remaining - timer.Elapsed;
            if (delay > TimeSpan.Zero)
                Thread.Sleep(delay < TimeSpan.FromMilliseconds(100) ? delay : TimeSpan.FromMilliseconds(100));
        }
        throw new TimeoutException("SERVER_START_TIMEOUT");
    }

    private static string? ReadInstallId(string state)
    {
        if (!File.Exists(state)) return null;
        using var json = JsonDocument.Parse(File.ReadAllText(state));
        var root = json.RootElement;
        if (root.TryGetProperty("update", out var update) &&
            update.TryGetProperty("stage", out var stage) && stage.GetString() is not ("Idle" or "Staged"))
            throw new InvalidOperationException("UPDATE_IN_PROGRESS");
        return root.GetProperty("install_id").GetString();
    }

    private static bool Probe(string sid, string? installId, TimeSpan remaining)
    {
        if (remaining <= TimeSpan.Zero)
            return false;
        var user = new SecurityIdentifier(sid);
        using var pipe = Yosuga.Core.ControlPipeSecurity.CreateClient(user);
        var timeout = Math.Clamp((int)remaining.TotalMilliseconds, 1, 500);
        using var cancellation = new CancellationTokenSource(timeout);
        try
        {
            try { pipe.ConnectAsync(cancellation.Token).GetAwaiter().GetResult(); }
            catch (UnauthorizedAccessException) { throw new InvalidOperationException("SERVER_CONTROL_DENIED"); }
            Yosuga.Core.ControlPipeSecurity.Verify(pipe, user);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true);
            using var reader = new StreamReader(pipe, leaveOpen: true);
            var id = Guid.NewGuid().ToString();
            var request = JsonSerializer.Serialize(new
            {
                request_id = id,
                install_id = installId,
                command = "status"
            });
            writer.WriteLineAsync(request.AsMemory(), cancellation.Token).GetAwaiter().GetResult();
            writer.FlushAsync(cancellation.Token).GetAwaiter().GetResult();
            var line = reader.ReadLineAsync(cancellation.Token).GetAwaiter().GetResult();
            if (line is null) return false;
            using var json = JsonDocument.Parse(line);
            var result = json.RootElement;
            if (result.GetProperty("request_id").GetString() != id)
                throw new IOException("Invalid control response.");
            if (!result.GetProperty("success").GetBoolean())
                throw new InvalidOperationException(result.GetProperty("error").GetProperty("code").GetString());
            return result.GetProperty("data").GetProperty("state").GetString() switch
            {
                "Running" or "Paused" => true,
                "Stopping" or "Stopped" => throw new InvalidOperationException("SERVER_STOPPING"),
                _ => false
            };
        }
        catch (OperationCanceledException) { return false; }
        catch (IOException) { return false; }
    }

    private sealed record PendingLaunch(string Root, int ProcessId, long StartTicks);
}
