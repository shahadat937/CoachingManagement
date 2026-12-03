using Coaching.BuildingBlocks;

namespace Coaching.Accounts.Domain;

public sealed class TeacherClassSession : Entity
{
    public Guid RequestId { get; set; }
    public Guid TeacherId { get; set; }
    public string TeacherNo { get; set; } = string.Empty;
    public string TeacherName { get; set; } = string.Empty;
    public int ClassLevel { get; set; }
    public string ClassName { get; set; } = string.Empty;
    public Guid BatchId { get; set; }
    public string BatchName { get; set; } = string.Empty;
    public Guid SubjectId { get; set; }
    public string SubjectName { get; set; } = string.Empty;
    public DateOnly ClassDate { get; set; }
    public TimeOnly StartsAt { get; set; }
    public TimeOnly EndsAt { get; set; }
    public string Status { get; set; } = "Scheduled";
    public TimeOnly? ArrivalTime { get; set; }
    public bool IsCompleted { get; set; }
    public DateTimeOffset? MarkedAt { get; set; }
    public Guid? MarkedById { get; set; }
    public string? MarkedByName { get; set; }
    public DateTimeOffset? VerifiedAt { get; set; }
    public Guid? VerifiedById { get; set; }
    public string? VerifiedByName { get; set; }
    public Guid CreatedById { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public string? OriginalNotes { get; set; }
    public string? ReopenReason { get; set; }
    public DateTimeOffset? ReopenedAt { get; set; }
    public Guid? ReopenedById { get; set; }
    public string? ReopenedByName { get; set; }
    public int Revision { get; set; }
    public Guid? PayrollId { get; set; }
}
