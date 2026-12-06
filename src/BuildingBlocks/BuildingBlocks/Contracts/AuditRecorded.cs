namespace Coaching.BuildingBlocks.Contracts;

/// <summary>A committed record change. Values are sanitized before leaving the source service.</summary>
public sealed record AuditRecorded(
    Guid EventId, string Service, string Module, string EntityType, string RecordId,
    string? Reference, string Action, DateTimeOffset OccurredAt,
    Guid? ActorId, string ActorName, string? ActorRole, string CorrelationId,
    IReadOnlyList<AuditFieldChange> Changes);

public sealed record AuditFieldChange(string Field, string? Before, string? After, bool Redacted = false);
