using System.Diagnostics;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Yosuga.Core;

if (OperatingSystem.IsWindows() && args is ["--delegate", var target, .. var forwarded] &&
    target is "cli" or "tray")
{
    try
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));
        var name = target == "cli" ? "Yosuga.exe" : "Yosuga.Tray.exe";
        var launch = new ProcessStartInfo(Installation.ResolveApplication(root, name))
        {
            // CreateNoWindow で起動した子は呼び出し元の標準出力を使えず、CLI の結果が表示されない。
            UseShellExecute = false, CreateNoWindow = target == "tray"
        };
        launch.ArgumentList.Add(target == "cli" ? "--root" : "--install-root");
        launch.ArgumentList.Add(root);
        foreach (var arg in forwarded) launch.ArgumentList.Add(arg);
        using var child = Process.Start(launch) ?? throw new InvalidOperationException("APPLICATION_START_FAILED");
        if (target == "tray" && forwarded.Length == 0) return 0;
        await child.WaitForExitAsync();
        return child.ExitCode;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine(ex.Message);
        return 1;
    }
}

if (OperatingSystem.IsWindows() && args is [var setupStep] && setupStep is "--adopt-installed-version" or
    "--remove-program-versions" or "--register-startup" or "--unregister-startup")
{
    // Run by the installer; see Installation.AdoptInstalledVersion, Installation.RemoveProgramVersions and StartupTask.
    try
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));
        switch (setupStep)
        {
            case "--adopt-installed-version": Installation.AdoptInstalledVersion(root); break;
            case "--remove-program-versions": Installation.RemoveProgramVersions(root); break;
            case "--register-startup": StartupTask.Register(root); break;
            case "--unregister-startup": StartupTask.Unregister(); break;
        }
        return 0;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine(ex.Message);
        return 1;
    }
}

if (args is not ["--install-root", var path] || !OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("Usage: Yosuga.StdioProxy --install-root <path>");
    return 2;
}

try
{
    var proxy = new Proxy(Path.GetFullPath(path));
    var options = new McpServerOptions
    {
        ServerInfo = new Implementation { Name = "Yosuga", Version = typeof(Program).Assembly.GetName().Version!.ToString() },
        Handlers = new McpServerHandlers
        {
            ListToolsHandler = proxy.ListAsync,
            CallToolHandler = proxy.CallAsync
        }
    };
    await using var server = McpServer.Create(new StdioServerTransport("Yosuga"), options);
    await server.RunAsync();
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

internal sealed class Proxy(string root)
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        UseProxy = false,
        AllowAutoRedirect = false
    }) { Timeout = Timeout.InfiniteTimeSpan };

    public async ValueTask<ListToolsResult> ListAsync(RequestContext<ListToolsRequestParams> context,
        CancellationToken cancellation)
    {
        await using var client = await ConnectAsync(cancellation);
        var tools = await client.ListToolsAsync(cancellationToken: cancellation);
        return new ListToolsResult { Tools = tools.Select(t => t.ProtocolTool).ToArray() };
    }

    public async ValueTask<CallToolResult> CallAsync(RequestContext<CallToolRequestParams> context,
        CancellationToken cancellation)
    {
        McpClient client;
        try { client = await ConnectAsync(cancellation); }
        catch (Exception ex) when (!cancellation.IsCancellationRequested)
        {
            Console.Error.WriteLine(ex.GetType().Name);
            return Error("SERVER_NOT_RUNNING");
        }
        await using (client)
        {
            var request = context.Params!;
            var args = request.Arguments?.ToDictionary(pair => pair.Key, pair => (object?)pair.Value);
            try { return await client.CallToolAsync(request.Name, args, cancellationToken: cancellation); }
            catch (ModelContextProtocol.McpProtocolException) { throw; }
            catch (Exception ex) when (!cancellation.IsCancellationRequested)
            {
                Console.Error.WriteLine(ex.GetType().Name);
                return Error("OPERATION_OUTCOME_UNKNOWN");
            }
        }
    }

    private async Task<McpClient> ConnectAsync(CancellationToken cancellation)
    {
        // Launch coordination returns successfully when this installation's control pipe is ready.
        var exe = ResolveActiveServer();
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        info.ArgumentList.Add("--start");
        info.ArgumentList.Add(root);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("SERVER_START_FAILED");
        var output = process.StandardOutput.ReadToEndAsync(cancellation);
        var error = process.StandardError.ReadToEndAsync(cancellation);
        await process.WaitForExitAsync(cancellation);
        await output;
        var diagnostic = await error;
        if (process.ExitCode != 0)
            throw new InvalidOperationException(diagnostic.Trim());
        using var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "config", "settings.json")));
        var port = settings.RootElement.GetProperty("server").GetProperty("port").GetInt32();
        if (port is < 1 or > 65535)
            throw new InvalidOperationException("CONFIG_INVALID");

        return await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri($"http://127.0.0.1:{port}/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp,
            ConnectionTimeout = TimeSpan.FromSeconds(10)
        }, Http), cancellationToken: cancellation);
    }

    private string ResolveActiveServer()
    {
        var active = Installation.ResolveApplication(root, "Yosuga.exe");
        if (File.Exists(active) || Installation.ReadActiveVersion(root) is not null) return active;
        return Path.Combine(AppContext.BaseDirectory, "Yosuga.exe");
    }

    private static CallToolResult Error(string code)
    {
        var body = JsonSerializer.SerializeToElement(new { success = false, data = (object?)null,
            error = new { code, message = code } });
        return new CallToolResult { IsError = true, StructuredContent = body,
            Content = [new TextContentBlock { Text = body.GetRawText() }] };
    }
}
