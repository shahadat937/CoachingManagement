using Coaching.BuildingBlocks;

namespace Coaching.Accounts.Domain;

public class StaffPayroll : Entity
{
    public Guid StaffId { get; set; }
    public Guid RequestId { get; set; }
    public string StaffNo { get; set; } = string.Empty;
    public string StaffName { get; set; } = string.Empty;
    public string StaffType { get; set; } = string.Empty;
    public string EmploymentType { get; set; } = string.Empty;
    public string PaymentType { get; set; } = string.Empty;
    public DateOnly Month { get; set; }
    public decimal Rate { get; set; }
    public int Units { get; set; }
    // Original request values remain immutable when an unpaid statement is corrected.
    public int OriginalUnits { get; set; }
    public bool IsAttendanceBased { get; set; }
    public decimal Amount { get; set; }
    public decimal PaidAmount { get; set; }
    public int Revision { get; set; }
    public string? AdjustmentReason { get; set; }
}
