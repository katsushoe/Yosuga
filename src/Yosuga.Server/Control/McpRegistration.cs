using System.Diagnostics;
using System.Text.Json;

namespace Yosuga.Server.Control;

internal static class McpRegistration
{
    private const string Name = "yosuga";

    public static int Run(string root, string[] args)
    {
        var action = args.Length > 0 ? args[0] : "";
        var target = args.Length == 2 ? args[1] : "all";
        if (action is "status" ? args.Length != 1 : args.Length != 2 ||
            action is not ("install" or "uninstall") || target is not ("claude" or "codex" or "all"))
            return 2;

        var launcher = Path.Combine(root, "bin", "Yosuga.StdioProxy.exe");
        if (action == "install" && !File.Exists(launcher))
        {
            Console.Error.WriteLine("MCP proxy is missing from the installation bin directory.");
            return 1;
        }

        var failed = false;
        foreach (var client in target == "all" ? new[] { "claude", "codex" } : [target])
        {
            try
            {
                var result = Apply(client, action, launcher, root);
                Console.WriteLine(JsonSerializer.Serialize(new { client, status = result }));
                failed |= result is "conflict" or "failed" || action != "status" && result == "client_not_found";
            }
            catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or
                TimeoutException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
            {
                Console.WriteLine(JsonSerializer.Serialize(new { client, status = "failed" }));
                failed = true;
            }
        }
        return failed ? 1 : 0;
    }

    private static string Apply(string client, string action, string proxy, string root)
    {
        var command = ResolveCommand(client);
        if (command is null)
            return "client_not_found";

        var existing = client == "codex" ? ReadCodex(command) : ReadClaude();
        var owns = existing is { } entry && IsOwned(entry, proxy, root);
        if (existing.HasValue && !owns)
            return "conflict";
        if (action == "status")
            return owns ? "installed" : "not_installed";
        if (action == "install" && owns || action == "uninstall" && !existing.HasValue)
            return owns ? "installed" : "not_installed";

        var arguments = (client, action) switch
        {
            ("claude", "install") => new[] { "mcp", "add", "--transport", "stdio", "--scope", "user",
                Name, "--", proxy, "--install-root", root },
            ("claude", "uninstall") => ["mcp", "remove", "--scope", "user", Name],
            ("codex", "install") => ["mcp", "add", Name, "--", proxy, "--install-root", root],
            _ => ["mcp", "remove", Name]
        };
        if (Invoke(command, arguments).ExitCode != 0)
            return "failed";
        var saved = client == "codex" ? ReadCodex(command) : ReadClaude();
        return action switch
        {
            "install" when saved is { } current && IsOwned(current, proxy, root) => "installed",
            "uninstall" when !saved.HasValue => "not_installed",
            _ => "failed"
        };
    }

    private static string? ResolveCommand(string name)
    {
        foreach (var part in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (!Path.IsPathFullyQualified(part.Trim('"'))) continue;
            var fullPath = Path.Combine(part.Trim('"'), name + ".exe");
            if (File.Exists(fullPath)) return fullPath;
        }
        return null;
    }

    private static JsonElement? ReadCodex(string command)
    {
        var result = Invoke(command, ["mcp", "list", "--json"]);
        if (result.ExitCode != 0)
            throw new InvalidOperationException("CODEX_CONFIG_READ_FAILED");
        using var document = JsonDocument.Parse(result.Output);
        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (item.GetProperty("name").GetString() != Name) continue;
            return item.TryGetProperty("transport", out var transport) && transport.ValueKind == JsonValueKind.Object
                ? transport.Clone() : item.Clone();
        }
        return null;
    }

    private static JsonElement? ReadClaude()
    {
        var settings = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        var path = Path.Combine(string.IsNullOrWhiteSpace(settings)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : settings, ".claude.json");
        if (!File.Exists(path)) return null;
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.TryGetProperty("mcpServers", out var servers) &&
            servers.TryGetProperty(Name, out var server) ? server.Clone() : null;
    }

    private static bool IsOwned(JsonElement server, string proxy, string root)
    {
        if (!server.TryGetProperty("command", out var executable) || executable.ValueKind != JsonValueKind.String ||
            !string.Equals(executable.GetString(), proxy, StringComparison.OrdinalIgnoreCase) ||
            !server.TryGetProperty("args", out var args) || args.ValueKind != JsonValueKind.Array ||
            args.GetArrayLength() != 2)
            return false;

        return args[0].ValueKind == JsonValueKind.String && args[0].GetString() == "--install-root" &&
            args[1].ValueKind == JsonValueKind.String &&
            string.Equals(args[1].GetString(), root, StringComparison.OrdinalIgnoreCase);
    }

    private static (int ExitCode, string Output) Invoke(string command, IReadOnlyList<string> args)
    {
        var info = new ProcessStartInfo(command)
        {
            CreateNoWindow = true, UseShellExecute = false,
            RedirectStandardError = true, RedirectStandardOutput = true
        };
        foreach (var argument in args) info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("CLIENT_START_FAILED");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30_000))
        {
            process.Kill();
            throw new TimeoutException("CLIENT_COMMAND_TIMEOUT");
        }
        _ = error.GetAwaiter().GetResult();
        return (process.ExitCode, output.GetAwaiter().GetResult());
    }
}
