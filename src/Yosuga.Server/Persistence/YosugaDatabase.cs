using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Yosuga.Server.Persistence;

public sealed class YosugaDbContext(DbContextOptions<YosugaDbContext> options) : DbContext(options);

public sealed class YosugaDatabase(string path)
{
    public string Path { get; } = System.IO.Path.GetFullPath(path);

    public SqliteConnection Open(bool create = false)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path,
            Mode = create ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadWrite,
            ForeignKeys = true,
            DefaultTimeout = 30,
            Pooling = false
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

    public void Migrate(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode=WAL";
        if (!string.Equals(command.ExecuteScalar() as string, "wal", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("DATABASE_MIGRATION_FAILED");

        using var context = new YosugaDbContext(new DbContextOptionsBuilder<YosugaDbContext>()
            .UseSqlite(connection)
            .Options);
        context.Database.Migrate();
    }

    public static void CheckIntegrity(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA quick_check";
        using var reader = command.ExecuteReader();
        if (!reader.Read() || reader.GetString(0) != "ok" || reader.Read())
            throw new InvalidOperationException("DATABASE_INTEGRITY_FAILED");
    }
}
