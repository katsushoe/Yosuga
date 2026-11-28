using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Yosuga.Core;

namespace Yosuga.Server.Persistence;

public sealed record CollectionInfo(string Id, string Name, string Description,
    string CreatedAt, string UpdatedAt, RecordSort DefaultSort);

public sealed partial class RecordStore
{
    public IReadOnlyList<CollectionInfo> ListCollections() => ReadCollections(null);

    public CollectionInfo GetCollection(string id) =>
        ReadCollections(id).SingleOrDefault() ?? throw new KeyNotFoundException("COLLECTION_NOT_FOUND");

    private List<CollectionInfo> ReadCollections(string? id)
    {
        using var db = database.Open();
        using var tx = db.BeginTransaction(deferred: true);
        using var command = Command(db, tx, """
            SELECT Id, Name, COALESCE(Description,''), CreatedAt, UpdatedAt, DefaultSortJson
            FROM Collections WHERE $id IS NULL OR Id=$id ORDER BY SortOrder, Id
            """, ("$id", id));
        using var reader = command.ExecuteReader();
        var result = new List<CollectionInfo>();
        while (reader.Read())
        {
            using var sort = JsonDocument.Parse(reader.GetString(5));
            result.Add(new CollectionInfo(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                reader.GetString(3), reader.GetString(4), new RecordSort(
                    sort.RootElement.GetProperty("key").GetString()!,
                    sort.RootElement.GetProperty("direction").GetString() == "desc")));
        }
        return result;
    }

    public void UpdateCollection(string id, string? name = null, string? description = null,
        RecordSort? defaultSort = null) => Write((db, tx) =>
    {
        RequireCollection(db, tx, id);
        var normalized = name is null ? null : FieldValues.NormalizeName(name);
        if (defaultSort is not null && defaultSort.Key is not ("created_at" or "updated_at"))
            _ = FindField(db, tx, id, defaultSort.Key);
        return Execute(db, tx, """
            UPDATE Collections SET Name=COALESCE($name,Name),NameKey=COALESCE($key,NameKey),
            Description=COALESCE($description,Description),DefaultSortJson=COALESCE($sort,DefaultSortJson),
            UpdatedAt=$now WHERE Id=$id
            """, ("$id", id), ("$name", normalized), ("$key", normalized?.ToUpperInvariant()),
            ("$description", description), ("$sort", defaultSort is null ? null : SerializeSort(defaultSort)),
            ("$now", Timestamp()));
    });

    public void DeleteCollection(string id) => Write((db, tx) =>
    {
        RequireCollection(db, tx, id);
        return Execute(db, tx, "DELETE FROM Collections WHERE Id=$id", ("$id", id));
    });

    public void ReorderCollections(IReadOnlyList<string> ids) =>
        Write((db, tx) => Reorder(db, tx, ids, isField: false, collectionId: null));

    public IReadOnlyList<StoredField> ListFields(string collectionId)
    {
        using var db = database.Open();
        using var tx = db.BeginTransaction(deferred: true);
        RequireCollection(db, tx, collectionId);
        return ReadFields(db, tx, collectionId);
    }

    public void RenameField(string collectionId, string fieldId, string name, string? description = null) =>
        Write((db, tx) =>
        {
            _ = FindField(db, tx, collectionId, fieldId);
            name = FieldValues.NormalizeName(name);
            return Execute(db, tx, """
                UPDATE Fields SET Name=$name,NameKey=$key,Description=COALESCE($description,Description) WHERE Id=$id
                """, ("$name", name), ("$key", name.ToUpperInvariant()), ("$id", fieldId),
                ("$description", description));
        });

    public void ReorderFields(string collectionId, IReadOnlyList<string> ids) =>
        Write((db, tx) =>
        {
            RequireCollection(db, tx, collectionId);
            return Reorder(db, tx, ids, isField: true, collectionId);
        });

    public void DeleteField(string collectionId, string fieldId) => Write((db, tx) =>
    {
        _ = FindField(db, tx, collectionId, fieldId);
        using var command = Command(db, tx,
            "SELECT DefaultSortJson, ViewSettingsJson FROM Collections WHERE Id=$id", ("$id", collectionId));
        using var reader = command.ExecuteReader();
        if (!reader.Read())
            throw new KeyNotFoundException("COLLECTION_NOT_FOUND");
        var view = JsonNode.Parse(reader.GetString(1))!.AsObject();
        reader.Close();
        RemoveMatching(view["columns"] as JsonArray, "key", fieldId);
        RemoveMatching(view["filters"] as JsonArray, "field_id", fieldId);
        if (view["sort"]?["key"]?.GetValue<string>() == fieldId)
            view["sort"] = null;
        var sort = ReadDefaultSort(db, tx, collectionId);
        Execute(db, tx, """
            UPDATE Collections SET DefaultSortJson=$sort,ViewSettingsJson=$view WHERE Id=$id
            """, ("$sort", SerializeSort(sort.Key == fieldId ? new RecordSort("created_at") : sort)),
            ("$view", view.ToJsonString()), ("$id", collectionId));
        return Execute(db, tx, "DELETE FROM Fields WHERE Id=$id", ("$id", fieldId));
    });

    private static void RemoveMatching(JsonArray? array, string key, string expected)
    {
        if (array is null) return;
        for (var i = array.Count - 1; i >= 0; i--)
            if (array[i]?[key]?.GetValue<string>() == expected)
                array.RemoveAt(i);
    }

    private static int Reorder(SqliteConnection db, SqliteTransaction tx,
        IReadOnlyList<string> ids, bool isField, string? collectionId)
    {
        using var query = isField
            ? Command(db, tx, "SELECT Id FROM Fields WHERE CollectionId=$c", ("$c", collectionId))
            : Command(db, tx, "SELECT Id FROM Collections");
        using var reader = query.ExecuteReader();
        var actual = new List<string>();
        while (reader.Read()) actual.Add(reader.GetString(0));
        reader.Close();
        RequirePermutation(actual, ids);
        for (var i = 0; i < ids.Count; i++)
            Execute(db, tx, isField ? "UPDATE Fields SET SortOrder=$i WHERE Id=$id"
                : "UPDATE Collections SET SortOrder=$i WHERE Id=$id", ("$i", i), ("$id", ids[i]));
        return ids.Count;
    }

    private static void RequirePermutation(IReadOnlyList<string> actual, IReadOnlyList<string> ids)
    {
        if (actual.Count != ids.Count || !actual.ToHashSet(StringComparer.Ordinal).SetEquals(ids))
            throw new ArgumentException("INVALID_ARGUMENT", nameof(ids));
    }

    private static string SerializeSort(RecordSort sort) =>
        JsonSerializer.Serialize(new { key = sort.Key, direction = sort.Descending ? "desc" : "asc" });
}
