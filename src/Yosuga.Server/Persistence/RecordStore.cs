using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Yosuga.Core;

namespace Yosuga.Server.Persistence;

public sealed record SelectOption(string Id, string Name);
public sealed record StoredField(string Id, FieldKind Kind, bool Required, string? DefaultValue,
    IReadOnlyList<SelectOption> Options, string Name, string Description);
public sealed record StoredRecord(string Id, string CreatedAt, string UpdatedAt,
    IReadOnlyDictionary<string, JsonElement?> Values);
public sealed record RecordPatch(string Id, IReadOnlyDictionary<string, JsonElement> Values);

public sealed partial class RecordStore(YosugaDatabase database, CancellationToken cancellation = default)
{
    public string CreateCollection(string name, string? description = null) =>
        Write((db, tx) =>
        {
            name = FieldValues.NormalizeName(name);
            var id = Guid.NewGuid().ToString();
            Execute(db, tx, """
                INSERT INTO Collections (Id, Name, NameKey, Description, SortOrder, CreatedAt, UpdatedAt)
                VALUES ($id, $name, $key, $description,
                    (SELECT COALESCE(MAX(SortOrder) + 1, 0) FROM Collections), $now, $now)
                """, ("$id", id), ("$name", name), ("$key", name.ToUpperInvariant()),
                ("$description", description), ("$now", Timestamp()));
            return id;
        });

    public StoredField CreateField(string collectionId, string name, FieldKind kind, bool required,
        JsonElement? defaultValue = null, IReadOnlyList<string>? optionNames = null, string? description = null) =>
        Write((db, tx) =>
        {
            RequireCollection(db, tx, collectionId);
            name = FieldValues.NormalizeName(name);
            if (!Enum.IsDefined(kind) || optionNames is not null &&
                kind is not (FieldKind.SingleSelect or FieldKind.MultiSelect))
                throw new ArgumentException("INVALID_ARGUMENT");
            var options = (optionNames ?? []).Select(FieldValues.NormalizeName).ToArray();
            if (options.Distinct(StringComparer.OrdinalIgnoreCase).Count() != options.Length)
                throw new ArgumentException("INVALID_ARGUMENT");
            var items = options.Select(n => new SelectOption(Guid.NewGuid().ToString(), n)).ToArray();
            var normalized = defaultValue is { } value
                ? FieldValues.Normalize(kind, value, false, items.Select(o => o.Id).ToArray())
                : null;
            var field = new StoredField(Guid.NewGuid().ToString(), kind, required, normalized, items, name,
                description ?? "");
            if (required && normalized is null)
            {
                using var query = Command(db, tx, "SELECT 1 FROM Records WHERE CollectionId=$c LIMIT 1",
                    ("$c", collectionId));
                if (query.ExecuteScalar() is not null)
                    throw new InvalidOperationException("REQUIRED_VALUE_WOULD_BE_NULL");
            }
            Execute(db, tx, """
                INSERT INTO Fields (Id, CollectionId, Name, NameKey, Description, DataType, IsRequired,
                    DefaultValueJson, OptionsJson, SortOrder)
                VALUES ($id, $c, $name, $key, $description, $type, $required, $default, $options,
                    (SELECT COALESCE(MAX(SortOrder) + 1, 0) FROM Fields WHERE CollectionId=$c))
                """, ("$id", field.Id), ("$c", collectionId), ("$name", name),
                ("$key", name.ToUpperInvariant()), ("$description", field.Description),
                ("$type", kind.ToString()), ("$required", required),
                ("$default", normalized), ("$options", JsonSerializer.Serialize(items, JsonSerializerOptions.Web)));
            if (normalized is not null)
            {
                Execute(db, tx, """
                    INSERT INTO RecordValues (RecordId, FieldId, CollectionId, ValueJson)
                    SELECT Id, $f, CollectionId, $value FROM Records WHERE CollectionId=$c
                    """, ("$f", field.Id), ("$value", normalized), ("$c", collectionId));
                Execute(db, tx, "UPDATE Records SET UpdatedAt=$now WHERE CollectionId=$c",
                    ("$now", Timestamp()), ("$c", collectionId));
            }
            return field;
        });

    public IReadOnlyList<string> CreateRecords(string collectionId,
        IReadOnlyList<IReadOnlyDictionary<string, JsonElement>> records)
    {
        if (records.Count is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(records));

        return Write((db, tx) =>
        {
            RequireCollection(db, tx, collectionId);
            var fields = ReadFields(db, tx, collectionId);
            var ids = new List<string>(records.Count);
            foreach (var record in records)
            {
                var id = Guid.NewGuid().ToString();
                var now = Timestamp();
                Execute(db, tx, "INSERT INTO Records VALUES ($id,$c,$now,$now)",
                    ("$id", id), ("$c", collectionId), ("$now", now));
                foreach (var (fieldId, json) in NormalizeValues(fields, record, insert: true))
                    SetValue(db, tx, collectionId, id, fieldId, json);
                ids.Add(id);
            }
            return ids;
        });
    }

    public void UpdateRecords(string collectionId, IReadOnlyList<RecordPatch> patches)
    {
        RequireBatch(patches.Select(patch => patch.Id).ToArray());
        Write((db, tx) =>
        {
            RequireCollection(db, tx, collectionId);
            var fields = ReadFields(db, tx, collectionId);
            foreach (var patch in patches)
            {
                using var query = Command(db, tx, "SELECT 1 FROM Records WHERE CollectionId=$c AND Id=$r",
                    ("$c", collectionId), ("$r", patch.Id));
                if (query.ExecuteScalar() is null)
                    throw new KeyNotFoundException("RECORD_NOT_FOUND");
                var changed = 0;
                foreach (var (fieldId, json) in NormalizeValues(fields, patch.Values, insert: false))
                    changed += SetValue(db, tx, collectionId, patch.Id, fieldId, json);
                if (changed > 0)
                    Execute(db, tx, "UPDATE Records SET UpdatedAt=$now WHERE Id=$r",
                        ("$now", Timestamp()), ("$r", patch.Id));
            }
            return patches.Count;
        });
    }

    public void DeleteRecords(string collectionId, IReadOnlyList<string> recordIds)
    {
        RequireBatch(recordIds);
        Write((db, tx) =>
        {
            RequireCollection(db, tx, collectionId);
            foreach (var id in recordIds)
                if (Execute(db, tx, "DELETE FROM Records WHERE CollectionId=$c AND Id=$r",
                    ("$c", collectionId), ("$r", id)) == 0)
                    throw new KeyNotFoundException("RECORD_NOT_FOUND");
            return recordIds.Count;
        });
    }

    private static void RequireBatch(IReadOnlyList<string> ids)
    {
        if (ids.Count is < 1 or > 100 || ids.Distinct(StringComparer.Ordinal).Count() != ids.Count)
            throw new ArgumentException("INVALID_ARGUMENT", nameof(ids));
    }

    private static Dictionary<string, string?> NormalizeValues(IReadOnlyList<StoredField> fields,
        IReadOnlyDictionary<string, JsonElement> input, bool insert)
    {
        var known = fields.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        if (input.Keys.Any(key => !known.Contains(key)))
            throw new ArgumentException("FIELD_NOT_FOUND", nameof(input));
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var field in fields)
        {
            if (input.TryGetValue(field.Id, out var value))
                values[field.Id] = FieldValues.Normalize(field.Kind, value, field.Required,
                    field.Options.Select(o => o.Id).ToArray());
            else if (insert)
                values[field.Id] = field.DefaultValue ??
                    (field.Required ? throw new ArgumentException("FIELD_VALIDATION_FAILED") : null);
        }
        return values;
    }

    private static int SetValue(SqliteConnection db, SqliteTransaction tx, string collectionId,
        string recordId, string fieldId, string? value)
    {
        if (value is null)
            return Execute(db, tx, "DELETE FROM RecordValues WHERE RecordId=$r AND FieldId=$f",
                ("$r", recordId), ("$f", fieldId));
        return Execute(db, tx, """
            INSERT INTO RecordValues VALUES ($r,$f,$c,$v)
            ON CONFLICT(RecordId,FieldId) DO UPDATE SET ValueJson=excluded.ValueJson
            WHERE RecordValues.ValueJson <> excluded.ValueJson
            """, ("$r", recordId), ("$f", fieldId), ("$c", collectionId), ("$v", value));
    }

    private T Write<T>(Func<SqliteConnection, SqliteTransaction, T> operation)
    {
        cancellation.ThrowIfCancellationRequested();
        using var db = database.Open();
        using var transaction = db.BeginTransaction();
        var result = operation(db, transaction);
        cancellation.ThrowIfCancellationRequested();
        transaction.Commit();
        return result;
    }

    private static void RequireCollection(SqliteConnection db, SqliteTransaction tx, string id)
    {
        using var command = Command(db, tx, "SELECT 1 FROM Collections WHERE Id=$c", ("$c", id));
        if (command.ExecuteScalar() is null)
            throw new KeyNotFoundException("COLLECTION_NOT_FOUND");
    }

    private static List<StoredField> ReadFields(SqliteConnection db, SqliteTransaction tx, string id)
    {
        using var command = Command(db, tx, """
            SELECT Id, DataType, IsRequired, DefaultValueJson, OptionsJson, Name, COALESCE(Description,'')
            FROM Fields WHERE CollectionId=$c ORDER BY SortOrder, Id
            """, ("$c", id));
        using var reader = command.ExecuteReader();
        var fields = new List<StoredField>();
        while (reader.Read())
            fields.Add(new StoredField(reader.GetString(0), Enum.Parse<FieldKind>(reader.GetString(1)),
                reader.GetBoolean(2), reader.IsDBNull(3) ? null : reader.GetString(3),
                JsonSerializer.Deserialize<SelectOption[]>(reader.GetString(4), JsonSerializerOptions.Web)!,
                reader.GetString(5), reader.GetString(6)));
        return fields;
    }

    private static int Execute(SqliteConnection db, SqliteTransaction tx, string sql,
        params (string Name, object? Value)[] parameters)
    {
        using var command = Command(db, tx, sql, parameters);
        return command.ExecuteNonQuery();
    }

    private static SqliteCommand Command(SqliteConnection db, SqliteTransaction tx, string sql,
        params (string Name, object? Value)[] parameters)
    {
        var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    private static string Timestamp() => DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
}
