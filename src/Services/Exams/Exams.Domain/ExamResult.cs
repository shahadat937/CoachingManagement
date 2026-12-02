using Coaching.BuildingBlocks;

namespace Coaching.Exams.Domain;

/// <summary>A candidate snapshot kept after a learner moves or becomes inactive.</summary>
public sealed class ExamResult : Entity
{
    public Guid ExamId { get; set; }
    public Guid StudentId { get; set; }
    public string StudentNo { get; set; } = default!;
    public string FullName { get; set; } = default!;
    public decimal? Score { get; set; }
    public bool IsAbsent { get; set; }
    public DateTimeOffset? MarkedAt { get; set; }
}
