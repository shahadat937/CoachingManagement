namespace Coaching.Identity.Domain;

/// <summary>A historical snapshot deliberately independent of current users and business records.</summary>
public sealed class AuditLog
{
    public Guid Id { get; set; }
    public string Service { get; set; } = default!;
    public string Module { get; set; } = default!;
    public string EntityType { get; set; } = default!;
    public string RecordId { get; set; } = default!;
    public string? Reference { get; set; }
    public string Action { get; set; } = default!;
    public DateTimeOffset OccurredAt { get; set; }
    public Guid? ActorId { get; set; }
    public string ActorName { get; set; } = default!;
    public string? ActorRole { get; set; }
    public string CorrelationId { get; set; } = default!;
    public string ChangesJson { get; set; } = default!;
}
