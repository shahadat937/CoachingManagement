using Coaching.BuildingBlocks;

namespace Coaching.Accounts.Domain;

/// <summary>Append-only receipt. Corrections must never silently replace a payment.</summary>
public class FeePayment : Entity
{
    public Guid InvoiceId { get; set; }
    public Guid RequestId { get; set; }
    public string ReceiptNo { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateOnly PaidOn { get; set; }
    public string Method { get; set; } = string.Empty;
    public string? Reference { get; set; }
    public string? Notes { get; set; }
}
