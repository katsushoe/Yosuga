using Xunit;
using Yosuga.Core;

namespace Yosuga.Server.Tests;

public sealed class VersionRetentionTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("yosuga-versions-").FullName;

    [Fact]
    public void Prune_AfterUpdate_KeepsCurrentAndPreviousOnly()
    {
        CreateVersions("1.0.0", "1.0.1", "1.0.2");

        var failures = VersionRetention.Prune(root, "1.0.2", "1.0.1");

        Assert.Empty(failures);
        Assert.Equal(["1.0.1", "1.0.2"], VersionNames());
    }

    [Fact]
    public void Prune_AfterRollback_RemovesFailedTargetSoItCanBeStagedAgain()
    {
        CreateVersions("1.0.0", "1.0.1");

        VersionRetention.Prune(root, "1.0.0", null);

        Assert.Equal(["1.0.0"], VersionNames());
    }

    [Fact]
    public void Prune_WhenEntriesAreNotVersions_LeavesThemAlone()
    {
        CreateVersions("1.0.0", "01.0.0", "bootstrap");
        File.WriteAllText(Path.Combine(root, "app", "Yosuga.exe"), "");

        VersionRetention.Prune(root, "1.0.0", null);

        Assert.Equal(["01.0.0", "1.0.0", "bootstrap"], VersionNames());
        Assert.True(File.Exists(Path.Combine(root, "app", "Yosuga.exe")));
    }

    [Fact]
    public void Prune_WhenProofsExist_DeletesOnlyDbReadyFiles()
    {
        var updates = Directory.CreateDirectory(Path.Combine(root, "updates")).FullName;
        File.WriteAllBytes(Path.Combine(updates, Guid.NewGuid().ToString("N") + ".db-ready"), [1]);
        File.WriteAllText(Path.Combine(updates, "keep.txt"), "");

        VersionRetention.Prune(root, "1.0.0", null);

        Assert.Equal(["keep.txt"], Directory.GetFiles(updates).Select(Path.GetFileName));
    }

    [Fact]
    public void Prune_WhenFileIsLocked_ReportsFailureAndContinues()
    {
        CreateVersions("1.0.0", "1.0.1", "1.0.2");
        var locked = Path.Combine(root, "app", "1.0.0", "Yosuga.exe");
        using (File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var failures = VersionRetention.Prune(root, "1.0.2", null);

            Assert.Single(failures);
        }
        Assert.DoesNotContain("1.0.1", VersionNames());
    }

    [Fact]
    public void Prune_WhenFoldersAreMissing_DoesNothing()
    {
        Assert.Empty(VersionRetention.Prune(root, "1.0.0", null));
    }

    private void CreateVersions(params string[] names)
    {
        foreach (var name in names)
        {
            var directory = Directory.CreateDirectory(Path.Combine(root, "app", name)).FullName;
            File.WriteAllText(Path.Combine(directory, "Yosuga.exe"), name);
        }
    }

    private string[] VersionNames() => Directory.GetDirectories(Path.Combine(root, "app"))
        .Select(path => Path.GetFileName(path)!).Order(StringComparer.Ordinal).ToArray();

    public void Dispose() => Directory.Delete(root, recursive: true);
}
