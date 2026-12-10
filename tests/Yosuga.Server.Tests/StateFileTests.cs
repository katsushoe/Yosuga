using System.Text.Json.Nodes;
using Xunit;
using Yosuga.Core;

namespace Yosuga.Server.Tests;

public sealed class StateFileTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("yosuga-state-").FullName;

    private string StatePath => Path.Combine(root, "config", "install-state.json");

    [Fact]
    public void Write_WhenReaderHoldsFileBriefly_ReplacesAfterReaderCloses()
    {
        StateFile.Write(StatePath, new JsonObject { ["initialization_state"] = "Initializing" });
        // The launcher reads the state the way File.ReadAllText does: sharing read but not delete.
        var reader = new FileStream(StatePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        // A dedicated thread, so that a busy thread pool (parallel tests) cannot delay the release past the wait.
        var release = new Thread(() => { Thread.Sleep(300); reader.Dispose(); }) { IsBackground = true };
        release.Start();

        StateFile.Write(StatePath, new JsonObject { ["initialization_state"] = "Initialized" }, TimeSpan.FromSeconds(30));

        release.Join();
        Assert.Equal("Initialized", JsonNode.Parse(File.ReadAllText(StatePath))!["initialization_state"]!.GetValue<string>());
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(StatePath)!));
    }

    [Fact]
    public void Write_WhenReaderNeverCloses_FailsAfterWaitAndKeepsOldState()
    {
        StateFile.Write(StatePath, new JsonObject { ["stage"] = "Idle" });
        using (new FileStream(StatePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.ThrowsAny<Exception>(() =>
                StateFile.Write(StatePath, new JsonObject { ["stage"] = "Failed" }, TimeSpan.FromMilliseconds(200)));
        }

        Assert.Equal("Idle", JsonNode.Parse(File.ReadAllText(StatePath))!["stage"]!.GetValue<string>());
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(StatePath)!));
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}
