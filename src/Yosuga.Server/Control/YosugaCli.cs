using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text.Json;
using Yosuga.Core;
using Yosuga.Server.Persistence;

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
            if (args is ["server", "stop-wait"])
                return StopAndWait(root);
            if (args is ["server", var verb])
                return RunServer(root, verb);
            if (args is ["mcp", .. var mcp])
                return McpRegistration.Run(root, mcp);
            if (args is ["backup", var folder])
                return Backup(root, Path.GetFullPath(folder));
            if (args is ["restore", var file])
                return Restore(root, Path.GetFullPath(file));
            if (args is ["update", "recover"])
                return Recover(root);
            Console.Error.WriteLine("Usage: yosuga [--root <path>] server <start|stop|restart|pause|resume|status>");
            Console.Error.WriteLine("       yosuga [--root <path>] mcp <install|uninstall> <claude|codex|all>");
            Console.Error.WriteLine("       yosuga [--root <path>] mcp status");
            Console.Error.WriteLine("       yosuga [--root <path>] backup <folder>     (server must be stopped)");
            Console.Error.WriteLine("       yosuga [--root <path>] restore <file.db>   (server must be stopped; starts it afterwards)");
            Console.Error.WriteLine("       yosuga [--root <path>] update recover      (after a failed update; starts the server afterwards)");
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
            return ex.Message is "INSTALLATION_CONFLICT" or "UPDATE_IN_PROGRESS" or
                "UPDATE_RECOVERY_REQUIRED" or "SERVER_STOPPING" or "SERVER_RUNNING" or "UPDATE_NOT_FAILED" ? 6 : 1;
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
        if (verb is "start" or "restart") ServerLauncher.CheckCanStart(root);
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

    private static int Backup(string root, string folder)
    {
        var result = WhileStopped(() => DatabaseMaintenance.Backup(root, folder, DateTimeOffset.UtcNow));
        Console.WriteLine(JsonSerializer.Serialize(result, OutputOptions));
        return 0;
    }

    private static int Restore(string root, string file)
    {
        var result = WhileStopped(() =>
            DatabaseMaintenance.Restore(root, file, InstallDatabase.GetInstalledVersion(root), DateTimeOffset.UtcNow));
        // 退避先を先に示す。続く起動が失敗しても元のDBの場所は利用者に残る。
        Console.WriteLine(JsonSerializer.Serialize(result, OutputOptions));
        ServerLauncher.Start(root);
        return 0;
    }

    /// <summary>更新失敗（Failed）の状態から、現在のDBを検査して復旧し、サーバーを起動する。</summary>
    private static int Recover(string root)
    {
        var result = WhileStopped(() => DatabaseMaintenance.Recover(root, InstallDatabase.GetInstalledVersion(root)));
        Console.WriteLine(JsonSerializer.Serialize(result, OutputOptions));
        ServerLauncher.Start(root);
        return 0;
    }

    private static readonly JsonSerializerOptions OutputOptions =
        new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    /// <summary>
    /// 起動要求を止めたうえでサーバーが動いていないことを確かめ、その間だけ <paramref name="operation"/> を行う。
    /// 動いていれば SERVER_RUNNING（利用者が先に <c>yosuga server stop</c> する）。
    /// </summary>
    private static T WhileStopped<T>(Func<T> operation)
    {
        using var user = WindowsIdentity.GetCurrent();
        using var launcher = InstalledServer.CreateUserMutex("Launch", user.User!);
        using var server = InstalledServer.CreateUserMutex("Server", user.User!);
        try
        {
            if (!launcher.WaitOne(TimeSpan.FromSeconds(60))) throw new TimeoutException("SERVER_START_TIMEOUT");
        }
        catch (AbandonedMutexException) { }
        try
        {
            bool stopped;
            try { stopped = server.WaitOne(0); }
            catch (AbandonedMutexException) { stopped = true; }
            if (!stopped) throw new InvalidOperationException("SERVER_RUNNING");
            try { return operation(); }
            finally { server.ReleaseMutex(); }
        }
        finally { launcher.ReleaseMutex(); }
    }

    private static int StopAndWait(string root)
    {
        using var user = WindowsIdentity.GetCurrent();
        using var launcher = InstalledServer.CreateUserMutex("Launch", user.User!);
        using var server = InstalledServer.CreateUserMutex("Server", user.User!);
        try { launcher.WaitOne(); }
        catch (AbandonedMutexException) { }
        try
        {
            while (true)
            {
                var reply = Send(root, "stop");
                if (reply is { } result)
                {
                    if (!result.GetProperty("success").GetBoolean()) return 6;
                    try { server.WaitOne(); }
                    catch (AbandonedMutexException) { }
                    server.ReleaseMutex();
                    return 0;
                }
                try
                {
                    if (!server.WaitOne(0)) continue;
                }
                catch (AbandonedMutexException) { }
                server.ReleaseMutex();
                return 0;
            }
        }
        finally { launcher.ReleaseMutex(); }
    }

    private static JsonElement? Send(string root, string command)
    {
        // A cold CLI process on a busy machine can take seconds to send and read one line; the server answers
        // in milliseconds and keeps each connection open for 30 seconds.
        return ControlClient.SendAsync(root, command, TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
    }
}
