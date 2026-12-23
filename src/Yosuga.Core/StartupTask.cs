using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;

namespace Yosuga.Core;

/// <summary>
/// Starts the Tray at sign-in through a per-user Task Scheduler logon task. The Run registry key and the Startup
/// folder are processed by Explorer, so nothing there starts when Explorer fails during sign-in.
/// </summary>
[SupportedOSPlatform("windows")]
public static class StartupTask
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    /// <summary>Task names are shared by every user of the PC, so the name carries the user's SID.</summary>
    public static string Name(string sid) => "Yosuga-" + sid;

    public static XDocument Definition(string root, string sid)
    {
        var bin = Path.Combine(root, "bin");
        return new XDocument(new XDeclaration("1.0", "UTF-16", null),
            new XElement(Ns + "Task", new XAttribute("version", "1.2"),
                new XElement(Ns + "RegistrationInfo",
                    new XElement(Ns + "Description", "Starts Yosuga when the user signs in.")),
                new XElement(Ns + "Triggers",
                    new XElement(Ns + "LogonTrigger", new XElement(Ns + "UserId", sid))),
                new XElement(Ns + "Principals",
                    new XElement(Ns + "Principal", new XAttribute("id", "Author"),
                        new XElement(Ns + "UserId", sid),
                        new XElement(Ns + "LogonType", "InteractiveToken"),
                        new XElement(Ns + "RunLevel", "LeastPrivilege"))),
                // The defaults skip the start on battery power, stop the task after 72 hours and lower its priority.
                new XElement(Ns + "Settings",
                    new XElement(Ns + "MultipleInstancesPolicy", "IgnoreNew"),
                    new XElement(Ns + "DisallowStartIfOnBatteries", "false"),
                    new XElement(Ns + "StopIfGoingOnBatteries", "false"),
                    new XElement(Ns + "ExecutionTimeLimit", "PT0S"),
                    new XElement(Ns + "Priority", "4")),
                new XElement(Ns + "Actions", new XAttribute("Context", "Author"),
                    new XElement(Ns + "Exec",
                        new XElement(Ns + "Command", Path.Combine(bin, "Yosuga.StdioProxy.exe")),
                        new XElement(Ns + "Arguments", "--delegate tray"),
                        new XElement(Ns + "WorkingDirectory", bin)))));
    }

    /// <summary>Creates the task, or replaces the one of an earlier installation. Needs no administrator rights.</summary>
    public static void Register(string root)
    {
        var sid = CurrentSid();
        var file = Path.Combine(Path.GetTempPath(), $"yosuga-task-{Guid.NewGuid():N}.xml");
        try
        {
            using (var writer = new StreamWriter(file, false, Encoding.Unicode)) Definition(root, sid).Save(writer);
            var (code, error) = Schtasks("/Create", "/TN", Name(sid), "/XML", file, "/F");
            if (code != 0) throw new InvalidOperationException("STARTUP_TASK_FAILED: " + error);
        }
        finally { File.Delete(file); }
    }

    /// <summary>Removes the task; does nothing when it does not exist.</summary>
    public static void Unregister()
    {
        var name = Name(CurrentSid());
        if (Schtasks("/Query", "/TN", name).Code != 0) return;
        var (code, error) = Schtasks("/Delete", "/TN", name, "/F");
        if (code != 0) throw new InvalidOperationException("STARTUP_TASK_FAILED: " + error);
    }

    private static string CurrentSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value ?? throw new InvalidOperationException("WINDOWS_IDENTITY_MISSING");
    }

    private static (int Code, string Error) Schtasks(params string[] arguments)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("STARTUP_TASK_FAILED");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEnd();
        output.Wait();
        process.WaitForExit();
        return (process.ExitCode, error.Trim());
    }
}
