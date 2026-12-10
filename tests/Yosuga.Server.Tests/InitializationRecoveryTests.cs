using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Xunit;
using Yosuga.Server.Persistence;

namespace Yosuga.Server.Tests;

/// <summary>SPEC L05: interrupted initialization never replaces a DB and resumes only with a matching one.</summary>
public sealed class InitializationRecoveryTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("yosuga-init-").FullName;
    private string StatePath => Path.Combine(root, "config", "install-state.json");
    private YosugaDatabase Database => new(Path.Combine(root, "data", "yosuga.db"));

    [Fact]
    public void CrashAfterDatabaseCommitBeforeStateUpdate_ResumesWithMatchingDatabase()
    {
        var installId = InstallDatabase.Initialize(root, Database);
        SetState("initialization_state", "Initializing");

        Assert.Equal(installId, InstallDatabase.Initialize(root, Database));
        Assert.Equal("Initialized", State()["initialization_state"]!.GetValue<string>());
    }

    [Fact]
    public void InitializingStateWithAnotherDatabase_StopsWithoutReplacingIt()
    {
        InstallDatabase.Initialize(root, Database);
        SetState("initialization_state", "Initializing");
        SetState("database_instance_id", Guid.NewGuid().ToString());
        var before = File.ReadAllBytes(Database.Path);

        Assert.Equal("DATABASE_STATE_MISMATCH",
            Assert.Throws<InvalidOperationException>(() => InstallDatabase.Initialize(root, Database)).Message);
        SqliteConnection.ClearAllPools();
        Assert.Equal(before, File.ReadAllBytes(Database.Path));
        Assert.Equal("Initializing", State()["initialization_state"]!.GetValue<string>());
    }

    [Fact]
    public void CrashBeforeMetadataCommit_LeavesUnidentifiedDatabaseAndStops()
    {
        InstallDatabase.Initialize(root, Database);
        SetState("initialization_state", "Initializing");
        SqliteConnection.ClearAllPools();
        using (var connection = new SqliteConnection($"Data Source={Database.Path};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM DatabaseInfo";
            command.ExecuteNonQuery();
        }

        Assert.Equal("DATABASE_STATE_MISMATCH",
            Assert.Throws<InvalidOperationException>(() => InstallDatabase.Initialize(root, Database)).Message);
        Assert.True(File.Exists(Database.Path));
    }

    [Fact]
    public void InitializingStateWithMissingDatabase_DoesNotRecreateIt()
    {
        InstallDatabase.Initialize(root, Database);
        SetState("initialization_state", "Initializing");
        SqliteConnection.ClearAllPools();
        File.Delete(Database.Path);

        Assert.Equal("DATABASE_MISSING",
            Assert.Throws<InvalidOperationException>(() => InstallDatabase.Initialize(root, Database)).Message);
        Assert.False(File.Exists(Database.Path));
    }

    [Fact]
    public void ExistingDatabaseWithoutState_IsNotOverwritten()
    {
        InstallDatabase.Initialize(root, Database);
        SqliteConnection.ClearAllPools();
        File.Delete(StatePath);
        var before = File.ReadAllBytes(Database.Path);

        Assert.Equal("DATABASE_STATE_MISMATCH",
            Assert.Throws<InvalidOperationException>(() => InstallDatabase.Initialize(root, Database)).Message);
        Assert.Equal(before, File.ReadAllBytes(Database.Path));
    }

    private JsonObject State() => JsonNode.Parse(File.ReadAllText(StatePath))!.AsObject();

    private void SetState(string key, string value)
    {
        var state = State();
        state[key] = value;
        File.WriteAllText(StatePath, state.ToJsonString());
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(root, recursive: true);
    }
}
