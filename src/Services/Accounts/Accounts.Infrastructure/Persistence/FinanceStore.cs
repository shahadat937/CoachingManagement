using Coaching.Accounts.Application;
using Coaching.Accounts.Application.Features;
using Coaching.Accounts.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Coaching.Accounts.Infrastructure;

public sealed class FinanceStore(AccountsDbContext db) : IFinanceStore
{
    public async Task<FinanceInvoicePageData> ListAsync(FinanceInvoiceFilter filter, DateOnly today, CancellationToken ct = default)
    {
        var query = db.FeeInvoices.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = "%" + filter.Search.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(invoice => EF.Functions.ILike(invoice.StudentNo, pattern, "\\")
                || EF.Functions.ILike(invoice.StudentName, pattern, "\\")
                || EF.Functions.ILike(invoice.InvoiceNo, pattern, "\\")
                || EF.Functions.ILike(invoice.Title, pattern, "\\"));
        }
        query = filter.Status switch
        {
            "Cancelled" => query.Where(invoice => invoice.IsCancelled),
            "Paid" => query.Where(invoice => !invoice.IsCancelled && invoice.PaidAmount >= invoice.Amount),
            "Overdue" => query.Where(invoice => !invoice.IsCancelled && invoice.PaidAmount < invoice.Amount && invoice.DueDate < today),
            "Partial" => query.Where(invoice => !invoice.IsCancelled && invoice.PaidAmount > 0 && invoice.PaidAmount < invoice.Amount && invoice.DueDate >= today),
            "Unpaid" => query.Where(invoice => !invoice.IsCancelled && invoice.PaidAmount == 0 && invoice.DueDate >= today),
            _ => query,
        };
        var count = await query.CountAsync(ct);
        var totals = await query.Where(invoice => !invoice.IsCancelled).GroupBy(_ => 1)
            .Select(group => new
            {
                Total = group.Sum(invoice => invoice.Amount),
                Paid = group.Sum(invoice => invoice.PaidAmount),
                Outstanding = group.Sum(invoice => invoice.Amount > invoice.PaidAmount ? invoice.Amount - invoice.PaidAmount : 0),
                Overdue = group.Sum(invoice => invoice.DueDate < today && invoice.Amount > invoice.PaidAmount ? invoice.Amount - invoice.PaidAmount : 0),
            }).SingleOrDefaultAsync(ct);
        var items = await query.OrderByDescending(invoice => invoice.CreatedAt).ThenBy(invoice => invoice.Id)
            .Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize).ToListAsync(ct);
        return new(items, count, totals?.Total ?? 0, totals?.Paid ?? 0, totals?.Outstanding ?? 0, totals?.Overdue ?? 0);
    }

    public Task<FeeInvoice?> GetAsync(Guid invoiceId, CancellationToken ct = default) =>
        db.FeeInvoices.AsNoTracking().SingleOrDefaultAsync(invoice => invoice.Id == invoiceId, ct);
    public Task<FeeInvoice?> GetForUpdateAsync(Guid invoiceId, CancellationToken ct = default) =>
        db.FeeInvoices.SingleOrDefaultAsync(invoice => invoice.Id == invoiceId, ct);
    public async Task<FinanceInvoiceDetailData?> ReadDetailAsync(Guid invoiceId, CancellationToken ct = default)
    {
        // One SQL statement gives both invoice totals and immutable receipts the
        // same PostgreSQL statement snapshot, even during concurrent payments.
        var detail = await db.FeeInvoices.AsNoTracking().Where(invoice => invoice.Id == invoiceId)
            .Select(invoice => new
            {
                Invoice = invoice,
                Payments = db.FeePayments.Where(payment => payment.InvoiceId == invoice.Id)
                    .OrderByDescending(payment => payment.PaidOn).ThenByDescending(payment => payment.CreatedAt)
                    .ThenBy(payment => payment.Id).ToList(),
            }).AsSingleQuery().SingleOrDefaultAsync(ct);
        return detail is null ? null : new(detail.Invoice, detail.Payments);
    }
    public async Task<IReadOnlyList<FeePayment>> PaymentsAsync(Guid invoiceId, CancellationToken ct = default) =>
        await db.FeePayments.AsNoTracking().Where(payment => payment.InvoiceId == invoiceId).ToListAsync(ct);
    public Task<FeePayment?> PaymentByRequestIdAsync(Guid requestId, CancellationToken ct = default) =>
        db.FeePayments.AsNoTracking().SingleOrDefaultAsync(payment => payment.RequestId == requestId, ct);
    public async Task AddInvoiceAsync(FeeInvoice invoice, CancellationToken ct = default) => await db.FeeInvoices.AddAsync(invoice, ct);
    public async Task AddPaymentAsync(FeePayment payment, CancellationToken ct = default) => await db.FeePayments.AddAsync(payment, ct);
    public void ClearChanges() => db.ChangeTracker.Clear();

    public async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        try { return await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            throw new FinanceConflictException("This invoice was changed by another request. Reload the invoice and try again.");
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: "23505" })
        {
            throw new FinanceConflictException("This invoice or payment already exists. Reload and check before trying again.");
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: "23514" })
        {
            throw new FinanceConflictException("This payment would create an invalid invoice balance. Reload the invoice and check the amount.");
        }
    }
}
