using Coaching.BuildingBlocks;

namespace Coaching.Exams.Domain;

public class Exam : Entity
{
    public string Title { get; set; } = default!;
    public int ClassLevel { get; set; }
    public string ClassName { get; set; } = string.Empty;
    public Guid? BatchId { get; set; }
    public string? BatchName { get; set; }
    public Guid SubjectId { get; set; }
    public string SubjectName { get; set; } = string.Empty;
    public DateOnly ExamDate { get; set; }
    public decimal TotalMarks { get; set; }
    public decimal PassMarks { get; set; }
    public bool IsPublished { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public int Revision { get; set; }
}
