using Yosuga.Server.Control;

if (args is ["--install-root", var installRoot])
{
    if (!OperatingSystem.IsWindows())
        throw new PlatformNotSupportedException("Installed mode requires Windows.");
    try
    {
        InstalledServer.Run(installRoot);
    }
    catch (Exception exception)
    {
        Console.Error.WriteLine(exception.Message);
        Environment.ExitCode = 1;
    }
    return;
}

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapGet("/healthz", () => TypedResults.Ok(new { status = "ok" }));
app.Run();

public partial class Program;
