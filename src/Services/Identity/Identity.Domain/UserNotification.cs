namespace Coaching.Identity.Domain;

public sealed class UserNotification
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public long Sequence { get; set; }
    public Guid EventId { get; set; }
    public Guid UserId { get; set; }
    public string Kind { get; set; } = default!;
    public string? Reference { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
    public string? RequiredPermission { get; set; }
    public Guid? ScopeStudentId { get; set; }
    public string? TargetType { get; set; }
    public Guid? TargetId { get; set; }
}
