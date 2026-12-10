using System.Text.Json.Nodes;
using Xunit;
using Yosuga.Core;

namespace Yosuga.Server.Tests;

public sealed class AdoptInstalledVersionTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("yosuga-adopt-").FullName;

    [Fact]
    public void Reinstall_WhenKeptStateNamesRemovedVersion_PointsAtInstalledVersion()
    {
        Install("1.0.0.0");
        WriteState("1.0.1.0", "1.0.0.0", """{"stage":"Staged","target_version":"1.0.2.0"}""");

        Assert.True(Installation.AdoptInstalledVersion(root));

        var state = ReadState();
        Assert.Equal("1.0.0.0", state["current_version"]!.GetValue<string>());
        Assert.Null(state["previous_version"]);
        Assert.Equal("""{"stage":"Idle"}""", state["update"]!.ToJsonString());
        Assert.Equal("keep", state["install_id"]!.GetValue<string>());
        Assert.Equal(Path.Combine(root, "app", "1.0.0.0", "Yosuga.exe"), Installation.ResolveApplication(root, "Yosuga.exe"));
    }

    [Fact]
    public void Reinstall_WhenKeptVersionStillExists_LeavesStateAlone()
    {
        Install("1.0.0.0");
        Directory.CreateDirectory(Path.Combine(root, "app", "1.0.1.0"));
        WriteState("1.0.1.0", "1.0.0.0", """{"stage":"Idle"}""");
        var before = File.ReadAllText(Installation.StatePath(root));

        Assert.False(Installation.AdoptInstalledVersion(root));

        Assert.Equal(before, File.ReadAllText(Installation.StatePath(root)));
    }

    [Fact]
    public void Reinstall_DuringUnfinishedUpdate_LeavesStateForRecovery()
    {
        Install("1.0.0.0");
        WriteState("1.0.1.0", "1.0.0.0", """{"stage":"Switching"}""");
        var before = File.ReadAllText(Installation.StatePath(root));

        Assert.False(Installation.AdoptInstalledVersion(root));

        Assert.Equal(before, File.ReadAllText(Installation.StatePath(root)));
    }

    [Fact]
    public void FirstInstall_WithoutState_DoesNothing()
    {
        Install("1.0.0.0");

        Assert.False(Installation.AdoptInstalledVersion(root));
        Assert.False(File.Exists(Installation.StatePath(root)));
    }

    private void Install(string version)
    {
        Directory.CreateDirectory(Path.Combine(root, "app", version));
        Directory.CreateDirectory(Path.Combine(root, "bin"));
        File.WriteAllText(Path.Combine(root, "bin", "initial-version.txt"), version);
    }

    private void WriteState(string current, string previous, string update)
    {
        Directory.CreateDirectory(Path.Combine(root, "config"));
        File.WriteAllText(Installation.StatePath(root), $$"""
            {"install_id":"keep","database_instance_id":"keep","initialization_state":"Initialized",
             "current_version":"{{current}}","previous_version":"{{previous}}","update":{{update}}}
            """);
    }

    private JsonObject ReadState() => (JsonObject)JsonNode.Parse(File.ReadAllText(Installation.StatePath(root)))!;

    public void Dispose() => Directory.Delete(root, recursive: true);
}
