using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace Yosuga.Server.Control;

[SupportedOSPlatform("windows")]
internal static class YosugaCli
{
    public static int Run(string[] args)
    {
        string? root = null;
        if (args is ["--root", var specified, .. var command])
        {
            root = Path.GetFullPath(specified);
            args = command;
        }

        try
        {
            root ??= FindInstallRoot();
            if (args is ["server", var verb])
                return RunServer(root, verb);
            if (args is ["mcp", .. var mcp])
                return McpRegistration.Run(root, mcp);
            Console.Error.WriteLine("Usage: yosuga [--root <path>] server <start|stop|restart|pause|resume|status>");
            Console.Error.WriteLine("       yosuga [--root <path>] mcp <install|uninstall> <claude|codex|all>");
            Console.Error.WriteLine("       yosuga [--root <path>] mcp status");
            return 2;
        }
        catch (TimeoutException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 4;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return ex.Message is "INSTALLATION_CONFLICT" or "UPDATE_IN_PROGRESS" or "SERVER_STOPPING" ? 6 : 1;
        }
    }

    private static string FindInstallRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        if (directory.Parent?.Name.Equals("app", StringComparison.OrdinalIgnoreCase) == true)
            return directory.Parent.Parent!.FullName;
        if (directory.Name.Equals("app", StringComparison.OrdinalIgnoreCase) ||
            directory.Name.Equals("bin", StringComparison.OrdinalIgnoreCase))
            return directory.Parent!.FullName;
        throw new ArgumentException("Specify --root when running from the build directory.");
    }

    private static int RunServer(string root, string verb)
    {
        if (verb is not ("start" or "stop" or "restart" or "pause" or "resume" or "status"))
            return 2;
        var response = Send(root, verb is "start" or "restart" ? "status" : verb);
        if (response is null)
        {
            if (verb == "start")
            {
                ServerLauncher.Start(root);
                return 0;
            }
            return verb == "stop" ? 0 : 3;
        }
        var result = response.Value;
        if (!result.GetProperty("success").GetBoolean())
        {
            Console.Error.WriteLine(result.GetProperty("error").GetProperty("code").GetString());
            return 6;
        }
        var state = result.GetProperty("data").GetProperty("state").GetString();
        if (state == "Stopping" && verb is "start" or "restart")
            return 6;
        if (verb == "start" && state != "Starting")
            return 5;
        if (verb == "start")
        {
            ServerLauncher.Start(root);
            return 0;
        }
        if (verb == "restart")
        {
            var stop = Send(root, "stop");
            if (stop?.GetProperty("success").GetBoolean() != true)
                return 6;
            using var user = WindowsIdentity.GetCurrent();
            using var mutex = InstalledServer.CreateUserMutex("Server", user.User!);
            try { mutex.WaitOne(); }
            catch (AbandonedMutexException) { }
            mutex.ReleaseMutex();
            ServerLauncher.Start(root);
            return 0;
        }
        Console.WriteLine(result.GetRawText());
        return 0;
    }

    private static JsonElement? Send(string root, string command)
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var pipe = new NamedPipeClientStream(".", ControlPipe.Name(identity.User!.Value),
            PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try { pipe.Connect(500); }
        catch (TimeoutException) { return null; }
        var path = Path.Combine(root, "config", "install-state.json");
        if (!File.Exists(path)) throw new InvalidOperationException("INSTALLATION_CONFLICT");
        using var state = JsonDocument.Parse(File.ReadAllText(path));
        var id = Guid.NewGuid().ToString();
        using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true);
        using var reader = new StreamReader(pipe, leaveOpen: true);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var request = JsonSerializer.Serialize(new { request_id = id,
            install_id = state.RootElement.GetProperty("install_id").GetString(), command });
        try
        {
            writer.WriteLineAsync(request.AsMemory(), timeout.Token).GetAwaiter().GetResult();
            writer.FlushAsync(timeout.Token).GetAwaiter().GetResult();
            var response = reader.ReadLineAsync(timeout.Token).GetAwaiter().GetResult()
                ?? throw new IOException("No server response.");
            using var document = JsonDocument.Parse(response);
            if (document.RootElement.GetProperty("request_id").GetString() != id)
                throw new IOException("Mismatched server response.");
            return document.RootElement.Clone();
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            throw new TimeoutException("SERVER_CONTROL_TIMEOUT");
        }
    }
}
