using Coaching.BuildingBlocks;

namespace Coaching.Accounts.Domain;

public class StaffPayrollPayment : Entity
{
    public Guid PayrollId { get; set; }
    public Guid RequestId { get; set; }
    public string VoucherNo { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateOnly PaidOn { get; set; }
    public string Method { get; set; } = string.Empty;
    public string? Reference { get; set; }
    public string? Notes { get; set; }
}
