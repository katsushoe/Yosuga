using System.Text.Json;
using Microsoft.Data.Sqlite;
using Yosuga.Core;

namespace Yosuga.Server.Persistence;

public sealed partial class RecordStore
{
    public SelectOption AddOption(string collectionId, string fieldId, string name) =>
        Write((db, tx) =>
        {
            var field = RequireSelectField(db, tx, collectionId, fieldId);
            var option = new SelectOption(Guid.NewGuid().ToString(), FieldValues.NormalizeName(name));
            ValidateOptionName(field, option);
            SaveOptions(db, tx, fieldId, [..field.Options, option]);
            return option;
        });

    public SelectOption RenameOption(string collectionId, string fieldId, string optionId, string name) =>
        Write((db, tx) =>
        {
            var field = RequireSelectField(db, tx, collectionId, fieldId);
            if (!field.Options.Any(option => option.Id == optionId))
                throw new KeyNotFoundException("OPTION_NOT_FOUND");
            var renamed = new SelectOption(optionId, FieldValues.NormalizeName(name));
            ValidateOptionName(field, renamed);
            SaveOptions(db, tx, fieldId, field.Options.Select(o => o.Id == optionId ? renamed : o).ToArray());
            return renamed;
        });

    public void ReorderOptions(string collectionId, string fieldId, IReadOnlyList<string> optionIds) =>
        Write((db, tx) =>
        {
            var field = RequireSelectField(db, tx, collectionId, fieldId);
            var byId = field.Options.ToDictionary(option => option.Id);
            RequirePermutation(byId.Keys.ToArray(), optionIds);
            var options = optionIds.Select(id => byId[id]).ToArray();
            SaveOptions(db, tx, fieldId, options);
            if (field.Kind != FieldKind.MultiSelect)
                return options.Length;

            // Selection order is part of the serialized value. Reorder existing selections too.
            var values = new List<(string RecordId, string Value)>();
            using (var query = Command(db, tx, "SELECT RecordId,ValueJson FROM RecordValues WHERE FieldId=$id",
                ("$id", fieldId)))
            using (var reader = query.ExecuteReader())
                while (reader.Read())
                    values.Add((reader.GetString(0), reader.GetString(1)));

            foreach (var (recordId, value) in values)
                SetValue(db, tx, collectionId, recordId, fieldId, NormalizeSelection(value, optionIds));
            if (field.DefaultValue is not null)
                Execute(db, tx, "UPDATE Fields SET DefaultValueJson=$value WHERE Id=$id",
                    ("$value", NormalizeSelection(field.DefaultValue, optionIds)), ("$id", fieldId));
            return options.Length;
        });

    private static string? NormalizeSelection(string json, IReadOnlyList<string> options)
    {
        using var document = JsonDocument.Parse(json);
        return FieldValues.Normalize(FieldKind.MultiSelect, document.RootElement, false, options);
    }

    private static StoredField RequireSelectField(SqliteConnection db, SqliteTransaction tx,
        string collectionId, string fieldId)
    {
        var field = FindField(db, tx, collectionId, fieldId);
        return field.Kind is FieldKind.SingleSelect or FieldKind.MultiSelect
            ? field : throw new ArgumentException("INVALID_ARGUMENT", nameof(fieldId));
    }

    private static void ValidateOptionName(StoredField field, SelectOption option)
    {
        if (field.Options.Any(o => o.Id != option.Id &&
            o.Name.Equals(option.Name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("DUPLICATE_OPTION_NAME", nameof(option));
    }

    private static void SaveOptions(SqliteConnection db, SqliteTransaction tx, string fieldId,
        IReadOnlyList<SelectOption> options) =>
        Execute(db, tx, "UPDATE Fields SET OptionsJson=$value WHERE Id=$id",
            ("$value", JsonSerializer.Serialize(options, JsonSerializerOptions.Web)), ("$id", fieldId));

    public void ChangeFieldValidation(string collectionId, string fieldId, bool required, JsonElement defaultValue) =>
        UpdateField(collectionId, fieldId, null, null, required, defaultValue);

    public void UpdateField(string collectionId, string fieldId, string? name, string? description,
        bool? required, JsonElement? defaultValue) =>
        Write((db, tx) =>
        {
            var field = FindField(db, tx, collectionId, fieldId);
            var actualRequired = required ?? field.Required;
            var normalizedName = name is null ? null : FieldValues.NormalizeName(name);
            var value = defaultValue is { } specified
                ? FieldValues.Normalize(field.Kind, specified, false, field.Options.Select(o => o.Id).ToArray())
                : field.DefaultValue;
            if (actualRequired && !field.Required)
            {
                using var missing = Command(db, tx, """
                    SELECT r.Id FROM Records r WHERE r.CollectionId=$c AND NOT EXISTS (
                        SELECT 1 FROM RecordValues v WHERE v.RecordId=r.Id AND v.FieldId=$f)
                    """, ("$c", collectionId), ("$f", fieldId));
                using var reader = missing.ExecuteReader();
                var records = new List<string>();
                while (reader.Read()) records.Add(reader.GetString(0));
                reader.Close();
                if (value is null && records.Count > 0)
                    throw new InvalidOperationException("REQUIRED_VALUE_WOULD_BE_NULL");
                foreach (var record in records)
                    SetAndTouch(db, tx, collectionId, record, fieldId, value);
            }
            return Execute(db, tx, """
                UPDATE Fields SET IsRequired=$required,DefaultValueJson=$v,Name=COALESCE($name,Name),
                NameKey=COALESCE($key,NameKey),Description=COALESCE($description,Description) WHERE Id=$f
                """, ("$required", actualRequired), ("$v", value), ("$f", fieldId),
                ("$name", normalizedName), ("$key", normalizedName?.ToUpperInvariant()),
                ("$description", description));
        });

    public void DeleteOption(string collectionId, string fieldId, string optionId) =>
        Write((db, tx) =>
        {
            var field = FindField(db, tx, collectionId, fieldId);
            if (field.Kind is not (FieldKind.SingleSelect or FieldKind.MultiSelect) ||
                !field.Options.Any(o => o.Id == optionId))
                throw new ArgumentException("INVALID_ARGUMENT", nameof(optionId));
            var options = field.Options.Where(o => o.Id != optionId).ToArray();
            var changes = new List<(string Record, string? Value)>();
            using (var query = Command(db, tx, "SELECT RecordId,ValueJson FROM RecordValues WHERE FieldId=$f",
                ("$f", fieldId)))
            using (var reader = query.ExecuteReader())
            {
                while (reader.Read())
                {
                    var original = reader.GetString(1);
                    var updated = RemoveOption(original, field.Kind, optionId);
                    if (updated == original)
                        continue;
                    if (updated is null && field.Required)
                        throw new InvalidOperationException("REQUIRED_VALUE_WOULD_BE_NULL");
                    changes.Add((reader.GetString(0), updated));
                }
            }
            foreach (var (record, value) in changes)
                SetAndTouch(db, tx, collectionId, record, fieldId, value);
            return Execute(db, tx, "UPDATE Fields SET OptionsJson=$o,DefaultValueJson=$v WHERE Id=$f",
                ("$o", JsonSerializer.Serialize(options, JsonSerializerOptions.Web)),
                ("$v", RemoveOption(field.DefaultValue, field.Kind, optionId)), ("$f", fieldId));
        });

    private static StoredField FindField(SqliteConnection db, SqliteTransaction tx, string collection, string field)
    {
        RequireCollection(db, tx, collection);
        return ReadFields(db, tx, collection).Find(item => item.Id == field)
            ?? throw new KeyNotFoundException("FIELD_NOT_FOUND");
    }

    private static string? RemoveOption(string? json, FieldKind kind, string removed)
    {
        if (json is null)
            return null;
        using var document = JsonDocument.Parse(json);
        var value = document.RootElement;
        if (kind == FieldKind.SingleSelect)
            return value.GetString() == removed ? null : json;
        var ids = value.EnumerateArray().Select(v => v.GetString()).ToArray();
        if (!ids.Contains(removed))
            return json;
        var kept = ids.Where(id => id != removed).ToArray();
        return kept.Length == 0 ? null : JsonSerializer.Serialize(kept);
    }

    private static void SetAndTouch(SqliteConnection db, SqliteTransaction tx, string collectionId,
        string recordId, string fieldId, string? value)
    {
        if (SetValue(db, tx, collectionId, recordId, fieldId, value) > 0)
            Execute(db, tx, "UPDATE Records SET UpdatedAt=$now WHERE Id=$r",
                ("$now", Timestamp()), ("$r", recordId));
    }
}
