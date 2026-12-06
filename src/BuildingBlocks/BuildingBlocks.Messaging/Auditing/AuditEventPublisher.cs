using Coaching.BuildingBlocks.Contracts;
using MassTransit;

namespace Coaching.BuildingBlocks.Messaging.Auditing;

public interface IAuditEventPublisher
{
    Task PublishAsync(AuditRecorded message, CancellationToken ct = default);
}

/// <summary>Declare the durable destination even when Identity has never started in this broker namespace.</summary>
public sealed class AuditEventPublisher(ISendEndpointProvider endpoints) : IAuditEventPublisher
{
    public async Task PublishAsync(AuditRecorded message, CancellationToken ct = default)
    {
        var destination = await endpoints.GetSendEndpoint(new Uri("queue:identity-audit-recorded"));
        await destination.Send(message, ct);
    }
}
