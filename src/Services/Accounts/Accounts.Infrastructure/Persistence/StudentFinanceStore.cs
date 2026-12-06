using System.Data;
using Coaching.Accounts.Application;
using Coaching.Accounts.Application.Features;
using Coaching.Accounts.Domain;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Accounts.Infrastructure;

public sealed class StudentFinanceStore(AccountsDbContext db) : IStudentFinanceStore
{
    public IQueryable<FeeInvoice> OwnedInvoicesQuery(Guid studentId) =>
        db.FeeInvoices.AsNoTracking().Where(invoice => invoice.StudentId == studentId);

    public async Task<FinanceInvoicePageData> ListAsync(Guid studentId, string? status, int page, int pageSize, DateOnly today, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var query = OwnedInvoicesQuery(studentId);
        query = status switch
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
                Total = group.Sum(invoice => invoice.Amount), Paid = group.Sum(invoice => invoice.PaidAmount),
                Outstanding = group.Sum(invoice => invoice.Amount > invoice.PaidAmount ? invoice.Amount - invoice.PaidAmount : 0),
                Overdue = group.Sum(invoice => invoice.DueDate < today && invoice.Amount > invoice.PaidAmount ? invoice.Amount - invoice.PaidAmount : 0),
            }).SingleOrDefaultAsync(ct);
        var rows = await query.OrderByDescending(invoice => invoice.CreatedAt).ThenBy(invoice => invoice.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        await transaction.CommitAsync(ct);
        return new(rows, count, totals?.Total ?? 0, totals?.Paid ?? 0, totals?.Outstanding ?? 0, totals?.Overdue ?? 0);
    }

    public async Task<FinanceInvoiceDetailData?> DetailAsync(Guid studentId, Guid invoiceId, CancellationToken ct)
    {
        var result = await OwnedInvoicesQuery(studentId).Where(invoice => invoice.Id == invoiceId)
            .Select(invoice => new
            {
                Invoice = invoice,
                Payments = db.FeePayments.Where(payment => payment.InvoiceId == invoice.Id)
                    .OrderByDescending(payment => payment.PaidOn).ThenByDescending(payment => payment.CreatedAt).ThenBy(payment => payment.Id).ToList(),
            }).AsSingleQuery().SingleOrDefaultAsync(ct);
        return result is null ? null : new(result.Invoice, result.Payments);
    }
}
