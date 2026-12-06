using System.Text.Json;
using Coaching.BuildingBlocks.Contracts;
using Coaching.BuildingBlocks.Messaging.Auditing;
using Coaching.Devices.Application;
using Coaching.Devices.Domain;
using Coaching.Devices.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using Xunit;

namespace Coaching.Devices.Tests;

public sealed class DeviceAuditTests
{
    private static readonly AuditActor Actor = new(Guid.NewGuid(), "Audit operator", "Admin", "device-request");

    [Fact]
    public void Registration_and_pending_audit_share_one_document_and_one_event_identity()
    {
        using var provider = Provider();
        var device = CreateDevice();
        var document = MongoAuditOutbox.CreateRegistrationDocument(device, Actor);
        Assert.Equal(device.ApiKey, document[nameof(Device.ApiKey)].AsString);
        var envelope = document[MongoAuditOutbox.PendingField].AsBsonDocument;
        var message = JsonSerializer.Deserialize<AuditRecorded>(envelope["payload"].AsString)!;
        Assert.Equal(message.EventId.ToString("D"), envelope["eventId"].AsString);
        Assert.Equal(device.Id.ToString("D"), message.RecordId);
        Assert.Equal("Create", message.Action);
        Assert.Equal("devices", message.Service);
        Assert.Equal("devices", message.Module);
        Assert.Equal(Actor.Id, message.ActorId);
        Assert.Equal(Actor.CorrelationId, message.CorrelationId);
    }

    [Fact]
    public void Audit_event_redacts_the_device_api_key_before_it_can_leave_the_service()
    {
        using var provider = Provider();
        var device = CreateDevice();
        var envelope = MongoAuditOutbox.CreateEnvelope(device, Actor);
        var payload = envelope["payload"].AsString;
        Assert.DoesNotContain(device.ApiKey, payload);
        var message = JsonSerializer.Deserialize<AuditRecorded>(payload)!;
        var change = Assert.Single(message.Changes, item => item.Field == nameof(Device.ApiKey));
        Assert.True(change.Redacted); Assert.Null(change.Before); Assert.Null(change.After);
        Assert.Contains(message.Changes, item => item.Field == nameof(Device.RoomCode) && item.After == device.RoomCode);
    }

    [Fact]
    public void Pending_metadata_does_not_break_reads_or_expose_the_envelope_on_device_entities()
    {
        using var provider = Provider();
        var device = CreateDevice();
        var document = MongoAuditOutbox.CreateRegistrationDocument(device, Actor);
        var read = BsonSerializer.Deserialize<Device>(document);
        Assert.Equal(device.Id, read.Id); Assert.Equal(device.ApiKey, read.ApiKey);
        Assert.Equal(device.Serial, read.Serial);
        Assert.DoesNotContain(MongoAuditOutbox.PendingField, JsonSerializer.Serialize(read));
    }

    [Fact]
    public void Existing_device_documents_without_an_audit_envelope_remain_readable()
    {
        using var provider = Provider();
        var device = CreateDevice();
        var read = BsonSerializer.Deserialize<Device>(device.ToBsonDocument());
        Assert.Equal(device.Id, read.Id); Assert.Equal(device.Name, read.Name);
    }

    [Fact]
    public void Device_store_is_request_scoped_to_capture_the_current_actor()
    {
        var services = new ServiceCollection();
        services.AddInfrastructure(Configuration());
        Assert.Equal(ServiceLifetime.Scoped, Assert.Single(services,
            descriptor => descriptor.ServiceType == typeof(IDeviceStore)).Lifetime);
    }

    private static Device CreateDevice() => new()
    {
        Serial = "AUDIT-DEVICE-01", Name = "Test terminal", RoomCode = "ROOM-A",
        Type = DeviceType.Fingerprint, ApiKey = "secret-device-key-must-never-enter-the-audit",
    };

    private static IConfiguration Configuration() => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Mongo"] = "mongodb://localhost:27017",
            ["Mongo:Database"] = "serialization_only",
        }).Build();

    private static ServiceProvider Provider()
    {
        var services = new ServiceCollection();
        services.AddInfrastructure(Configuration());
        return services.BuildServiceProvider();
    }
}
