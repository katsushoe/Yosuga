using System.Text.Json;
using Xunit;
using Yosuga.Core;
using Yosuga.Server.Control;
using Yosuga.Server.Persistence;

namespace Yosuga.Server.Tests;

public sealed class DatabaseTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("yosuga-tests-").FullName;

    [Fact]
    public void InitializationDoesNotRecreateLostDatabase()
    {
        var database = CreateDatabase();
        Assert.Equal(InstallDatabase.Initialize(root, database), InstallDatabase.Initialize(root, database));
        using (var connection = database.Open())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT count(*) FROM __EFMigrationsHistory";
            Assert.Equal(1L, command.ExecuteScalar());
        }
        File.Delete(database.Path);
        Assert.Equal("DATABASE_MISSING",
            Assert.Throws<InvalidOperationException>(() => InstallDatabase.Initialize(root, database)).Message);
        Assert.False(File.Exists(database.Path));
    }

    [Fact]
    public void BatchRollsBackOnInvalidFieldAndPreservesExactDecimal()
    {
        var store = new RecordStore(CreateDatabase());
        var collection = store.CreateCollection(" Ledger ");
        var field = store.CreateField(collection, "Amount", FieldKind.Decimal, true);
        Assert.Throws<ArgumentException>(() => store.CreateRecords(collection,
            [Values(field.Id, "\"1\""), Values(field.Id, "\"1.23456789012345678901234567891\"")]));
        Assert.Empty(store.Search(collection).Items);

        var ids = store.CreateRecords(collection, [Values(field.Id, "\"79228162514264337593543950335\""),
            Values(field.Id, "\"-2.50\""), Values(field.Id, "\"10.00\"")]);
        var page = store.Search(collection, filters: [new RecordFilter(field.Id, "gt", Parse("\"0\""))],
            sort: new RecordSort(field.Id), limit: 1);
        var record = Assert.Single(page.Items);
        Assert.Equal(ids[2], record.Id);
        Assert.Equal("10", record.Values[field.Id]!.Value.GetString());
        Assert.Equal(1, page.NextOffset);
        var maximum = Assert.Single(store.Search(collection, sort: new RecordSort(field.Id, true), limit: 1).Items);
        Assert.Equal("79228162514264337593543950335", maximum.Values[field.Id]!.Value.GetString());
    }

    [Fact]
    public void SearchDistinguishesEmptyTextMissingValuesAndLiteralWildcards()
    {
        var store = new RecordStore(CreateDatabase());
        var collection = store.CreateCollection("Search");
        var field = store.CreateField(collection, "Title", FieldKind.Text, false);
        IReadOnlyDictionary<string, JsonElement> missing = new Dictionary<string, JsonElement>();
        var ids = store.CreateRecords(collection,
            [missing, Values(field.Id, "\"\""), Values(field.Id, "\"Å%_\"")]);

        Assert.Equal(ids[0], Assert.Single(store.Search(collection, filters:
            [new RecordFilter(field.Id, "eq", Parse("null"))]).Items).Id);
        Assert.Equal(ids[1], Assert.Single(store.Search(collection, filters:
            [new RecordFilter(field.Id, "eq", Parse("\"\""))]).Items).Id);
        Assert.Equal(ids[2], Assert.Single(store.Search(collection, keyword: "å%_").Items).Id);
        Assert.Equal(ids[1], Assert.Single(store.Search(collection, filters:
            [new RecordFilter(field.Id, "not_contains", Parse("\"%\""))]).Items).Id);
    }

    [Fact]
    public void RequiredFieldChangesAndBatchDeletionAreAtomic()
    {
        var store = new RecordStore(CreateDatabase());
        var collection = store.CreateCollection("Required values");
        var field = store.CreateField(collection, "Choice", FieldKind.SingleSelect,
            false, optionNames: ["A", "B"]);
        var option = field.Options[0].Id;
        var ids = store.CreateRecords(collection,
            [new Dictionary<string, JsonElement>(), Values(field.Id, JsonSerializer.Serialize(option))]);
        Assert.Throws<InvalidOperationException>(() =>
            store.ChangeFieldValidation(collection, field.Id, true, Parse("null")));
        store.ChangeFieldValidation(collection, field.Id, true, Parse(JsonSerializer.Serialize(option)));
        Assert.Throws<InvalidOperationException>(() => store.DeleteOption(collection, field.Id, option));
        Assert.Throws<KeyNotFoundException>(() => store.DeleteRecords(collection, [ids[0], Guid.NewGuid().ToString()]));
        Assert.All(store.Search(collection).Items, item =>
            Assert.Equal(option, item.Values[field.Id]!.Value.GetString()));
        Assert.Equal(2, store.Search(collection).Items.Count);
    }

    [Fact]
    public void CatalogReorderingAndDeletionPreserveCollectionBoundaries()
    {
        var store = new RecordStore(CreateDatabase());
        var first = store.CreateCollection("First");
        var second = store.CreateCollection("Second");
        var field = store.CreateField(first, "Title", FieldKind.Text, false);
        var foreign = store.CreateField(second, "Title", FieldKind.Text, false);
        var other = store.CreateField(first, "Body", FieldKind.LongText, false);

        store.ReorderCollections([second, first]);
        Assert.Equal(new[] { second, first }, store.ListCollections().Select(c => c.Id));
        store.ReorderFields(first, [other.Id, field.Id]);
        Assert.Throws<ArgumentException>(() => store.ReorderFields(first, [field.Id, foreign.Id]));
        Assert.Equal(new[] { other.Id, field.Id }, store.ListFields(first).Select(f => f.Id));

        store.UpdateCollection(first, name: "Retitled", defaultSort: new RecordSort(field.Id));
        store.RenameField(first, field.Id, "Heading", "Description");
        Assert.Equal("Retitled", store.GetCollection(first).Name);
        Assert.Equal("Heading", store.ListFields(first)[1].Name);
        store.CreateRecords(first, [Values(field.Id, "\"value\"")]);
        store.DeleteField(first, field.Id);
        Assert.Equal("created_at", store.GetCollection(first).DefaultSort.Key);
        Assert.DoesNotContain(field.Id, Assert.Single(store.Search(first).Items).Values.Keys);
        store.DeleteCollection(first);
        Assert.Equal(second, Assert.Single(store.ListCollections()).Id);
    }

    [Fact]
    public void RenamedAndReorderedOptionsRemainSearchable()
    {
        var store = new RecordStore(CreateDatabase());
        var collection = store.CreateCollection("Choices");
        var field = store.CreateField(collection, "Tags", FieldKind.MultiSelect, false, optionNames: ["A"]);
        var a = field.Options[0].Id;
        var b = store.AddOption(collection, field.Id, "B").Id;
        store.CreateRecords(collection, [Values(field.Id, JsonSerializer.Serialize(new[] { a, b }))]);
        Assert.Throws<ArgumentException>(() => store.RenameOption(collection, field.Id, b, "a"));
        store.RenameOption(collection, field.Id, b, "Renamed");
        store.ReorderOptions(collection, field.Id, [b, a]);
        var record = Assert.Single(store.Search(collection, keyword: "renamed").Items);
        Assert.Equal(new[] { b, a }, record.Values[field.Id]!.Value.EnumerateArray().Select(v => v.GetString()));
    }

    [Fact]
    public async Task StopDrainsRequestsAlreadyAccepted()
    {
        var lifecycle = new ServerLifecycle();
        lifecycle.Start();
        using var request = lifecycle.TryEnter(isMcp: true);
        Assert.NotNull(request);
        Assert.True(lifecycle.SetPaused(true));
        Assert.Null(lifecycle.TryEnter(isMcp: true));
        using (var webRequest = lifecycle.TryEnter(isMcp: false))
            Assert.NotNull(webRequest);
        var stop = lifecycle.StopAsync();
        Assert.False(stop.IsCompleted);
        Assert.Null(lifecycle.TryEnter(isMcp: false));
        request.Dispose();
        await stop.WaitAsync(TimeSpan.FromSeconds(5));
        lifecycle.MarkStopped();
        Assert.Equal(ServerState.Stopped, lifecycle.State);
    }

    private YosugaDatabase CreateDatabase()
    {
        var database = new YosugaDatabase(Path.Combine(root, "data", "yosuga.db"));
        InstallDatabase.Initialize(root, database);
        return database;
    }

    private static JsonElement Parse(string json) => JsonSerializer.Deserialize<JsonElement>(json);
    private static IReadOnlyDictionary<string, JsonElement> Values(string field, string value) =>
        new Dictionary<string, JsonElement> { [field] = Parse(value) };

    public void Dispose() => Directory.Delete(root, recursive: true);
}
