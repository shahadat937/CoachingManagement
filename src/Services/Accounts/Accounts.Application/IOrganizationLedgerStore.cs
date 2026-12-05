using Coaching.Accounts.Application.Features;
using Coaching.Accounts.Domain;

namespace Coaching.Accounts.Application;

public interface IOrganizationLedgerStore
{
    Task<IReadOnlyList<LedgerHead>> HeadsAsync(CancellationToken ct);
    Task<LedgerHead?> HeadAsync(Guid id, bool tracked, CancellationToken ct);
    Task<LedgerHead?> HeadByRequestAsync(Guid requestId, CancellationToken ct);
    Task AddHeadAsync(LedgerHead head, CancellationToken ct);
    Task<ExpenseVoucher?> ExpenseAsync(Guid id, bool tracked, CancellationToken ct);
    Task<ExpenseVoucher?> ExpenseByRequestAsync(Guid requestId, CancellationToken ct);
    Task AddExpenseAsync(ExpenseVoucher expense, CancellationToken ct);
    Task<ExpensePage> ExpensesAsync(LedgerFilter filter, bool includeVoided, CancellationToken ct);
    Task<IReadOnlyList<LedgerOpening>> OpeningsAsync(CancellationToken ct);
    Task<LedgerOpening?> OpeningByRequestAsync(Guid requestId, CancellationToken ct);
    Task AddOpeningAsync(LedgerOpening opening, CancellationToken ct);
    Task<LedgerReport> ReportAsync(LedgerFilter filter, CancellationToken ct);
    Task SaveAsync(CancellationToken ct);
    void ClearChanges();
}

public sealed record LedgerFilter(DateOnly From, DateOnly To, Guid? HeadId, string? Method, int Page, int PageSize, string? ExpectedVersion = null);
