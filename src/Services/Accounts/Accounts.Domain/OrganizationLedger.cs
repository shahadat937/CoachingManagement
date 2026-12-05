using Coaching.BuildingBlocks;

namespace Coaching.Accounts.Domain;

public sealed class LedgerHead : Entity
{
    public Guid RequestId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string OriginalName { get; set; } = string.Empty;
    public string NormalizedName { get; set; } = string.Empty;
    public string Kind { get; set; } = "Expense";
    public string Code { get; set; } = "Custom";
    public bool IsSystem { get; set; }
    public bool IsActive { get; set; } = true;
    public int Revision { get; set; }

    public static LedgerHead System(Guid id, string name, string kind, string code) => new()
    { Id = id, RequestId = id, Name = name, OriginalName = name, NormalizedName = name.ToUpperInvariant(), Kind = kind, Code = code, IsSystem = true };
}

public sealed class ExpenseVoucher : Entity
{
    public Guid RequestId { get; set; }
    public string VoucherNo { get; set; } = string.Empty;
    public Guid HeadId { get; set; }
    public string HeadName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateOnly PaidOn { get; set; }
    public string Method { get; set; } = string.Empty;
    public string Payee { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public Guid CreatedById { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
    public bool IsVoided { get; set; }
    public string? VoidReason { get; set; }
    public DateTimeOffset? VoidedAt { get; set; }
    public Guid? VoidedById { get; set; }
    public string? VoidedByName { get; set; }
    public int Revision { get; set; }
}

/// <summary>Append-only versions. AsOf is the opening of that business day.</summary>
public sealed class LedgerOpening : Entity
{
    public Guid RequestId { get; set; }
    public int Revision { get; set; }
    public DateOnly AsOf { get; set; }
    public decimal Cash { get; set; }
    public decimal Bank { get; set; }
    public decimal BKash { get; set; }
    public decimal Nagad { get; set; }
    public string Reason { get; set; } = string.Empty;
    public Guid CreatedById { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
}
