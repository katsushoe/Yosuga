using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Yosuga.Core;

public static partial class FieldValues
{
    public static string NormalizeName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var normalized = name.Trim();
        return normalized.Length > 0 ? normalized : throw Invalid();
    }

    public static string? Normalize(FieldKind kind, JsonElement input, bool required,
        IReadOnlyList<string>? optionIds = null)
    {
        optionIds ??= [];
        var value = input.ValueKind == JsonValueKind.Null ? null : kind switch
        {
            FieldKind.Boolean when input.ValueKind is JsonValueKind.True or JsonValueKind.False =>
                input.GetRawText(),
            FieldKind.MultiSelect when input.ValueKind == JsonValueKind.Array =>
                NormalizeOptions(input, optionIds),
            _ when input.ValueKind == JsonValueKind.String =>
                JsonSerializer.Serialize(NormalizeString(kind, input.GetString()!, optionIds)),
            _ => throw Invalid()
        };

        return required && value is null ? throw Invalid() : value;
    }

    private static string NormalizeString(FieldKind kind, string input, IReadOnlyList<string> options)
    {
        var culture = CultureInfo.InvariantCulture;
        return kind switch
        {
            FieldKind.Text or FieldKind.LongText => input,
            FieldKind.Integer when IntegerPattern().IsMatch(input) &&
                long.TryParse(input, NumberStyles.AllowLeadingSign, culture, out var integer) =>
                integer.ToString(culture),
            FieldKind.Decimal => NormalizeDecimal(input),
            FieldKind.Date when DateOnly.TryParseExact(input, "yyyy-MM-dd", culture,
                DateTimeStyles.None, out var date) => date.ToString("yyyy-MM-dd", culture),
            FieldKind.DateTime when UtcPattern().IsMatch(input) && DateTimeOffset.TryParseExact(input,
                ["yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'"], culture,
                DateTimeStyles.AssumeUniversal, out var timestamp) =>
                timestamp.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", culture),
            FieldKind.SingleSelect when options.Contains(input, StringComparer.Ordinal) => input,
            FieldKind.URL when Uri.TryCreate(input, UriKind.Absolute, out var uri) &&
                uri.Scheme is "http" or "https" => input,
            FieldKind.Email when System.Net.Mail.MailAddress.TryCreate(input, out var address) &&
                address.Address == input && address.DisplayName.Length == 0 => input,
            _ => throw Invalid()
        };
    }

    private static string? NormalizeOptions(JsonElement input, IReadOnlyList<string> options)
    {
        var selected = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in input.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String ||
                item.GetString() is not { } id || !options.Contains(id, StringComparer.Ordinal))
                throw Invalid();
            selected.Add(id);
        }

        return selected.Count == 0 ? null : JsonSerializer.Serialize(options.Where(selected.Contains));
    }

    private static string NormalizeDecimal(string input)
    {
        if (!DecimalPattern().IsMatch(input))
            throw Invalid();

        var negative = input.StartsWith('-');
        var parts = input.TrimStart('-', '+').Split('.');
        var whole = parts[0].TrimStart('0');
        var fraction = parts.Length == 2 ? parts[1].TrimEnd('0') : "";
        var digits = (whole + fraction).TrimStart('0');
        if (digits.Length == 0)
            return "0";

        if (fraction.Length > 28 || digits.Length > 29 ||
            BigInteger.Parse(digits, CultureInfo.InvariantCulture) > MaximumDecimalCoefficient)
            throw Invalid();

        return (negative ? "-" : "") + (whole.Length == 0 ? "0" : whole) +
            (fraction.Length == 0 ? "" : "." + fraction);
    }

    private static readonly BigInteger MaximumDecimalCoefficient = (BigInteger.One << 96) - 1;

    private static ArgumentException Invalid() => new("Invalid field value.");

    [GeneratedRegex(@"\A[+-]?[0-9]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex IntegerPattern();

    [GeneratedRegex(@"\A[+-]?[0-9]+(?:\.[0-9]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex DecimalPattern();

    [GeneratedRegex(@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?Z\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex UtcPattern();
}
