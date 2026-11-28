using Yosuga.Server.Control;

if (args is [("--install-root" or "--start"), var installRoot])
{
    if (!OperatingSystem.IsWindows())
        throw new PlatformNotSupportedException("Installed mode requires Windows.");
    try
    {
        if (args[0] == "--start")
            ServerLauncher.Start(installRoot);
        else
            InstalledServer.Run(installRoot);
    }
    catch (Exception exception)
    {
        Console.Error.WriteLine(exception.Message);
        Environment.ExitCode = 1;
    }
    return;
}

if (args.Length != 0 && args[0] is "server" or "mcp" or "--root")
{
    Environment.ExitCode = OperatingSystem.IsWindows() ? YosugaCli.Run(args) : 2;
    return;
}

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapGet("/healthz", () => TypedResults.Ok(new { status = "ok" }));
app.Run();

public partial class Program;
