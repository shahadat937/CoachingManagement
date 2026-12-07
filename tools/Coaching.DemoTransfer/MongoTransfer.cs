using System.Text.Json;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Driver;

namespace Coaching.DemoTransfer;

public static class MongoTransfer
{
    private static readonly string[] BusinessCollections = ["devices", "punches"];
    private static readonly JsonWriterSettings Canonical = new() { OutputMode = JsonOutputMode.CanonicalExtendedJson };

    public static async Task<MongoSnapshot> ExportAsync(string uri, string database, CancellationToken ct = default)
    {
        try
        {
            var db = Open(uri, database);
            var snapshot = new MongoSnapshot();
            foreach (var name in BusinessCollections)
            {
                var rows = await ReadCollectionAsync(db, name, removePendingAudit: name == "devices", ct);
                snapshot.Collections.Add(name, rows);
            }
            return snapshot;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { throw Failure("export"); }
    }

    public static async Task CheckAsync(MongoSnapshot snapshot, string uri, string database, CancellationToken ct = default)
    {
        try
        {
            var documents = ParseBusinessSnapshot(snapshot);
            var db = Open(uri, database);
            await PingAsync(db, ct);
            await CheckDocumentsAsync(db, documents, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { throw Failure("conflict validation"); }
    }

    public static async Task<Dictionary<string, ImportCount>> ApplyAsync(
        MongoSnapshot snapshot, string uri, string database, CancellationToken ct = default)
    {
        try
        {
            var documents = ParseBusinessSnapshot(snapshot);
            var db = Open(uri, database);
            await PingAsync(db, ct);
            // Complete conflict validation before the first insert. Repeat each
            // document check at insertion time to detect intervening changes.
            await CheckDocumentsAsync(db, documents, ct);
            var counts = new Dictionary<string, ImportCount>(StringComparer.Ordinal);
            foreach (var name in BusinessCollections)
            {
                long added = 0, skipped = 0;
                var collection = db.GetCollection<BsonDocument>(name);
                foreach (var document in documents[name])
                {
                    if (await ExistingAsync(collection, name, document, ct))
                    {
                        skipped++;
                        continue;
                    }
                    try
                    {
                        await collection.InsertOneAsync(document, cancellationToken: ct);
                        added++;
                    }
                    catch (MongoWriteException exception) when (exception.WriteError.Category == ServerErrorCategory.DuplicateKey)
                    {
                        if (!await ExistingAsync(collection, name, document, ct)) throw;
                        skipped++;
                    }
                }
                counts.Add(name, new ImportCount(added, skipped, 0));
            }
            return counts;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { throw Failure("insert-only import; inspect the protected transfer journal and backup before retrying"); }
    }

    public static async Task BackupAsync(string uri, string database, string path, CancellationToken ct = default)
    {
        try
        {
            Program.AssertNoLinks(path);
            var db = Open(uri, database);
            var snapshot = new MongoSnapshot();
            using var cursor = await db.ListCollectionNamesAsync(cancellationToken: ct);
            var names = await cursor.ToListAsync(ct);
            foreach (var name in names.Order(StringComparer.Ordinal))
                snapshot.Collections.Add(name, await ReadCollectionAsync(db, name, removePendingAudit: false, ct));
            // The caller protects the parent directory. CreateNew preserves an
            // existing backup; canonical BSON JSON retains pending audit state.
            await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                8192, FileOptions.Asynchronous);
            await JsonSerializer.SerializeAsync(output, snapshot, cancellationToken: ct);
            await output.FlushAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { throw Failure("full collection backup; import was not started"); }
    }

    private static IMongoDatabase Open(string uri, string database)
    {
        if (database != "devices_db" || !uri.StartsWith("mongodb://", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("MongoDB transfer requires the dedicated local devices database.");
        var settings = MongoClientSettings.FromConnectionString(uri);
        var servers = settings.Servers.ToArray();
        if (servers.Length != 1 || servers[0].Host is not ("localhost" or "127.0.0.1" or "::1"))
            throw new InvalidOperationException("MongoDB transfer requires one loopback server.");
        settings.ServerSelectionTimeout = TimeSpan.FromSeconds(8);
        settings.ConnectTimeout = TimeSpan.FromSeconds(8);
        settings.SocketTimeout = TimeSpan.FromSeconds(30);
        settings.ApplicationName = "CareAcademyDemoTransfer";
        settings.RetryWrites = false;
        return new MongoClient(settings).GetDatabase(database);
    }

    private static async Task PingAsync(IMongoDatabase db, CancellationToken ct)
        => await db.RunCommandAsync<BsonDocument>(new BsonDocument("ping", 1), cancellationToken: ct);

    private static async Task<List<string>> ReadCollectionAsync(
        IMongoDatabase db, string name, bool removePendingAudit, CancellationToken ct)
    {
        var result = new List<string>();
        var options = new FindOptions<BsonDocument> { Sort = new BsonDocument("_id", 1), MaxTime = TimeSpan.FromSeconds(30) };
        using var cursor = await db.GetCollection<BsonDocument>(name)
            .FindAsync(FilterDefinition<BsonDocument>.Empty, options, ct);
        while (await cursor.MoveNextAsync(ct))
        {
            foreach (var source in cursor.Current)
            {
                var document = source.DeepClone().AsBsonDocument;
                if (removePendingAudit) document.Remove("_auditPending");
                result.Add(document.ToJson(Canonical));
            }
        }
        return result;
    }

    private static Dictionary<string, List<BsonDocument>> ParseBusinessSnapshot(MongoSnapshot snapshot)
    {
        if (snapshot.Collections.Count != BusinessCollections.Length ||
            !snapshot.Collections.Keys.Order(StringComparer.Ordinal).SequenceEqual(BusinessCollections.Order(StringComparer.Ordinal)))
            throw new InvalidOperationException("The MongoDB package has an unexpected collection set.");
        var result = new Dictionary<string, List<BsonDocument>>(StringComparer.Ordinal);
        foreach (var name in BusinessCollections)
        {
            var rows = new List<BsonDocument>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var serials = new HashSet<string>(StringComparer.Ordinal);
            foreach (var json in snapshot.Collections[name])
            {
                var document = BsonDocument.Parse(json);
                if (!document.TryGetValue("_id", out var id) || id.IsBsonNull || !ids.Add(id.ToJson(Canonical)))
                    throw new InvalidOperationException("The MongoDB package has a missing or duplicated identifier.");
                if (name == "devices")
                {
                    if (document.Contains("_auditPending"))
                        throw new InvalidOperationException("Device audit delivery state cannot be imported.");
                    var serial = Serial(document);
                    if (serial is not null && !serials.Add(serial))
                        throw new InvalidOperationException("The MongoDB package repeats a device serial.");
                }
                rows.Add(document);
            }
            result.Add(name, rows);
        }
        return result;
    }

    private static async Task CheckDocumentsAsync(IMongoDatabase db,
        Dictionary<string, List<BsonDocument>> documents, CancellationToken ct)
    {
        foreach (var name in BusinessCollections)
        {
            var collection = db.GetCollection<BsonDocument>(name);
            foreach (var document in documents[name])
                await ExistingAsync(collection, name, document, ct);
        }
    }

    private static async Task<bool> ExistingAsync(IMongoCollection<BsonDocument> collection,
        string name, BsonDocument document, CancellationToken ct)
    {
        var id = document["_id"];
        var existing = await collection.Find(new BsonDocument("_id", id)).FirstOrDefaultAsync(ct);
        if (existing is not null && !Equivalent(name, existing, document))
            throw new InvalidOperationException("An existing MongoDB identifier has different business values.");
        if (name == "devices" && Serial(document) is { } serial)
        {
            var serialFilter = new BsonDocument("$or", new BsonArray
            {
                new BsonDocument("Serial", serial), new BsonDocument("serial", serial)
            });
            var matching = await collection.Find(serialFilter).ToListAsync(ct);
            if (matching.Any(row => !row.TryGetValue("_id", out var otherId) ||
                !string.Equals(otherId.ToJson(Canonical), id.ToJson(Canonical), StringComparison.Ordinal)))
                throw new InvalidOperationException("An existing MongoDB device serial belongs to another identifier.");
        }
        return existing is not null;
    }

    private static string? Serial(BsonDocument document)
    {
        var upper = document.GetValue("Serial", BsonNull.Value);
        var lower = document.GetValue("serial", BsonNull.Value);
        if (!upper.IsBsonNull && !lower.IsBsonNull && !upper.Equals(lower))
            throw new InvalidOperationException("The device serial fields are ambiguous.");
        var value = upper.IsBsonNull ? lower : upper;
        if (value.IsBsonNull) return null;
        if (!value.IsString || string.IsNullOrWhiteSpace(value.AsString))
            throw new InvalidOperationException("A device serial is invalid.");
        return value.AsString;
    }

    private static bool Equivalent(string collection, BsonDocument existing, BsonDocument incoming)
    {
        var retained = existing.DeepClone().AsBsonDocument;
        if (collection == "devices") retained.Remove("_auditPending");
        return string.Equals(Normalize(retained).ToJson(Canonical), Normalize(incoming).ToJson(Canonical), StringComparison.Ordinal);
    }

    private static BsonValue Normalize(BsonValue value)
    {
        if (value is BsonDocument document)
            return new BsonDocument(document.Elements.OrderBy(element => element.Name, StringComparer.Ordinal)
                .Select(element => new BsonElement(element.Name, Normalize(element.Value))));
        if (value is BsonArray array) return new BsonArray(array.Select(Normalize));
        return value.DeepClone();
    }

    private static InvalidOperationException Failure(string operation)
        => new($"MongoDB {operation} failed. Connection settings, device keys, and document values were not displayed.");
}
