using System.Runtime.Versioning;
using System.Xml.Linq;
using Xunit;
using Yosuga.Core;

namespace Yosuga.Server.Tests;

[SupportedOSPlatform("windows")]
public sealed class StartupTaskTests
{
    private const string Sid = "S-1-5-21-1-2-3-1001";

    [Fact]
    public void Definition_StartsTrayAtLogonOfThatUserOnly()
    {
        var task = StartupTask.Definition(@"C:\Users\a & b\Yosuga", Sid);

        Assert.Equal(Sid, Value(task, "LogonTrigger", "UserId"));
        Assert.Equal(Sid, Value(task, "Principal", "UserId"));
        Assert.Equal("InteractiveToken", Value(task, "Principal", "LogonType"));
        Assert.Equal("LeastPrivilege", Value(task, "Principal", "RunLevel"));
        // Read back from the serialized text: the folder name must survive XML escaping.
        var saved = XDocument.Parse(task.ToString());
        Assert.Equal(@"C:\Users\a & b\Yosuga\bin\Yosuga.StdioProxy.exe", Value(saved, "Exec", "Command"));
        Assert.Equal("--delegate tray", Value(saved, "Exec", "Arguments"));
        Assert.Contains(Sid, StartupTask.Name(Sid));
    }

    [Fact]
    public void Definition_StartsOnBatteryAndIsNeverStopped()
    {
        var task = StartupTask.Definition(@"C:\Yosuga", Sid);

        Assert.Equal("false", Value(task, "Settings", "DisallowStartIfOnBatteries"));
        Assert.Equal("false", Value(task, "Settings", "StopIfGoingOnBatteries"));
        Assert.Equal("PT0S", Value(task, "Settings", "ExecutionTimeLimit"));
    }

    private static string Value(XDocument task, string parent, string name) =>
        task.Descendants().Single(e => e.Name.LocalName == parent).Elements()
            .Single(e => e.Name.LocalName == name).Value;
}
