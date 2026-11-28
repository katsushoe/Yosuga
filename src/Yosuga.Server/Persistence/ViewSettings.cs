using System.Text.Json;
using Yosuga.Server.Api;

namespace Yosuga.Server.Persistence;

public sealed partial class RecordStore
{
    private const string EmptyView = """
        {"columns":[],"sort":null,"keyword":"","filters":[],"page_size":100}
        """;

    public JsonElement GetView(string collectionId)
    {
        using var db = database.Open();
        using var tx = db.BeginTransaction(deferred: true);
        using var command = Command(db, tx, "SELECT ViewSettingsJson FROM Collections WHERE Id=$id",
            ("$id", collectionId));
        var json = command.ExecuteScalar() as string ?? throw new KeyNotFoundException("COLLECTION_NOT_FOUND");
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("page_size", out _) ? doc.RootElement.Clone()
            : JsonSerializer.Deserialize<JsonElement>(EmptyView);
    }

    public JsonElement SetView(string collectionId, JsonElement view) => Write((db, tx) =>
    {
        RequireCollection(db, tx, collectionId);
        var fields = ReadFields(db, tx, collectionId).ToDictionary(f => f.Id);
        bool ValidKey(string key) => key is "created_at" or "updated_at" || fields.ContainsKey(key);
        var columns = new HashSet<string>(StringComparer.Ordinal);
        if (view.GetProperty("columns").EnumerateArray().Any(c =>
        {
            var key = c.GetProperty("key").GetString()!;
            return !ValidKey(key) || !columns.Add(key);
        }))
            throw new ArgumentException("INVALID_ARGUMENT");
        if (OperationService.Sort(view.GetProperty("sort")) is { } sort && !ValidKey(sort.Key))
            throw new ArgumentException("INVALID_ARGUMENT");
        foreach (var filter in OperationService.Filters(view.GetProperty("filters")))
        {
            if (!fields.TryGetValue(filter.FieldId, out var field))
                throw new ArgumentException("INVALID_ARGUMENT");
            _ = ValidateFilter(field, filter);
        }
        Execute(db, tx, "UPDATE Collections SET ViewSettingsJson=$view WHERE Id=$id",
            ("$view", view.GetRawText()), ("$id", collectionId));
        return view;
    });
}
