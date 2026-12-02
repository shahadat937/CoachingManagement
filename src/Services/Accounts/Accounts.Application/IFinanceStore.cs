using Coaching.Accounts.Domain;

namespace Coaching.Accounts.Application;

public interface IFinanceStore
{
    Task<FinanceInvoicePageData> ListAsync(FinanceInvoiceFilter filter, DateOnly today, CancellationToken ct = default);
    Task<FeeInvoice?> GetAsync(Guid invoiceId, CancellationToken ct = default);
    Task<FeeInvoice?> GetForUpdateAsync(Guid invoiceId, CancellationToken ct = default);
    Task<FinanceInvoiceDetailData?> ReadDetailAsync(Guid invoiceId, CancellationToken ct = default);
    Task<IReadOnlyList<FeePayment>> PaymentsAsync(Guid invoiceId, CancellationToken ct = default);
    Task<FeePayment?> PaymentByRequestIdAsync(Guid requestId, CancellationToken ct = default);
    Task AddInvoiceAsync(FeeInvoice invoice, CancellationToken ct = default);
    Task AddPaymentAsync(FeePayment payment, CancellationToken ct = default);
    Task<int> SaveChangesAsync(CancellationToken ct = default);
    void ClearChanges();
}

public sealed record FinanceInvoiceFilter(string? Search, string? Status, int Page, int PageSize);
public sealed record FinanceInvoicePageData(
    IReadOnlyList<FeeInvoice> Items, int TotalCount, decimal TotalAmount, decimal PaidAmount,
    decimal OutstandingAmount, decimal OverdueAmount);
public sealed record FinanceInvoiceDetailData(FeeInvoice Invoice, IReadOnlyList<FeePayment> Payments);

public interface IFinanceStudentDirectory
{
    Task<IReadOnlyList<FinanceStudent>> SearchAsync(string search, CancellationToken ct);
    Task<FinanceStudent?> GetAsync(Guid studentId, CancellationToken ct);
}

public sealed record FinanceStudent(Guid Id, string StudentNo, string FullName, int ClassLevel, Guid? BatchId, string? BatchName);
