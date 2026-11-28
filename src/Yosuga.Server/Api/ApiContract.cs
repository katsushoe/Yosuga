using System.Text.Json;
using System.Text.RegularExpressions;

namespace Yosuga.Server.Api;

internal sealed class ApiContract
{
    private readonly JsonElement definitions;

    public ApiContract()
    {
        using var stream = typeof(ApiContract).Assembly.GetManifestResourceStream("Yosuga.Api.V1")!;
        using var doc = JsonDocument.Parse(stream);
        definitions = doc.RootElement.GetProperty("$defs").Clone();
        Operations = doc.RootElement.GetProperty("x-operations").EnumerateObject().Select(entry =>
        {
            var route = entry.Value.GetProperty("http");
            return new ApiOperation(entry.Name, route.GetProperty("method").GetString()!,
                route.GetProperty("path").GetString()!, entry.Value.GetProperty("mcp").GetBoolean(),
                Key(entry.Value.GetProperty("input")),
                route.TryGetProperty("input", out var input) ? Key(input) : null,
                Key(entry.Value.GetProperty("output")));
        }).ToArray();
    }

    public IReadOnlyList<ApiOperation> Operations { get; }

    private static string Key(JsonElement reference) => reference.GetProperty("$ref").GetString()!.Split('/')[^1];

    public JsonElement Schema(string key)
    {
        var schema = definitions.GetProperty(key);
        var entries = schema.EnumerateObject()
            .ToDictionary(p => p.Name, p => (object)p.Value.Clone());
        var referenced = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        CollectReferences(schema, referenced);
        if (referenced.Count != 0) entries["$defs"] = referenced;
        if (!entries.ContainsKey("type")) entries["type"] = "object";
        return JsonSerializer.SerializeToElement(entries);
    }

    private void CollectReferences(JsonElement value, Dictionary<string, JsonElement> referenced)
    {
        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray()) CollectReferences(item, referenced);
        }
        if (value.ValueKind != JsonValueKind.Object) return;
        if (value.TryGetProperty("$ref", out var reference))
        {
            var key = reference.GetString()!.Split('/')[^1];
            var definition = definitions.GetProperty(key);
            if (referenced.TryAdd(key, definition)) CollectReferences(definition, referenced);
        }
        foreach (var property in value.EnumerateObject()) CollectReferences(property.Value, referenced);
    }

    public bool Accepts(string key, JsonElement value) => Matches(definitions.GetProperty(key), value);

    private bool Matches(JsonElement schema, JsonElement value)
    {
        if (schema.TryGetProperty("$ref", out var reference))
            return Matches(definitions.GetProperty(reference.GetString()!.Split('/')[^1]), value);
        if (schema.TryGetProperty("enum", out var items) && !items.EnumerateArray().Any(i => JsonElement.DeepEquals(i, value)))
            return false;
        if (schema.TryGetProperty("anyOf", out var any) && !any.EnumerateArray().Any(s => Matches(s, value)))
            return false;
        if (schema.TryGetProperty("type", out var type))
        {
            var valid = type.ValueKind == JsonValueKind.Array
                ? type.EnumerateArray().Any(t => IsType(t.GetString()!, value))
                : IsType(type.GetString()!, value);
            if (!valid) return false;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Object => MatchObject(schema, value),
            JsonValueKind.Array => MatchArray(schema, value),
            JsonValueKind.String => !schema.TryGetProperty("pattern", out var pattern) ||
                Regex.IsMatch(value.GetString()!, pattern.GetString()!, RegexOptions.CultureInvariant),
            JsonValueKind.Number => Within(schema, value.GetDouble(), "minimum", "maximum"),
            _ => true
        };
    }

    private bool MatchObject(JsonElement schema, JsonElement value)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var hasProperties = schema.TryGetProperty("properties", out var properties);
        foreach (var property in value.EnumerateObject())
        {
            if (!names.Add(property.Name)) return false;
            if (schema.TryGetProperty("propertyNames", out var nameSchema) &&
                !Matches(nameSchema, JsonSerializer.SerializeToElement(property.Name))) return false;
            if (hasProperties && properties.TryGetProperty(property.Name, out var propertySchema))
            {
                if (!Matches(propertySchema, property.Value)) return false;
            }
            else if (schema.TryGetProperty("additionalProperties", out var additional) &&
                (additional.ValueKind == JsonValueKind.False ||
                    additional.ValueKind == JsonValueKind.Object && !Matches(additional, property.Value)))
                return false;
        }
        return !schema.TryGetProperty("required", out var required) ||
            required.EnumerateArray().All(n => names.Contains(n.GetString()!));
    }

    private bool MatchArray(JsonElement schema, JsonElement value)
    {
        if (!Within(schema, value.GetArrayLength(), "minItems", "maxItems")) return false;
        if (schema.TryGetProperty("uniqueItems", out var unique) && unique.GetBoolean() &&
            value.EnumerateArray().Select(e => e.GetRawText()).Distinct().Count() != value.GetArrayLength())
            return false;
        return !schema.TryGetProperty("items", out var item) || value.EnumerateArray().All(e => Matches(item, e));
    }

    private static bool Within(JsonElement schema, double value, string min, string max) =>
        (!schema.TryGetProperty(min, out var lower) || value >= lower.GetDouble()) &&
        (!schema.TryGetProperty(max, out var upper) || value <= upper.GetDouble());

    private static bool IsType(string type, JsonElement value) => type switch
    {
        "object" => value.ValueKind == JsonValueKind.Object,
        "string" => value.ValueKind == JsonValueKind.String,
        "array" => value.ValueKind == JsonValueKind.Array,
        "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _),
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "null" => value.ValueKind == JsonValueKind.Null,
        _ => false
    };
}

internal sealed record ApiOperation(string Name, string Method, string Path, bool Mcp, string Input,
    string? HttpInput, string Output);
