using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Yosuga.Server.Persistence;

/// <summary>バックアップまたは復元したDBの要約。</summary>
/// <param name="Path">作成したバックアップ、または復元元のファイル。</param>
/// <param name="InstanceId">DBの系統を示す <c>DatabaseInfo.InstanceId</c>。</param>
/// <param name="Collections">Collection の件数。</param>
/// <param name="Records">Record の件数。</param>
/// <param name="SetAside">復元前のDBと状態ファイルを退避したフォルダー。バックアップでは null。</param>
/// <param name="SameLineage">復元前のDBと同じ系統なら true。バックアップでは null。</param>
public sealed record MaintenanceResult(string Path, string InstanceId, long Collections, long Records,
    string? SetAside = null, bool? SameLineage = null);

/// <summary>更新失敗（Failed）から復旧したDBの要約。</summary>
/// <param name="Version">復旧後に使う版（<c>current_version</c>）。</param>
/// <param name="Failure">Failed に記録されていた失敗の原因。</param>
/// <param name="InstanceId">検査したDBの <c>DatabaseInfo.InstanceId</c>。</param>
/// <param name="Collections">Collection の件数。</param>
/// <param name="Records">Record の件数。</param>
public sealed record RecoveryResult(string? Version, string? Failure, string InstanceId, long Collections, long Records);

/// <summary>
/// サーバー停止中に行う手動バックアップと復元（SPEC「Manual backup and restore」）。
/// 呼び出し側がサーバー停止と起動抑止を保証してから呼び出す。
/// </summary>
public static class DatabaseMaintenance
{
    /// <summary>
    /// 現行DBを SQLite のバックアップ機能で <paramref name="folder"/> へ1ファイルとして複製し、複製を検査する。
    /// WAL に残る未反映分も含めた整合した複製になるため、-wal/-shm を別途コピーする必要はない。
    /// </summary>
    public static MaintenanceResult Backup(string installRoot, string folder, DateTimeOffset now)
    {
        var source = DatabasePath(installRoot);
        if (!File.Exists(source)) throw new InvalidOperationException("DATABASE_MISSING");
        Directory.CreateDirectory(folder);
        var name = "yosuga-" + now.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture) + ".db";
        var destination = Path.GetFullPath(Path.Combine(folder, name));
        if (File.Exists(destination)) throw new IOException("BACKUP_ALREADY_EXISTS");
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Copy(source, temporary, SqliteOpenMode.ReadOnly);
            var summary = Inspect(temporary);
            File.Move(temporary, destination);
            return summary with { Path = destination };
        }
        finally { File.Delete(temporary); }
    }

    /// <summary>
    /// <paramref name="backup"/> を検査して現行DBと置き換える。現行DBと状態ファイルは <c>data\restore-*</c> へ退避する。
    /// 別系統のDBなら状態ファイルの <c>database_instance_id</c> を復元したDBへ合わせる。
    /// 途中で中断した場合も、同じ復元をやり直せば整合した状態になる（退避済みの元DBは残る）。
    /// 更新失敗（Failed）の状態でも復元でき、復元後は更新状態を Idle に戻す。
    /// </summary>
    public static MaintenanceResult Restore(string installRoot, string backup, string? installedVersion, DateTimeOffset now)
    {
        var data = Path.Combine(installRoot, "data");
        var target = DatabasePath(installRoot);
        var statePath = StatePath(installRoot);
        if (!File.Exists(backup)) throw new FileNotFoundException("RESTORE_SOURCE_MISSING", backup);
        using var updateLock = LockUpdates(installRoot);
        var state = LoadState(statePath);
        var stage = state?["update"]?["stage"]?.GetValue<string>();
        if (stage is not (null or "Idle" or "Staged" or "Failed"))
            throw new InvalidOperationException("UPDATE_IN_PROGRESS");

        Directory.CreateDirectory(data);
        var candidate = Path.Combine(data, "restore-" + Guid.NewGuid().ToString("N") + ".db.tmp");
        try
        {
            // 復元元の -wal も取り込んだ1ファイルを作り、その複製だけを検査・配置する（復元元は変更しない）。
            MaintenanceResult summary;
            try
            {
                Copy(Path.GetFullPath(backup), candidate, SqliteOpenMode.ReadOnly);
                summary = Inspect(candidate) with { Path = Path.GetFullPath(backup) };
            }
            catch (Exception error) when (error is SqliteException ||
                error.Message is "DATABASE_INTEGRITY_FAILED" or "DATABASE_STATE_MISMATCH")
            {
                throw new InvalidDataException("RESTORE_SOURCE_INVALID", error);
            }

            var stamp = now.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
            var aside = Directory.CreateDirectory(Path.Combine(data, $"restore-{stamp}-{Guid.NewGuid():N}")).FullName;
            if (File.Exists(statePath)) File.Copy(statePath, Path.Combine(aside, "install-state.json"));
            foreach (var suffix in new[] { "", "-wal", "-shm" })
                if (File.Exists(target + suffix)) File.Move(target + suffix, Path.Combine(aside, "yosuga.db" + suffix));
            File.Move(candidate, target);

            var sameLineage = state?["database_instance_id"]?.GetValue<string>() == summary.InstanceId;
            if (!sameLineage || state!["initialization_state"]?.GetValue<string>() != "Initialized" || stage == "Failed")
            {
                state ??= new JsonObject
                {
                    ["install_id"] = Guid.NewGuid().ToString(),
                    ["current_version"] = installedVersion,
                    ["previous_version"] = null,
                    ["update"] = new JsonObject { ["stage"] = "Idle" }
                };
                state["database_instance_id"] = summary.InstanceId;
                state["initialization_state"] = "Initialized";
                if (stage == "Failed") state["update"] = new JsonObject { ["stage"] = "Idle" };
                SaveState(statePath, state);
            }
            return summary with { SetAside = aside, SameLineage = sameLineage };
        }
        finally { File.Delete(candidate); }
    }

    /// <summary>
    /// 更新失敗（Failed）の状態から、現在のDBを検査して更新状態を Idle に戻す。DBは変更しない。
    /// DBが見つからない、系統が違う、壊れている、またはこの版が知らない移行を含む場合は Failed のまま拒否する
    /// （その場合はバックアップから <see cref="Restore"/> する）。
    /// </summary>
    public static RecoveryResult Recover(string installRoot, string? installedVersion)
    {
        var statePath = StatePath(installRoot);
        using var updateLock = LockUpdates(installRoot);
        var state = LoadState(statePath) ?? throw new InvalidOperationException("UPDATE_NOT_FAILED");
        var update = state["update"] as JsonObject;
        switch (update?["stage"]?.GetValue<string>())
        {
            case "Failed": break;
            case "Stopping" or "Switching" or "Starting" or "RollingBack": throw new InvalidOperationException("UPDATE_IN_PROGRESS");
            default: throw new InvalidOperationException("UPDATE_NOT_FAILED");
        }
        var version = state["current_version"]?.GetValue<string>();
        if (installedVersion is not null && installedVersion != version)
            throw new InvalidOperationException("UPDATE_VERSION_MISMATCH");

        var database = DatabasePath(installRoot);
        if (!File.Exists(database)) throw new InvalidOperationException("DATABASE_MISSING");
        MaintenanceResult summary;
        try { summary = Inspect(database, SqliteOpenMode.ReadWrite); }
        catch (InvalidDataException error) when (error.Message == "RESTORE_SCHEMA_NEWER")
        {
            throw new InvalidOperationException("UPDATE_DATABASE_INCOMPATIBLE", error);
        }
        catch (SqliteException error)
        {
            throw new InvalidOperationException("DATABASE_INTEGRITY_FAILED", error);
        }
        if (summary.InstanceId != state["database_instance_id"]?.GetValue<string>())
            throw new InvalidOperationException("DATABASE_STATE_MISMATCH");

        var failure = update!["failure"]?.GetValue<string>();
        state["update"] = new JsonObject { ["stage"] = "Idle" };
        SaveState(statePath, state);
        return new RecoveryResult(version, failure, summary.InstanceId, summary.Collections, summary.Records);
    }

    private static string DatabasePath(string installRoot) => Path.Combine(installRoot, "data", "yosuga.db");

    private static string StatePath(string installRoot) => Path.Combine(installRoot, "config", "install-state.json");

    private static JsonObject? LoadState(string path) => File.Exists(path)
        ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new InvalidDataException("INSTALL_STATE_INVALID")
        : null;

    /// <summary>Tray の更新処理と同じ <c>config\update.lock</c> を排他で開き、更新状態の同時変更を防ぐ。</summary>
    private static FileStream LockUpdates(string installRoot)
    {
        var config = Path.Combine(installRoot, "config");
        Directory.CreateDirectory(config);
        try
        {
            return File.Open(Path.Combine(config, "update.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException error) when ((error.HResult & 0xFFFF) is 32 or 33)
        {
            throw new InvalidOperationException("UPDATE_IN_PROGRESS", error);
        }
    }

    private static void Copy(string source, string destination, SqliteOpenMode mode)
    {
        using var from = Open(source, mode);
        using var to = Open(destination, SqliteOpenMode.ReadWriteCreate);
        from.BackupDatabase(to);
        using var journal = to.CreateCommand();
        // 単独で持ち運べるよう、複製は WAL を使わない形式で閉じる（サーバーの起動時に WAL へ戻る）。
        journal.CommandText = "PRAGMA journal_mode=DELETE";
        journal.ExecuteNonQuery();
    }

    /// <summary>整合性、初期化済みの InstanceId、スキーマが現行版以下であることを確かめ、件数を数える。</summary>
    private static MaintenanceResult Inspect(string path, SqliteOpenMode mode = SqliteOpenMode.ReadOnly)
    {
        using var connection = Open(path, mode);
        YosugaDatabase.CheckIntegrity(connection);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT InstanceId FROM DatabaseInfo WHERE Id = 1 AND InitializationCompleted = 1";
        var instanceId = command.ExecuteScalar() as string;
        if (!Guid.TryParse(instanceId, out _)) throw new InvalidOperationException("DATABASE_STATE_MISMATCH");

        command.CommandText = "SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId";
        var applied = new List<string>();
        using (var reader = command.ExecuteReader())
            while (reader.Read()) applied.Add(reader.GetString(0));
        using var context = new YosugaDbContext(new DbContextOptionsBuilder<YosugaDbContext>().UseSqlite(connection).Options);
        var known = context.Database.GetMigrations().ToList();
        // 古いスキーマは次の起動で移行される。この版が知らない移行を含むDBは開けない。
        if (applied.Count > known.Count || !applied.SequenceEqual(known.Take(applied.Count), StringComparer.Ordinal))
            throw new InvalidDataException("RESTORE_SCHEMA_NEWER");

        command.CommandText = "SELECT (SELECT COUNT(*) FROM Collections), (SELECT COUNT(*) FROM Records)";
        using var counts = command.ExecuteReader();
        counts.Read();
        return new MaintenanceResult(path, instanceId!, counts.GetInt64(0), counts.GetInt64(1));
    }

    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = mode, Pooling = false, DefaultTimeout = 30
        }.ToString());
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static void SaveState(string path, JsonObject state)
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
        finally { File.Delete(temporary); }
    }
}
