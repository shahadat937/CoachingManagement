using Coaching.BuildingBlocks;

namespace Coaching.Accounts.Domain;

public class FeeInvoice : Entity
{
    public string InvoiceNo { get; set; } = string.Empty;
    public Guid StudentId { get; set; }
    public string StudentNo { get; set; } = string.Empty;
    public string StudentName { get; set; } = string.Empty;
    public int ClassLevel { get; set; }
    public Guid? BatchId { get; set; }
    public string? BatchName { get; set; }
    public string Title { get; set; } = default!; // e.g. "Monthly fee - March"
    public decimal Amount { get; set; }
    public decimal PaidAmount { get; set; }
    public DateOnly DueDate { get; set; }
    public bool IsCancelled { get; set; }
    public string? CancelReason { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public int Revision { get; set; }
}
