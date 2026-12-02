using Coaching.BuildingBlocks;

namespace Coaching.Accounts.Domain;

public class TeacherClassAssignment : Entity
{
    public Guid StaffId { get; set; }
    public int ClassLevel { get; set; }
    public string ClassName { get; set; } = string.Empty;
    public List<TeacherBatchAssignment> Batches { get; set; } = [];
}

public class TeacherBatchAssignment : Entity
{
    public Guid ClassAssignmentId { get; set; }
    public Guid BatchId { get; set; }
    public string BatchName { get; set; } = string.Empty;
}
