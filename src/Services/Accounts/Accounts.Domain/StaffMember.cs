using Coaching.BuildingBlocks;

namespace Coaching.Accounts.Domain;

public class StaffMember : Entity
{
    public string StaffNo { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string StaffType { get; set; } = string.Empty;
    public string EmploymentType { get; set; } = string.Empty;
    public string PaymentType { get; set; } = string.Empty;
    public decimal Rate { get; set; }
    public string? Phone { get; set; }
    public string? Designation { get; set; }
    public DateOnly JoinedOn { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset? DeactivatedAt { get; set; }
    public int Revision { get; set; }
    public List<TeacherClassAssignment> TeachingAssignments { get; set; } = [];
}
