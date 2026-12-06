using System.Text.Json;
using Coaching.BuildingBlocks.Auditing;
using Coaching.BuildingBlocks.Contracts;
using Coaching.BuildingBlocks.Messaging.Auditing;
using Coaching.Devices.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Coaching.Devices.Infrastructure;

internal static class MongoAuditOutbox
{
    internal const string PendingField = "_auditPending";

    internal static BsonDocument CreateRegistrationDocument(Device device, AuditActor actor)
    {
        var document = device.ToBsonDocument();
        document[PendingField] = CreateEnvelope(device, actor);
        return document;
    }

    internal static BsonDocument CreateEnvelope(Device device, AuditActor actor)
    {
        var message = new AuditRecorded(Guid.NewGuid(), "devices", "devices", nameof(Device),
            device.Id.ToString("D"), AuditValuePolicy.Limit(device.Serial, 256), "Create", DateTimeOffset.UtcNow,
            actor.Id, actor.Name, actor.Role, actor.CorrelationId,
            [
                new(nameof(Device.Serial), null, AuditValuePolicy.Format(device.Serial)),
                new(nameof(Device.Name), null, AuditValuePolicy.Format(device.Name)),
                new(nameof(Device.RoomCode), null, AuditValuePolicy.Format(device.RoomCode)),
                new(nameof(Device.Type), null, device.Type.ToString()),
                new(nameof(Device.IsActive), null, AuditValuePolicy.Format(device.IsActive)),
                new(nameof(Device.ApiKey), null, null, true),
            ]);
        return new BsonDocument
        {
            ["eventId"] = message.EventId.ToString("D"),
            ["payload"] = JsonSerializer.Serialize(message),
        };
    }
}

/// <summary>At-least-once delivery; Identity deduplicates the event ID before storing the audit row.</summary>
internal sealed class MongoAuditOutboxDispatcher(IMongoDatabase database, IServiceScopeFactory scopes,
    ILogger<MongoAuditOutboxDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var devices = database.GetCollection<BsonDocument>("devices");
        var pending = Builders<BsonDocument>.Filter.Exists(MongoAuditOutbox.PendingField);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var publisher = scope.ServiceProvider.GetRequiredService<IAuditEventPublisher>();
                var rows = await devices.Find(pending)
                    .Project(Builders<BsonDocument>.Projection.Include("_id").Include(MongoAuditOutbox.PendingField))
                    .Limit(50).ToListAsync(stoppingToken);
                foreach (var row in rows)
                {
                    try
                    {
                        var envelope = row[MongoAuditOutbox.PendingField].AsBsonDocument;
                        var message = JsonSerializer.Deserialize<AuditRecorded>(envelope["payload"].AsString)
                            ?? throw new JsonException("Missing device audit event.");
                        await publisher.PublishAsync(message, stoppingToken);
                        var unchanged = Builders<BsonDocument>.Filter.Eq("_id", row["_id"])
                            & Builders<BsonDocument>.Filter.Eq(MongoAuditOutbox.PendingField + ".eventId", envelope["eventId"]);
                        await devices.UpdateOneAsync(unchanged,
                            Builders<BsonDocument>.Update.Unset(MongoAuditOutbox.PendingField), cancellationToken: stoppingToken);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { throw; }
                    catch (Exception exception)
                    {
                        // Keep the envelope in MongoDB. Do not log its record fields or secrets.
                        logger.LogWarning("Device audit event delivery will retry ({ErrorType})", exception.GetType().Name);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception)
            {
                logger.LogWarning("Device audit outbox polling will retry ({ErrorType})", exception.GetType().Name);
            }
            try { await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }
}
