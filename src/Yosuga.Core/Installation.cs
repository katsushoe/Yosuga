using System.Text.Json;
using System.Text.Json.Nodes;

namespace Yosuga.Core;

public static class Installation
{
    public static string StatePath(string root) => Path.Combine(root, "config", "install-state.json");

    public static string? ReadActiveVersion(string root)
    {
        var path = StatePath(root);
        if (!File.Exists(path)) return null;
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var active = document.RootElement.GetProperty("current_version");
        if (active.ValueKind == JsonValueKind.Null) return null;
        var version = active.GetString();
        if (version is null || !Version.TryParse(version, out var parsed) || parsed.ToString() != version)
            throw new InvalidOperationException("INSTALL_STATE_INVALID");
        return version;
    }

    /// <summary>
    /// Called by setup after it copies a version. The uninstaller removes every version folder but keeps config,
    /// so a reinstall can find install-state.json naming a version that no longer exists; an upgrade finds the
    /// older version it replaces. When no update is in progress, the state is pointed at the version setup
    /// installed (bin\initial-version.txt). Returns true when the state was changed.
    /// </summary>
    public static bool AdoptInstalledVersion(string root)
    {
        var path = StatePath(root);
        if (!File.Exists(path)) return false;
        var installed = File.ReadAllText(Path.Combine(root, "bin", "initial-version.txt")).Trim();
        if (!Version.TryParse(installed, out var parsed) || parsed.ToString() != installed ||
            !Directory.Exists(Path.Combine(root, "app", installed)))
            throw new InvalidOperationException("INSTALL_STATE_INVALID");
        var state = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ??
            throw new InvalidOperationException("INSTALL_STATE_INVALID");
        var current = state["current_version"]?.GetValue<string>();
        Version? known = null;
        var currentExists = current is not null && Version.TryParse(current, out known) &&
            known.ToString() == current && Directory.Exists(Path.Combine(root, "app", current));
        // An existing newer version (installed by a Tray update) keeps running.
        if (currentExists && known! >= parsed) return false;
        var stage = state["update"]?["stage"]?.GetValue<string>();
        if (stage is not (null or "Idle" or "Staged")) return false;
        state["current_version"] = installed;
        // An upgrade keeps the version it replaced for rollback; a gone version cannot be returned to.
        state["previous_version"] = currentExists ? current : null;
        state["update"] = new JsonObject { ["stage"] = "Idle" };
        StateFile.Write(path, state);
        return true;
    }

    /// <summary>
    /// Called by the uninstaller: removes every version folder (Tray updates add ones the installer does not know)
    /// and the update work folder. config, data and logs are kept.
    /// </summary>
    public static void RemoveProgramVersions(string root)
    {
        foreach (var name in new[] { "app", "updates" })
        {
            var path = Path.Combine(root, name);
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
    }

    public static string ResolveApplication(string root, string filename)
    {
        var active = ReadActiveVersion(root);
        if (active is null)
        {
            var bootstrap = Path.Combine(root, "app", filename);
            var marker = Path.Combine(root, "bin", "initial-version.txt");
            if (!File.Exists(marker)) return bootstrap;
            active = File.ReadAllText(marker).Trim();
            if (!Version.TryParse(active, out var parsed) || parsed.ToString() != active)
                throw new InvalidOperationException("INSTALL_STATE_INVALID");
        }
        return Path.Combine(root, "app", active, filename);
    }
}
