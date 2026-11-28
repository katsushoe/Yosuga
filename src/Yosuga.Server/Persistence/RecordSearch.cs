using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Yosuga.Core;

namespace Yosuga.Server.Persistence;

public sealed record RecordFilter(string FieldId, string Operator, JsonElement Value);
public sealed record RecordSort(string Key, bool Descending = false);
public sealed record RecordPage(IReadOnlyList<StoredRecord> Items, int? NextOffset);

public sealed partial class RecordStore
{
    public StoredRecord GetRecord(string collectionId, string recordId)
    {
        using var db = database.Open();
        using var tx = db.BeginTransaction(deferred: true);
        RequireCollection(db, tx, collectionId);
        var fields = ReadFields(db, tx, collectionId);
        using var command = Command(db, tx, """
            SELECT r.Id,r.CreatedAt,r.UpdatedAt,(
                SELECT json_group_object(FieldId,json(ValueJson)) FROM RecordValues WHERE RecordId=r.Id
            ) FROM Records r WHERE r.CollectionId=$c AND r.Id=$r
            """, ("$c", collectionId), ("$r", recordId));
        using var reader = command.ExecuteReader();
        return reader.Read() ? DecodeRecord(reader, fields) : throw new KeyNotFoundException("RECORD_NOT_FOUND");
    }

    public RecordPage Search(string collectionId, string? keyword = null,
        IReadOnlyList<RecordFilter>? filters = null, RecordSort? sort = null, int offset = 0, int limit = 100)
    {
        if (offset < 0 || limit is < 1 or > 200)
            throw new ArgumentOutOfRangeException(nameof(offset));
        using var db = database.Open();
        using var tx = db.BeginTransaction(deferred: true);
        RequireCollection(db, tx, collectionId);
        var fields = ReadFields(db, tx, collectionId);
        var byId = fields.ToDictionary(f => f.Id);
        using var command = Command(db, tx, "", ("$c", collectionId), ("$offset", offset),
            ("$take", limit + 1));
        var clauses = new List<string> { "r.CollectionId=$c" };
        db.CreateFunction<string?, string, string, long>("yosuga_filter",
            (stored, op, expected) => FilterMatch(stored, op, expected), isDeterministic: true);
        db.CreateFunction<string, string, string, long>("yosuga_keyword",
            (value, text, id) => KeywordMatch(value, text, byId[id]), isDeterministic: true);
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            command.Parameters.AddWithValue("$keyword", keyword.Trim());
            clauses.Add("""
                EXISTS (SELECT 1 FROM RecordValues v WHERE v.RecordId=r.Id
                    AND yosuga_keyword(v.ValueJson, $keyword, v.FieldId)=1)
                """);
        }
        foreach (var filter in filters ?? [])
        {
            if (!byId.TryGetValue(filter.FieldId, out var field))
                throw new ArgumentException("INVALID_ARGUMENT", nameof(filters));
            var validated = ValidateFilter(field, filter);
            var index = clauses.Count;
            var expression = ValueExpression(command, $"$field{index}", field.Id);
            command.Parameters.AddWithValue($"$op{index}", field.Kind + ":" + filter.Operator);
            command.Parameters.AddWithValue($"$expected{index}", validated);
            clauses.Add($"yosuga_filter({expression}, $op{index}, $expected{index})=1");
        }
        sort ??= ReadDefaultSort(db, tx, collectionId);
        var order = GetOrderExpression(db, command, sort.Key, byId);
        var direction = sort.Descending ? "DESC" : "ASC";
        command.CommandText = $"""
            SELECT r.Id,r.CreatedAt,r.UpdatedAt,COALESCE((
                SELECT json_group_object(FieldId,json(ValueJson)) FROM RecordValues WHERE RecordId=r.Id
            ),$empty)
            FROM Records r WHERE {string.Join(" AND ", clauses)}
            ORDER BY ({order}) IS NULL, {order} {direction}, r.Id ASC
            LIMIT $take OFFSET $offset
            """;
        command.Parameters.AddWithValue("$empty", "{}");
        using var reader = command.ExecuteReader();
        var records = new List<StoredRecord>();
        while (reader.Read())
            records.Add(DecodeRecord(reader, fields));
        if (records.Count <= limit)
            return new RecordPage(records, null);

        records.RemoveAt(limit);
        return new RecordPage(records, offset <= int.MaxValue - limit ? offset + limit : null);
    }

    private static StoredRecord DecodeRecord(SqliteDataReader reader, IReadOnlyList<StoredField> fields)
    {
        var stored = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(reader.GetString(3))!;
        var values = fields.ToDictionary(f => f.Id,
            f => stored.TryGetValue(f.Id, out var value) ? (JsonElement?)value : null);
        return new StoredRecord(reader.GetString(0), reader.GetString(1), reader.GetString(2), values);
    }

    private static RecordSort ReadDefaultSort(SqliteConnection db, SqliteTransaction tx, string collectionId)
    {
        using var command = Command(db, tx,
            "SELECT DefaultSortJson FROM Collections WHERE Id=$c", ("$c", collectionId));
        using var doc = JsonDocument.Parse((string)command.ExecuteScalar()!);
        return new RecordSort(doc.RootElement.GetProperty("key").GetString()!,
            doc.RootElement.GetProperty("direction").GetString() == "desc");
    }

    private static string ValueExpression(SqliteCommand command, string parameter, string fieldId)
    {
        command.Parameters.AddWithValue(parameter, fieldId);
        return $"(SELECT v.ValueJson FROM RecordValues v WHERE v.RecordId=r.Id AND v.FieldId={parameter})";
    }

    private static string GetOrderExpression(SqliteConnection db, SqliteCommand command, string key,
        IReadOnlyDictionary<string, StoredField> fields)
    {
        if (key == "created_at") return "r.CreatedAt";
        if (key == "updated_at") return "r.UpdatedAt";
        if (!fields.TryGetValue(key, out var field))
            throw new ArgumentException("INVALID_ARGUMENT", nameof(key));
        db.CreateCollation("YOSUGA_FIELD", (a, b) => Compare(field.Kind, a!, b!, field.Options));
        return ValueExpression(command, "$sort", key) + " COLLATE YOSUGA_FIELD";
    }

    private static string ValidateFilter(StoredField field, RecordFilter filter)
    {
        var op = filter.Operator;
        var equality = op is "eq" or "ne";
        var text = field.Kind is FieldKind.Text or FieldKind.LongText or FieldKind.URL or FieldKind.Email;
        var ordered = field.Kind is FieldKind.Integer or FieldKind.Decimal or FieldKind.Date or FieldKind.DateTime;
        var contains = op is "contains" or "not_contains";
        var options = field.Options.Select(o => o.Id).ToArray();
        if (filter.Value.ValueKind == JsonValueKind.Null)
            return equality ? "null" : throw new ArgumentException("INVALID_ARGUMENT");
        if (contains && field.Kind == FieldKind.MultiSelect)
            return FieldValues.Normalize(FieldKind.SingleSelect, filter.Value, true, options)!;
        if (contains && text && filter.Value.ValueKind == JsonValueKind.String &&
            filter.Value.GetString() is { Length: > 0 })
            return filter.Value.GetRawText();
        if (!equality && !(ordered && op is "gt" or "gte" or "lt" or "lte"))
            throw new ArgumentException("INVALID_ARGUMENT");
        return FieldValues.Normalize(field.Kind, filter.Value, false, options) ??
            throw new ArgumentException("INVALID_ARGUMENT");
    }

    private static long FilterMatch(string? stored, string specification, string expected)
    {
        var parts = specification.Split(':', 2);
        var op = parts[1];
        if (expected == "null")
            return (op == "eq" ? stored is null : stored is not null) ? 1 : 0;
        if (stored is null)
            return 0;
        var kind = Enum.Parse<FieldKind>(parts[0]);
        using var left = JsonDocument.Parse(stored);
        using var right = JsonDocument.Parse(expected);
        if (op is "contains" or "not_contains")
        {
            var found = kind == FieldKind.MultiSelect
                ? left.RootElement.EnumerateArray().Any(v => v.GetString() == right.RootElement.GetString())
                : left.RootElement.GetString()!.Contains(right.RootElement.GetString()!,
                    StringComparison.OrdinalIgnoreCase);
            return found == (op == "contains") ? 1 : 0;
        }
        var comparison = Compare(kind, stored, expected, null);
        return (op switch
        {
            "eq" => comparison == 0, "ne" => comparison != 0,
            "gt" => comparison > 0, "gte" => comparison >= 0,
            "lt" => comparison < 0, "lte" => comparison <= 0,
            _ => false
        }) ? 1 : 0;
    }

    private static int Compare(FieldKind kind, string a, string b, IReadOnlyList<SelectOption>? options)
    {
        using var left = JsonDocument.Parse(a);
        using var right = JsonDocument.Parse(b);
        var x = left.RootElement;
        var y = right.RootElement;
        return kind switch
        {
            FieldKind.Integer => long.Parse(x.GetString()!, CultureInfo.InvariantCulture)
                .CompareTo(long.Parse(y.GetString()!, CultureInfo.InvariantCulture)),
            FieldKind.Decimal => decimal.Parse(x.GetString()!, CultureInfo.InvariantCulture)
                .CompareTo(decimal.Parse(y.GetString()!, CultureInfo.InvariantCulture)),
            FieldKind.Boolean => x.GetBoolean().CompareTo(y.GetBoolean()),
            FieldKind.Date or FieldKind.DateTime => string.CompareOrdinal(x.GetString(), y.GetString()),
            FieldKind.SingleSelect when options is not null => Rank(x.GetString(), options)
                .CompareTo(Rank(y.GetString(), options)),
            FieldKind.SingleSelect => string.CompareOrdinal(x.GetString(), y.GetString()),
            FieldKind.MultiSelect when options is not null => CompareSelections(x, y, options),
            FieldKind.MultiSelect => x.EnumerateArray().Select(v => v.GetString()).ToHashSet()
                .SetEquals(y.EnumerateArray().Select(v => v.GetString())) ? 0 : 1,
            _ => string.Compare(x.GetString(), y.GetString(), StringComparison.OrdinalIgnoreCase)
        };
    }

    private static int CompareSelections(JsonElement x, JsonElement y, IReadOnlyList<SelectOption> options)
    {
        var left = x.EnumerateArray().Select(v => Rank(v.GetString(), options)).Order().ToArray();
        var right = y.EnumerateArray().Select(v => Rank(v.GetString(), options)).Order().ToArray();
        for (var i = 0; i < Math.Min(left.Length, right.Length); i++)
            if (left[i] != right[i]) return left[i].CompareTo(right[i]);
        return left.Length.CompareTo(right.Length);
    }

    private static int Rank(string? id, IReadOnlyList<SelectOption> options)
    {
        for (var i = 0; i < options.Count; i++)
            if (options[i].Id == id) return i;
        return int.MaxValue;
    }

    private static long KeywordMatch(string value, string keyword, StoredField field)
    {
        using var doc = JsonDocument.Parse(value);
        var item = doc.RootElement;
        bool Matches(string? text) => text?.Contains(keyword, StringComparison.OrdinalIgnoreCase) == true;
        var match = field.Kind switch
        {
            FieldKind.SingleSelect => field.Options.Any(o => o.Id == item.GetString() && Matches(o.Name)),
            FieldKind.MultiSelect => item.EnumerateArray().Any(v =>
                field.Options.Any(o => o.Id == v.GetString() && Matches(o.Name))),
            FieldKind.Boolean => Matches(value),
            _ => Matches(item.GetString())
        };
        return match ? 1 : 0;
    }
}
