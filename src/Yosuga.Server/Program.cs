using Yosuga.Server.Control;

if (args is ["--check-update-db", var checkRoot, var expectedSchema] &&
    int.TryParse(expectedSchema, out var schema))
{
    try { Yosuga.Server.Persistence.InstallDatabase.VerifyReadOnly(checkRoot, schema); }
    catch (Exception exception)
    {
        Console.Error.WriteLine(exception.Message);
        Environment.ExitCode = 1;
    }
    return;
}

if (OperatingSystem.IsWindows() && args is ["--update-start", var updateRoot, var generation])
{
    try { InstalledServer.Run(updateRoot, generation); }
    catch (Exception exception)
    {
        Console.Error.WriteLine(exception.Message);
        Environment.ExitCode = 1;
    }
    return;
}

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
        // The launcher reads this record, because a server started without a console has no readable stderr.
        if (args[0] == "--install-root")
        {
            try { Yosuga.Core.StartFailure.Record(Path.GetFullPath(installRoot), exception); }
            catch (Exception recordError) { Console.Error.WriteLine(recordError.Message); }
        }
        Environment.ExitCode = 1;
    }
    return;
}

if (args.Length != 0 && args[0] is "server" or "mcp" or "backup" or "restore" or "update" or "--root")
{
    Environment.ExitCode = OperatingSystem.IsWindows() ? YosugaCli.Run(args) : 2;
    return;
}

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapGet("/healthz", () => TypedResults.Ok(new { status = "ok" }));
app.Run();

public partial class Program;
