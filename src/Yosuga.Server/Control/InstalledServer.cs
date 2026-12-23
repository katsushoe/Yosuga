using System.Net;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Yosuga.Server.Api;
using Yosuga.Server.Persistence;

namespace Yosuga.Server.Control;

[SupportedOSPlatform("windows")]
internal static class InstalledServer
{
    public static void Run(string root, string? generation = null)
    {
        var installRoot = Path.GetFullPath(root);
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User ?? throw new InvalidOperationException("WINDOWS_IDENTITY_MISSING");
        using var mutex = CreateUserMutex("Server", sid);
        try
        {
            if (!mutex.WaitOne(0))
                throw new InvalidOperationException("SERVER_ALREADY_RUNNING");
        }
        catch (AbandonedMutexException)
        {
            // The current thread now owns the mutex.
        }

        try
        {
            RunOwned(installRoot, sid.Value, generation);
        }
        catch (Exception error)
        {
            Yosuga.Core.EventLog.Error(installRoot, "server", error);
            throw;
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    internal static Mutex CreateUserMutex(string purpose, SecurityIdentifier sid)
    {
        var security = new MutexSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new MutexAccessRule(sid, MutexRights.FullControl, AccessControlType.Allow));
        return MutexAcl.Create(false, $@"Global\Yosuga.{purpose}.{sid.Value}", out _, security);
    }

    private static void RunOwned(string installRoot, string sid, string? generation)
    {
        var port = ReadPort(installRoot);
        var authority = $"127.0.0.1:{port}";
        var database = new YosugaDatabase(Path.Combine(installRoot, "data", "yosuga.db"));
        var installId = InstallDatabase.Initialize(installRoot, database, generation);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory, WebRootPath = "webui"
        });
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, port));
        builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = Timeout.InfiniteTimeSpan);
        builder.Services.AddSingleton(database);
        builder.Services.AddSingleton<ServerLifecycle>();
        builder.Services.AddYosugaApi();
        builder.Services.AddHostedService(services => new ControlPipe(ControlPipe.Name(sid), installId,
            services.GetRequiredService<ServerLifecycle>(), services.GetRequiredService<IHostApplicationLifetime>(),
            services.GetRequiredService<ILogger<ControlPipe>>()));

        var app = builder.Build();
        var lifecycle = app.Services.GetRequiredService<ServerLifecycle>();
        app.Lifetime.ApplicationStarted.Register(() =>
        {
            lifecycle.Start();
            Log($"Server started: version {typeof(InstalledServer).Assembly.GetName().Version}, pid {Environment.ProcessId}, port {port}");
        });
        app.Lifetime.ApplicationStopping.Register(() =>
        {
            // The stop command has already moved the lifecycle to Stopping; Ctrl+C and Windows signals have not.
            var reason = lifecycle.State == ServerState.Stopping ? "stop command" : "signal from Windows or the console";
            _ = lifecycle.StopAsync();
            Log($"Server stopping: pid {Environment.ProcessId}, reason: {reason}");
        });
        app.Lifetime.ApplicationStopped.Register(() =>
        {
            lifecycle.MarkStopped();
            Log($"Server stopped: pid {Environment.ProcessId}");
        });
        void Log(string text) => Yosuga.Core.EventLog.Info(installRoot, "server", text);
        app.Use(async (context, next) =>
        {
            if (context.Request.Host.Value != authority ||
                context.Request.Headers.TryGetValue("Origin", out var origin) &&
                (origin.Count != 1 || origin[0] != $"http://{authority}"))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            if (context.Request.Path.StartsWithSegments("/mcp"))
            {
                await next(context);
                return;
            }
            using var lease = lifecycle.TryEnter(isMcp: false);
            if (lease is null)
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return;
            }
            await next(context);
        });
        app.UseYosugaWebUi();
        app.MapGet("/healthz", () => TypedResults.Ok(new { status = "ok" }));
        app.MapYosugaApi();
        PortBinding.Run(app);
    }

    /// <summary>Validates settings.json before a launch so that callers get CONFIG_INVALID instead of SERVER_START_FAILED.</summary>
    internal static void ValidateSettings(string root)
    {
        if (!File.Exists(Path.Combine(root, "config", "settings.json"))) return;
        try { ReadPort(root); }
        catch (JsonException) { throw new InvalidOperationException("CONFIG_INVALID"); }
    }

    private static int ReadPort(string root)
    {
        const int defaultPort = 18765;
        var path = Path.Combine(root, "config", "settings.json");
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            JsonSerializer.Serialize(file, new { server = new { port = defaultPort } });
            return defaultPort;
        }
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("server", out var server) ||
            server.ValueKind != JsonValueKind.Object ||
            !server.TryGetProperty("port", out var port) || port.ValueKind != JsonValueKind.Number ||
            !port.TryGetInt32(out var value) || value is < 1 or > 65535)
            throw new InvalidOperationException("CONFIG_INVALID");
        return value;
    }
}
