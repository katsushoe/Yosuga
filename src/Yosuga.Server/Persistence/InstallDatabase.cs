using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Yosuga.Server.Persistence;

public static class InstallDatabase
{
    public static string Initialize(string installRoot, YosugaDatabase database, string? generation = null)
    {
        var path = Path.Combine(installRoot, "config", "install-state.json");
        var state = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ??
            throw Failure("INSTALL_STATE_INVALID") : null;
        var update = state?["update"];
        var stage = update?["stage"]?.GetValue<string>();
        if (generation is null)
        {
            if (stage is not (null or "Idle" or "Staged"))
                throw Failure("UPDATE_IN_PROGRESS");
        }
        else if (stage is not ("Starting" or "RollingBack") || !Guid.TryParseExact(generation, "N", out _) ||
            generation != update?["generation"]?.GetValue<string>() ||
            GetInstalledVersion(installRoot) is not { } version ||
            version != update?[stage == "RollingBack" ? "source_version" : "target_version"]?.GetValue<string>() ||
            version != state?["current_version"]?.GetValue<string>())
        {
            throw Failure("UPDATE_GENERATION_INVALID");
        }

        if (state is null)
        {
            if (File.Exists(database.Path))
                throw Failure("DATABASE_STATE_MISMATCH");

            var installId = Guid.NewGuid().ToString();
            var instanceId = Guid.NewGuid().ToString();
            state = new JsonObject
            {
                ["install_id"] = installId,
                ["database_instance_id"] = instanceId,
                ["initialization_state"] = "Initializing",
                ["current_version"] = GetInstalledVersion(installRoot),
                ["previous_version"] = null,
                ["update"] = new JsonObject { ["stage"] = "Idle" }
            };
            Save(path, state);
            Directory.CreateDirectory(Path.GetDirectoryName(database.Path)!);
            using var db = database.Open(create: true);
            database.Migrate(db);
            using var insert = db.CreateCommand();
            insert.CommandText = "INSERT INTO DatabaseInfo VALUES (1, $id, 1)";
            insert.Parameters.AddWithValue("$id", instanceId);
            insert.ExecuteNonQuery();
        }
        else
        {
            if (!File.Exists(database.Path))
                throw Failure("DATABASE_MISSING");

            var initialization = state["initialization_state"]?.GetValue<string>();
            if (initialization is not ("Initializing" or "Initialized") ||
                !Guid.TryParse(state["install_id"]?.GetValue<string>(), out _) ||
                !Guid.TryParse(state["database_instance_id"]?.GetValue<string>(), out _))
                throw Failure("INSTALL_STATE_INVALID");

            using var db = database.Open();
            YosugaDatabase.CheckIntegrity(db);
            using var read = db.CreateCommand();
            read.CommandText = """
                SELECT InstanceId FROM DatabaseInfo WHERE Id = 1 AND InitializationCompleted = 1
                """;
            if (read.ExecuteScalar() as string != state["database_instance_id"]!.GetValue<string>())
                throw Failure("DATABASE_STATE_MISMATCH");
            database.Migrate(db);
            if (generation is not null)
            {
                using var schema = db.CreateCommand();
                schema.CommandText = "SELECT COUNT(*) FROM __EFMigrationsHistory";
                if (Convert.ToInt32(schema.ExecuteScalar()) != update!["schema_after"]!.GetValue<int>())
                    throw Failure("UPDATE_SCHEMA_MISMATCH");
                var updates = Path.Combine(installRoot, "updates");
                Directory.CreateDirectory(updates);
                using var proof = File.Create(Path.Combine(updates, generation + ".db-ready"));
                proof.WriteByte(1);
                proof.Flush(flushToDisk: true);
            }
        }

        if (state["initialization_state"]!.GetValue<string>() != "Initialized")
        {
            state["initialization_state"] = "Initialized";
            Save(path, state);
        }

        return state["install_id"]!.GetValue<string>();
    }

    public static void VerifyReadOnly(string root, int schema)
    {
        var path = Path.Combine(root, "data", "yosuga.db");
        var state = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "config", "install-state.json")));
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = 5
        }.ToString());
        connection.Open();
        YosugaDatabase.CheckIntegrity(connection);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT InstanceId FROM DatabaseInfo WHERE Id = 1 AND InitializationCompleted = 1";
        if (command.ExecuteScalar() as string != state?["database_instance_id"]?.GetValue<string>())
            throw Failure("DATABASE_STATE_MISMATCH");
        command.CommandText = "SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId";
        using var reader = command.ExecuteReader();
        var applied = new List<string>();
        while (reader.Read()) applied.Add(reader.GetString(0));
        using var context = new YosugaDbContext(new DbContextOptionsBuilder<YosugaDbContext>()
            .UseSqlite(connection).Options);
        if (schema != applied.Count || !applied.SequenceEqual(context.Database.GetMigrations(), StringComparer.Ordinal))
            throw Failure("UPDATE_DATABASE_INCOMPATIBLE");
    }

    internal static string? GetInstalledVersion(string root)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        return string.Equals(directory.Parent?.FullName, Path.Combine(root, "app"), StringComparison.OrdinalIgnoreCase) &&
            Version.TryParse(directory.Name, out var version) && version.ToString() == directory.Name
            ? directory.Name : null;
    }

    private static void Save(string path, JsonObject state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                JsonSerializer.Serialize(file, state);
                file.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static InvalidOperationException Failure(string code) => new(code);
}
