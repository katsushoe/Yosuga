using System.Text.Json;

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
