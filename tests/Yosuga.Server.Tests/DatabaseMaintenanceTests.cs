using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Xunit;
using Yosuga.Server.Persistence;

namespace Yosuga.Server.Tests;

public sealed class DatabaseMaintenanceTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 8, 1, 2, 3, TimeSpan.Zero);
    private readonly string temp = Directory.CreateTempSubdirectory("yosuga-maintenance-").FullName;
    private string RootA => Path.Combine(temp, "a");
    private string RootB => Path.Combine(temp, "b");
    private string Backups => Path.Combine(temp, "backups");

    [Fact]
    public void Backup_WhenDatabaseHasRecords_WritesCheckedSelfContainedCopy()
    {
        var store = new RecordStore(Create(RootA));
        var collection = store.CreateCollection("Books");
        store.CreateRecords(collection, [Empty(), Empty()]);

        var result = DatabaseMaintenance.Backup(RootA, Backups, T0);

        Assert.Equal(Path.Combine(Backups, "yosuga-20261208T010203Z.db"), result.Path);
        Assert.Equal((1L, 2L), (result.Collections, result.Records));
        Assert.Equal(InstanceId(RootA), result.InstanceId);
        Assert.Equal(["yosuga-20261208T010203Z.db"], Directory.GetFiles(Backups).Select(Path.GetFileName));
    }

    [Fact]
    public void Backup_WhenSameSecondTwice_RefusesToOverwrite()
    {
        Create(RootA);
        DatabaseMaintenance.Backup(RootA, Backups, T0);

        Assert.Equal("BACKUP_ALREADY_EXISTS",
            Assert.Throws<IOException>(() => DatabaseMaintenance.Backup(RootA, Backups, T0)).Message);
    }

    [Fact]
    public void Restore_SameLineage_RevertsDataAndKeepsState()
    {
        var store = new RecordStore(Create(RootA));
        var collection = store.CreateCollection("Books");
        store.CreateRecords(collection, [Empty()]);
        var backup = DatabaseMaintenance.Backup(RootA, Backups, T0).Path;
        store.CreateRecords(collection, [Empty(), Empty()]);
        var stateBefore = File.ReadAllText(StatePath(RootA));

        var result = DatabaseMaintenance.Restore(RootA, backup, "1.0.0", T0.AddHours(1));

        Assert.True(result.SameLineage);
        Assert.Equal(1L, result.Records);
        Assert.Equal(stateBefore, File.ReadAllText(StatePath(RootA)));
        Assert.True(File.Exists(Path.Combine(result.SetAside!, "yosuga.db")));
        Assert.True(File.Exists(Path.Combine(result.SetAside!, "install-state.json")));
        InstallDatabase.Initialize(RootA, Database(RootA));
        Assert.Single(new RecordStore(Database(RootA)).Search(collection).Items);
    }

    [Fact]
    public void Restore_OtherLineage_AlignsStateSoServerCanStart()
    {
        var store = new RecordStore(Create(RootA));
        var collection = store.CreateCollection("Old PC");
        var backup = DatabaseMaintenance.Backup(RootA, Backups, T0).Path;
        Create(RootB);
        var installId = State(RootB)["install_id"]!.GetValue<string>();

        var result = DatabaseMaintenance.Restore(RootB, backup, "1.0.0", T0);

        Assert.False(result.SameLineage);
        Assert.Equal(InstanceId(RootA), State(RootB)["database_instance_id"]!.GetValue<string>());
        Assert.Equal(installId, State(RootB)["install_id"]!.GetValue<string>());
        InstallDatabase.Initialize(RootB, Database(RootB));
        Assert.Equal(collection, new RecordStore(Database(RootB)).ListCollections().Single().Id);
    }

    [Fact]
    public void Restore_WhenDatabaseMissing_PlacesBackup()
    {
        Create(RootA);
        var backup = DatabaseMaintenance.Backup(RootA, Backups, T0).Path;
        File.Delete(Database(RootA).Path);

        DatabaseMaintenance.Restore(RootA, backup, "1.0.0", T0);

        InstallDatabase.Initialize(RootA, Database(RootA));
    }

    [Fact]
    public void Restore_WhenStateMissing_CreatesInitializedState()
    {
        Create(RootA);
        var backup = DatabaseMaintenance.Backup(RootA, Backups, T0).Path;
        Directory.CreateDirectory(Path.Combine(RootB, "data"));

        DatabaseMaintenance.Restore(RootB, backup, "1.0.3", T0);

        var state = State(RootB);
        Assert.Equal("Initialized", state["initialization_state"]!.GetValue<string>());
        Assert.Equal("1.0.3", state["current_version"]!.GetValue<string>());
        Assert.Equal("Idle", state["update"]!["stage"]!.GetValue<string>());
        InstallDatabase.Initialize(RootB, Database(RootB));
    }

    [Fact]
    public void Restore_WhenSourceIsNotDatabase_LeavesCurrentDatabase()
    {
        Create(RootA);
        var bogus = Path.Combine(temp, "bogus.db");
        File.WriteAllText(bogus, "not a database");
        var before = File.ReadAllBytes(Database(RootA).Path);

        Assert.Equal("RESTORE_SOURCE_INVALID", Assert.Throws<InvalidDataException>(() =>
            DatabaseMaintenance.Restore(RootA, bogus, "1.0.0", T0)).Message);
        Assert.Equal(before, File.ReadAllBytes(Database(RootA).Path));
        Assert.Empty(Directory.GetDirectories(Path.Combine(RootA, "data")));
        Assert.Empty(Directory.GetFiles(Path.Combine(RootA, "data"), "*.tmp"));
    }

    [Fact]
    public void Restore_WhenBackupHasUnknownMigration_RefusesNewerSchema()
    {
        Create(RootA);
        var backup = DatabaseMaintenance.Backup(RootA, Backups, T0).Path;
        using (var connection = new SqliteConnection($"Data Source={backup};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO __EFMigrationsHistory VALUES ('99991231000000_Future', '99.0')";
            command.ExecuteNonQuery();
        }

        Assert.Equal("RESTORE_SCHEMA_NEWER", Assert.Throws<InvalidDataException>(() =>
            DatabaseMaintenance.Restore(RootA, backup, "1.0.0", T0)).Message);
    }

    [Fact]
    public void Restore_WhenUpdateInProgress_Refuses()
    {
        Create(RootA);
        var backup = DatabaseMaintenance.Backup(RootA, Backups, T0).Path;
        var state = State(RootA);
        state["update"] = new JsonObject { ["stage"] = "Starting" };
        File.WriteAllText(StatePath(RootA), state.ToJsonString());

        Assert.Equal("UPDATE_IN_PROGRESS", Assert.Throws<InvalidOperationException>(() =>
            DatabaseMaintenance.Restore(RootA, backup, "1.0.0", T0)).Message);
    }

    [Fact]
    public void Restore_WhenUpdateFailed_RestoresAndReturnsToIdle()
    {
        var store = new RecordStore(Create(RootA));
        var collection = store.CreateCollection("Books");
        var backup = DatabaseMaintenance.Backup(RootA, Backups, T0).Path;
        store.CreateRecords(collection, [Empty()]);
        SetFailed(RootA);

        var result = DatabaseMaintenance.Restore(RootA, backup, null, T0);

        Assert.True(result.SameLineage);
        Assert.Equal("Idle", Stage(RootA));
        InstallDatabase.Initialize(RootA, Database(RootA));
        Assert.Empty(new RecordStore(Database(RootA)).Search(collection).Items);
    }

    [Fact]
    public void Restore_WhenUpdateLockHeld_Refuses()
    {
        Create(RootA);
        var backup = DatabaseMaintenance.Backup(RootA, Backups, T0).Path;
        using var held = File.Open(Path.Combine(RootA, "config", "update.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);

        Assert.Equal("UPDATE_IN_PROGRESS", Assert.Throws<InvalidOperationException>(() =>
            DatabaseMaintenance.Restore(RootA, backup, null, T0)).Message);
    }

    [Fact]
    public void Recover_WhenUpdateFailedAndDatabaseValid_KeepsDataAndReturnsToIdle()
    {
        var store = new RecordStore(Create(RootA));
        var collection = store.CreateCollection("Books");
        store.CreateRecords(collection, [Empty(), Empty()]);
        SetFailed(RootA);

        var result = DatabaseMaintenance.Recover(RootA, null);

        Assert.Equal("UPDATE_START_TIMEOUT", result.Failure);
        Assert.Equal((1L, 2L), (result.Collections, result.Records));
        Assert.Equal("Idle", Stage(RootA));
        InstallDatabase.Initialize(RootA, Database(RootA));
        Assert.Equal(2, new RecordStore(Database(RootA)).Search(collection).Items.Count);
    }

    [Theory]
    [InlineData("Idle", "UPDATE_NOT_FAILED")]
    [InlineData("Staged", "UPDATE_NOT_FAILED")]
    [InlineData("Starting", "UPDATE_IN_PROGRESS")]
    [InlineData("RollingBack", "UPDATE_IN_PROGRESS")]
    public void Recover_WhenNotFailed_RefusesWithoutChange(string stage, string code)
    {
        Create(RootA);
        var state = State(RootA);
        state["update"] = new JsonObject { ["stage"] = stage };
        File.WriteAllText(StatePath(RootA), state.ToJsonString());

        Assert.Equal(code, Assert.Throws<InvalidOperationException>(() => DatabaseMaintenance.Recover(RootA, null)).Message);
        Assert.Equal(stage, Stage(RootA));
    }

    [Fact]
    public void Recover_WhenDatabaseHasUnknownMigration_StaysFailed()
    {
        Create(RootA);
        Execute(Database(RootA).Path, "INSERT INTO __EFMigrationsHistory VALUES ('99991231000000_Future', '99.0')");
        SetFailed(RootA);

        Assert.Equal("UPDATE_DATABASE_INCOMPATIBLE", Assert.Throws<InvalidOperationException>(() =>
            DatabaseMaintenance.Recover(RootA, null)).Message);
        Assert.Equal("Failed", Stage(RootA));
    }

    [Fact]
    public void Recover_WhenDatabaseMissing_StaysFailed()
    {
        Create(RootA);
        SetFailed(RootA);
        File.Delete(Database(RootA).Path);

        Assert.Equal("DATABASE_MISSING", Assert.Throws<InvalidOperationException>(() =>
            DatabaseMaintenance.Recover(RootA, null)).Message);
        Assert.Equal("Failed", Stage(RootA));
    }

    [Fact]
    public void Recover_WhenDatabaseIsOtherLineage_StaysFailed()
    {
        Create(RootA);
        Create(RootB);
        File.Copy(Database(RootB).Path, Database(RootA).Path, overwrite: true);
        SetFailed(RootA);

        Assert.Equal("DATABASE_STATE_MISMATCH", Assert.Throws<InvalidOperationException>(() =>
            DatabaseMaintenance.Recover(RootA, null)).Message);
        Assert.Equal("Failed", Stage(RootA));
    }

    [Fact]
    public void Recover_WhenVersionDiffersFromCurrent_Refuses()
    {
        Create(RootA);
        SetFailed(RootA);

        Assert.Equal("UPDATE_VERSION_MISMATCH", Assert.Throws<InvalidOperationException>(() =>
            DatabaseMaintenance.Recover(RootA, "9.9.9")).Message);
        Assert.Equal("Failed", Stage(RootA));
    }

    private static void SetFailed(string root)
    {
        SqliteConnection.ClearAllPools();
        var state = State(root);
        state["update"] = new JsonObject
        {
            ["stage"] = "Failed", ["failure"] = "UPDATE_START_TIMEOUT",
            ["source_version"] = "1.0.0", ["target_version"] = "1.0.1"
        };
        File.WriteAllText(StatePath(root), state.ToJsonString());
    }

    private static string? Stage(string root) => State(root)["update"]?["stage"]?.GetValue<string>();

    private static void Execute(string path, string sql)
    {
        SqliteConnection.ClearAllPools();
        using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static YosugaDatabase Database(string root) => new(Path.Combine(root, "data", "yosuga.db"));

    private static YosugaDatabase Create(string root)
    {
        var database = Database(root);
        InstallDatabase.Initialize(root, database);
        return database;
    }

    private static string StatePath(string root) => Path.Combine(root, "config", "install-state.json");

    private static JsonObject State(string root) => JsonNode.Parse(File.ReadAllText(StatePath(root)))!.AsObject();

    private static string InstanceId(string root) => State(root)["database_instance_id"]!.GetValue<string>();

    private static IReadOnlyDictionary<string, JsonElement> Empty() => new Dictionary<string, JsonElement>();

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(temp, recursive: true);
    }
}
