using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Yosuga.Core;

namespace Yosuga.Tray;

internal sealed class UpdateWorker(string root)
{
    private string StatePath => Installation.StatePath(root);
    private ServerControl Control { get; } = new(root);

    internal string? Stage => File.Exists(StatePath) ? Load()["update"]?["stage"]?.GetValue<string>() : null;
    internal bool RecoveryNeeded => Stage is "Stopping" or "Switching" or "Starting" or "RollingBack";

    internal async Task DownloadAsync(Uri zip, Uri digest, CancellationToken cancellation)
    {
        using var lease = Acquire();
        var state = Load();
        if (state["update"]?["stage"]?.GetValue<string>() is not "Idle")
            throw new InvalidOperationException("UPDATE_NOT_IDLE");
        var active = Installation.ReadActiveVersion(root) ?? throw new InvalidOperationException("INSTALL_VERSION_MISSING");
        var version = ReleaseClient.VersionFrom(zip);
        if (Version.Parse(version) <= Version.Parse(active)) throw new InvalidOperationException("UPDATE_VERSION_NOT_NEWER");
        // 以前のロールバックや旧ビルドで残った版ディレクトリがあると展開先へ移動できないため、Idle の今のうちに整理する。
        PruneVersions(active, state["previous_version"]?.GetValue<string>());
        var temporary = Path.Combine(root, "updates", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporary);
        try
        {
            var packagePath = Path.Combine(temporary, "package.zip");
            var digestPath = Path.Combine(temporary, "package.sha256");
            await ReleaseClient.DownloadAsync(zip, packagePath, 1024L * 1024 * 1024, cancellation);
            await ReleaseClient.DownloadAsync(digest, digestPath, 128, cancellation);
            await StageAsync(state, version, packagePath, digestPath, cancellation);
        }
        finally { Directory.Delete(temporary, recursive: true); }
    }

    private async Task StageAsync(JsonObject state, string version, string zip, string digest, CancellationToken cancellation)
    {
        await new ReleasePackage(root).StageAsync(version, zip, digest, cancellation);
        var package = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "app", version, "release.json")))!;
        state["update"] = new JsonObject
        {
            ["stage"] = "Staged",
            ["generation"] = Guid.NewGuid().ToString("N"),
            ["source_version"] = state["current_version"]?.DeepClone(),
            ["source_previous_version"] = state["previous_version"]?.DeepClone(),
            ["target_version"] = version,
            ["schema_after"] = package["schema_after"]?.DeepClone()
        };
        Save(state);
    }

    internal void HandOff()
    {
        using var parent = Process.GetCurrentProcess();
        using var child = StartProcess(Environment.ProcessPath!, "--install-root", root,
            "--update-worker", parent.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            parent.StartTime.ToUniversalTime().Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    internal async Task RecoverAsync(int parentId, long parentStarted)
    {
        using var lease = TryAcquire();
        if (lease is null) return;
        if (parentId != 0) await WaitForTrayAsync(parentId, parentStarted);
        var state = Load();
        var update = state["update"]?.AsObject() ?? throw new InvalidDataException("UPDATE_STATE_INVALID");
        var stage = update["stage"]?.GetValue<string>();
        if (stage is not ("Staged" or "Stopping" or "Switching" or "Starting" or "RollingBack")) return;
        if (stage == "Staged" && parentId == 0) return;
        var target = ReadVersion(update, "target_version");
        var source = ReadVersion(update, "source_version");
        var executable = Path.Combine(root, "app", target, "Yosuga.exe");
        try
        {
            if (stage == "RollingBack")
            {
                await RollBackAsync(state, update, source);
                OpenTray(source);
                return;
            }
            if (!File.Exists(executable) || !File.Exists(Path.Combine(root, "app", target, "Yosuga.Tray.exe")))
                throw new InvalidDataException("UPDATE_TARGET_MISSING");
            if (stage == "Staged")
            {
                var original = await Control.SendAsync("status", CancellationToken.None);
                if (original.State is not ("Running" or "Paused" or "Stopped"))
                    throw new InvalidOperationException("UPDATE_SERVER_TRANSITIONING");
                update["original_state"] = original.State;
                update["stage"] = stage = "Stopping";
                Save(state);
            }
            if (stage is "Stopping" or "Switching")
            {
                if (ReadVersion(state, "current_version") != source) throw new InvalidDataException("UPDATE_SOURCE_CHANGED");
                await Control.SendAsync("stop-wait", CancellationToken.None);
                update["stage"] = "Switching";
                Save(state);
                state["previous_version"] = source;
                state["current_version"] = target;
                update["stage"] = "Starting";
                Save(state);
            }
            if (ReadVersion(state, "current_version") != target) throw new InvalidDataException("UPDATE_TARGET_CHANGED");
            await VerifyAndRestoreAsync(state, update, executable);
        }
        catch (Exception error)
        {
            TrayLog.Error(root, error);
            if (stage is not ("Staged" or "RollingBack"))
            {
                try
                {
                    await Control.SendAsync("stop-wait", CancellationToken.None);
                    if (await CanRollBackAsync(update, executable, source))
                    {
                        update["stage"] = "RollingBack";
                        Save(state);
                        await RollBackAsync(state, update, source);
                        OpenTray(source);
                        return;
                    }
                }
                catch (Exception rollbackError) { TrayLog.Error(root, rollbackError); }
            }
            if (stage != "Staged")
            {
                state["update"] = new JsonObject { ["stage"] = "Failed", ["failure"] = error.Message,
                    ["generation"] = update["generation"]?.DeepClone(),
                    ["source_version"] = source, ["target_version"] = target };
                Save(state);
                await Control.SendAsync("stop-wait", CancellationToken.None);
            }
            throw;
        }
        OpenTray(target);
    }

    private async Task VerifyAndRestoreAsync(JsonObject state, JsonObject update, string executable)
    {
        var originalState = update["original_state"]?.GetValue<string>();
        if (originalState is not ("Running" or "Paused" or "Stopped"))
            throw new InvalidDataException("UPDATE_STATE_INVALID");
        await VerifyStartAsync(executable, ReadGeneration(update));
        if (originalState == "Paused") await Control.SendAsync("pause", CancellationToken.None);
        if (originalState == "Stopped") await Control.SendAsync("stop-wait", CancellationToken.None);
        state["update"] = new JsonObject { ["stage"] = "Idle" };
        Save(state);
        PruneVersions(ReadVersion(state, "current_version"), state["previous_version"]?.GetValue<string>());
    }

    private void PruneVersions(string current, string? previous)
    {
        foreach (var failure in VersionRetention.Prune(root, current, previous)) TrayLog.Error(root, failure);
    }

    private async Task<bool> CanRollBackAsync(JsonObject update, string executable, string source)
    {
        var generation = ReadGeneration(update);
        var proof = Path.Combine(root, "updates", generation + ".db-ready");
        if (!File.Exists(proof) || !File.ReadAllBytes(proof).SequenceEqual(new byte[] { 1 })) return false;
        var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(executable)!, "release.json")))!;
        var schema = update["schema_after"]!.GetValue<int>();
        if (schema < manifest["old_reader_min"]!.GetValue<int>() || schema > manifest["old_reader_max"]!.GetValue<int>())
            return false;
        using var old = StartProcess(Path.Combine(root, "app", source, "Yosuga.exe"), "--check-update-db", root,
            schema.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await old.WaitForExitAsync();
        return old.ExitCode == 0;
    }

    private async Task RollBackAsync(JsonObject state, JsonObject update, string source)
    {
        state["current_version"] = source;
        state["previous_version"] = update["source_previous_version"]?.DeepClone();
        Save(state);
        await VerifyAndRestoreAsync(state, update, Path.Combine(root, "app", source, "Yosuga.exe"));
    }

    private void OpenTray(string version)
    {
        using var tray = StartProcess(Path.Combine(root, "app", version, "Yosuga.Tray.exe"), "--install-root", root);
    }

    private static string ReadGeneration(JsonObject update)
    {
        var generation = update["generation"]?.GetValue<string>();
        return Guid.TryParseExact(generation, "N", out _) ? generation! :
            throw new InvalidDataException("UPDATE_GENERATION_INVALID");
    }

    private async Task VerifyStartAsync(string executable, string generation)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var status = await Control.SendAsync("status", timeout.Token);
        using var child = status.ProcessId is null ? StartProcess(executable, "--update-start", root, generation) : null;
        while (true)
        {
            if (child?.HasExited == true) throw new InvalidOperationException("UPDATE_SERVER_EXITED");
            if (status is { State: "Running" or "Paused", ProcessId: { } id })
            {
                using var actual = Process.GetProcessById(id);
                if (child is not null && id != child.Id ||
                    !string.Equals(actual.MainModule?.FileName, executable, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("UPDATE_WRONG_SERVER");
                using var response = await ReleaseClient.Loopback.GetAsync(
                    new Uri(Control.ReadWebAddress(), "healthz"), timeout.Token);
                response.EnsureSuccessStatusCode();
                return;
            }
            await Task.Delay(300, timeout.Token);
            status = await Control.SendAsync("status", timeout.Token);
        }
    }

    private FileStream Acquire() => File.Open(Path.Combine(root, "config", "update.lock"),
        FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

    private FileStream? TryAcquire()
    {
        try { return Acquire(); }
        catch (IOException error) when ((error.HResult & 0xFFFF) is 32 or 33) { return null; }
    }

    private JsonObject Load() => JsonNode.Parse(File.ReadAllText(StatePath))?.AsObject()
        ?? throw new InvalidDataException("INSTALL_STATE_INVALID");

    private void Save(JsonObject state)
    {
        var temporary = StatePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, state);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, StatePath, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    private static string ReadVersion(JsonObject state, string key)
    {
        var value = state[key]?.GetValue<string>();
        return Version.TryParse(value, out var version) && version.ToString() == value
            ? value : throw new InvalidDataException("UPDATE_STATE_INVALID");
    }

    private static async Task WaitForTrayAsync(int id, long started)
    {
        Process parent;
        try { parent = Process.GetProcessById(id); }
        catch (ArgumentException) { return; }
        using (parent)
        {
            if (parent.StartTime.ToUniversalTime().Ticks == started) await parent.WaitForExitAsync();
        }
    }

    private static Process StartProcess(string executable, params string[] args)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        return Process.Start(start) ?? throw new InvalidOperationException("UPDATE_PROCESS_FAILED");
    }
}
