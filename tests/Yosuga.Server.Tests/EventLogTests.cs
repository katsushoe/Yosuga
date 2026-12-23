using Xunit;
using Yosuga.Core;

namespace Yosuga.Server.Tests;

public sealed class EventLogTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("yosuga-events-").FullName;

    [Fact]
    public void Entries_AreAppendedToTheComponentLogThatRetentionCovers()
    {
        EventLog.Info(root, "server", "Server started: pid 1");
        EventLog.Error(root, "server", new InvalidOperationException("PORT_IN_USE"));

        var file = Assert.Single(Directory.GetFiles(Path.Combine(root, "logs"), "server-*.log"));
        var lines = File.ReadAllLines(file);
        Assert.EndsWith(" [I] Server started: pid 1", lines[0]);
        Assert.Contains(" [E] System.InvalidOperationException: PORT_IN_USE", lines[1]);
        Assert.Equal(1, LogRetention.DeleteExpired(Path.Combine(root, "logs"), DateTime.UtcNow.AddDays(31)));
    }

    [Fact]
    public void Info_WhenLogCannotBeWritten_DoesNotThrow()
    {
        File.WriteAllText(Path.Combine(root, "logs"), "");

        EventLog.Info(root, "tray", "Tray started");
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}
