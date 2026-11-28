using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace Yosuga.Server.Persistence;

public static class InstallDatabase
{
    public static string Initialize(string installRoot, YosugaDatabase database)
    {
        var path = Path.Combine(installRoot, "config", "install-state.json");
        var state = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ??
            throw Failure("INSTALL_STATE_INVALID") : null;
        if (state?["update"]?["stage"] is JsonValue stage && stage.GetValue<string>() is not ("Idle" or "Staged"))
            throw Failure("UPDATE_IN_PROGRESS");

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
                ["current_version"] = null,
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
        }

        if (state["initialization_state"]!.GetValue<string>() != "Initialized")
        {
            state["initialization_state"] = "Initialized";
            Save(path, state);
        }

        return state["install_id"]!.GetValue<string>();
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
