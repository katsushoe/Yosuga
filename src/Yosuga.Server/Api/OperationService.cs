using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Yosuga.Core;
using Yosuga.Server.Persistence;

namespace Yosuga.Server.Api;

internal sealed class OperationService(YosugaDatabase database, ApiContract contract, ILogger<OperationService> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public ApiReply Invoke(ApiOperation operation, JsonElement input, bool http, CancellationToken cancellation)
    {
        if (!contract.Accepts(http ? operation.HttpInput ?? operation.Input : operation.Input, input))
            return Error(400, "INVALID_ARGUMENT");

        try
        {
            cancellation.ThrowIfCancellationRequested();
            return new ApiReply(operation.Method == "POST" && operation.Name is "create_collection" or
                "create_field" or "create_option" or "create_record" ? 201 : 200,
                JsonSerializer.SerializeToElement(new { success = true,
                    data = Execute(new RecordStore(database, cancellation), operation.Name, input),
                    error = (object?)null }, JsonOptions));
        }
        catch (KeyNotFoundException ex) { return Error(404, Code(ex.Message, "NOT_FOUND")); }
        catch (ArgumentException ex)
        {
            var code = Code(ex.Message, "FIELD_VALIDATION_FAILED");
            return code switch
            {
                "DUPLICATE_OPTION_NAME" => Error(409, code),
                "FIELD_NOT_FOUND" => Error(404, code),
                "INVALID_ARGUMENT" => Error(400, code),
                _ => Error(422, code)
            };
        }
        catch (InvalidOperationException ex) when (ex.Message == "REQUIRED_VALUE_WOULD_BE_NULL")
        {
            return Error(409, ex.Message);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is 5 or 6) { return Error(503, "DATABASE_LOCK_TIMEOUT"); }
        catch (SqliteException ex) when (ex.SqliteExtendedErrorCode == 2067)
        {
            return Error(409, operation.Name.EndsWith("_field", StringComparison.Ordinal)
                ? "DUPLICATE_FIELD_NAME" : "DUPLICATE_COLLECTION_NAME");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError("Operation {Operation} failed with {ErrorType}", operation.Name, ex.GetType().Name);
            return Error(500, "DATABASE_ERROR");
        }
    }

    public static ApiReply Error(int status, string code) => new(status,
        JsonSerializer.SerializeToElement(new { success = false, data = (object?)null,
            error = new { code, message = code } }));

    private static string Code(string message, string fallback)
    {
        var head = message.Split(' ', 2)[0];
        return head.Length > 0 && head.All(c => char.IsAsciiLetterUpper(c) || c == '_') ? head : fallback;
    }

    private static object Execute(RecordStore records, string operation, JsonElement input)
    {
        string? Text(string key) => input.TryGetProperty(key, out var value) ? value.GetString() : null;
        JsonElement? Value(string key) => input.TryGetProperty(key, out var value) ? value : null;
        string[] Ids() => Strings(input.GetProperty("ids"));
        var collection = Text("collection_id")!;
        var field = Text("field_id")!;
        var record = Text("record_id")!;
        var option = Text("option_id")!;
        var name = Text("name");
        var description = Text("description");
        var items = input.TryGetProperty("items", out var batch) ? batch.EnumerateArray().ToArray() : [];
        switch (operation)
        {
            case "get_version": return new { name = "Yosuga", version =
                typeof(OperationService).Assembly.GetName().Version!.ToString() };
            case "list_collections": return records.ListCollections().Select(Collection).ToArray();
            case "get_collection": return Collection(records.GetCollection(collection));
            case "create_collection": return Collection(records.GetCollection(records.CreateCollection(name!, description)));
            case "update_collection":
                records.UpdateCollection(collection, name, description, Sort(Value("default_sort")));
                return Collection(records.GetCollection(collection));
            case "delete_collection": records.DeleteCollection(collection); return new { id = collection };
            case "reorder_collections": { var ids = Ids(); records.ReorderCollections(ids); return new { ids }; }
            case "list_fields": return records.ListFields(collection).Select(f => Field(collection, f)).ToArray();
            case "create_field": return Field(collection, records.CreateField(collection, name!,
                Enum.Parse<FieldKind>(Text("data_type")!), Value("required")?.GetBoolean() ?? false,
                Value("default_value"), Value("option_names") is { } names ? Strings(names) : null, description));
            case "update_field":
                records.UpdateField(collection, field, name, description, Value("required")?.GetBoolean(),
                    Value("default_value"));
                return Field(collection, records.ListFields(collection).Single(f => f.Id == field));
            case "delete_field": records.DeleteField(collection, field); return new { id = field };
            case "reorder_fields": { var ids = Ids(); records.ReorderFields(collection, ids); return new { ids }; }
            case "create_option": return records.AddOption(collection, field, name!);
            case "update_option": return records.RenameOption(collection, field, option, name!);
            case "delete_option": records.DeleteOption(collection, field, option); return new { id = option };
            case "reorder_options": { var ids = Ids(); records.ReorderOptions(collection, field, ids); return new { ids }; }
            case "create_record": return Record(collection,
                records.GetRecord(collection, records.CreateRecords(collection, [Values(input)]).Single()));
            case "update_record":
                records.UpdateRecords(collection, [new RecordPatch(record, Values(input))]);
                return Record(collection, records.GetRecord(collection, record));
            case "delete_record": records.DeleteRecords(collection, [record]); return new { id = record };
            case "create_records":
                return records.CreateRecords(collection, items.Select(Values).ToArray())
                    .Select(id => Record(collection, records.GetRecord(collection, id))).ToArray();
            case "update_records":
                var patches = items.Select(e => new RecordPatch(e.GetProperty("record_id").GetString()!, Values(e))).ToArray();
                records.UpdateRecords(collection, patches);
                return patches.Select(p => Record(collection, records.GetRecord(collection, p.Id))).ToArray();
            case "delete_records":
                var deleted = items.Select(e => e.GetProperty("record_id").GetString()!).ToArray();
                records.DeleteRecords(collection, deleted);
                return deleted.Select(id => new { id }).ToArray();
            case "list_records":
            case "search_records":
                var offset = Value("offset")?.GetInt32() ?? 0;
                var limit = Value("limit")?.GetInt32() ?? 100;
                var page = records.Search(collection, Text("keyword"), Filters(Value("filters")),
                    Sort(Value("sort")), offset, limit);
                return new { items = page.Items.Select(r => Record(collection, r)).ToArray(),
                    offset, limit, page.NextOffset };
            case "get_view": return records.GetView(collection);
            case "set_view": return records.SetView(collection, input.GetProperty("view"));
            default: throw new InvalidOperationException("Unknown operation.");
        }
    }

    internal static RecordSort? Sort(JsonElement? sort) => sort is { ValueKind: JsonValueKind.Object } s
        ? new RecordSort(s.GetProperty("key").GetString()!, s.GetProperty("direction").GetString() == "desc") : null;

    internal static RecordFilter[] Filters(JsonElement? value) => value is { ValueKind: JsonValueKind.Array } array
        ? array.EnumerateArray().Select(e => new RecordFilter(e.GetProperty("field_id").GetString()!,
            e.GetProperty("op").GetString()!, e.GetProperty("value"))).ToArray() : [];

    private static string[] Strings(JsonElement value) => value.EnumerateArray().Select(v => v.GetString()!).ToArray();

    private static IReadOnlyDictionary<string, JsonElement> Values(JsonElement value) =>
        value.GetProperty("values").EnumerateObject().ToDictionary(p => p.Name, p => p.Value);

    private static object SortResult(RecordSort sort) => new { key = sort.Key, direction = sort.Descending ? "desc" : "asc" };
    private static object Collection(CollectionInfo value) => new { value.Id, value.Name, value.Description,
        value.CreatedAt, value.UpdatedAt, default_sort = SortResult(value.DefaultSort) };
    private static object Field(string collectionId, StoredField f) => new { f.Id, collectionId,
        f.Name, f.Description, f.Required, data_type = f.Kind.ToString(),
        default_value = f.DefaultValue is null ? (JsonElement?)null : JsonSerializer.Deserialize<JsonElement>(f.DefaultValue),
        f.Options };
    private static object Record(string collectionId, StoredRecord r) => new { r.Id, collectionId,
        r.CreatedAt, r.UpdatedAt, r.Values };
}

internal sealed record ApiReply(int Status, JsonElement Body);
