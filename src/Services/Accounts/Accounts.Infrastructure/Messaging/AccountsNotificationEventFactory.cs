using System.Globalization;
using Coaching.Accounts.Domain;
using Coaching.BuildingBlocks.Contracts;
using Coaching.BuildingBlocks.Messaging.Notifications;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Accounts.Infrastructure.Messaging;

/// <summary>Collects notification facts before the financial changes and their outbox entries commit together.</summary>
public sealed class AccountsNotificationEventFactory : INotificationEventFactory<AccountsDbContext>
{
    public async Task<IReadOnlyList<NotificationRaised>> CreateAsync(AccountsDbContext db, CancellationToken ct)
    {
        db.ChangeTracker.DetectChanges();
        var occurredAt = DateTimeOffset.UtcNow;
        var events = new List<NotificationRaised>();

        foreach (var entry in db.ChangeTracker.Entries<FeeInvoice>().Where(entry => entry.State == EntityState.Added).ToArray())
        {
            var invoice = entry.Entity;
            events.Add(Create("invoice.created", invoice.Id.ToString("N"), invoice.Id, invoice.InvoiceNo,
                occurredAt, invoice.StudentId));
        }

        foreach (var entry in db.ChangeTracker.Entries<FeePayment>().Where(entry => entry.State == EntityState.Added).ToArray())
        {
            var payment = entry.Entity;
            var invoice = db.ChangeTracker.Entries<FeeInvoice>()
                .Where(candidate => candidate.Entity.Id == payment.InvoiceId && candidate.State != EntityState.Deleted)
                .Select(candidate => new InvoiceOwner(candidate.Entity.StudentId)).FirstOrDefault()
                ?? await InvoiceOwnerQuery(db, payment.InvoiceId).SingleOrDefaultAsync(ct)
                ?? throw new InvalidOperationException("A committed payment notification requires its invoice owner.");
            events.Add(Create("payment.received", payment.Id.ToString("N"), payment.InvoiceId, payment.ReceiptNo,
                occurredAt, invoice.StudentId));
        }

        foreach (var entry in db.ChangeTracker.Entries<ExpenseVoucher>().ToArray())
        {
            var expense = entry.Entity;
            if (entry.State == EntityState.Added)
                events.Add(Create("expense.created", expense.Id.ToString("N"), expense.Id, expense.VoucherNo, occurredAt));
            else if (entry.State == EntityState.Modified && entry.Property(item => item.IsVoided).IsModified
                && !entry.Property(item => item.IsVoided).OriginalValue && expense.IsVoided)
                events.Add(Create("expense.voided", expense.Id.ToString("N") + ":" + expense.Revision.ToString(CultureInfo.InvariantCulture),
                    expense.Id, expense.VoucherNo, occurredAt));
        }

        foreach (var entry in db.ChangeTracker.Entries<StaffPayrollPayment>().Where(entry => entry.State == EntityState.Added).ToArray())
        {
            var payment = entry.Entity;
            var payroll = db.ChangeTracker.Entries<StaffPayroll>()
                .Where(candidate => candidate.Entity.Id == payment.PayrollId && candidate.State != EntityState.Deleted)
                .Select(candidate => new PayrollOwner(candidate.Entity.StaffId)).FirstOrDefault()
                ?? await PayrollOwnerQuery(db, payment.PayrollId).SingleOrDefaultAsync(ct)
                ?? throw new InvalidOperationException("A committed salary payment notification requires its employee.");
            events.Add(Create("payroll.paid", payment.Id.ToString("N"), payroll.StaffId, payment.VoucherNo, occurredAt));
        }

        return events;
    }

    internal static IQueryable<InvoiceOwner> InvoiceOwnerQuery(AccountsDbContext db, Guid id) =>
        db.FeeInvoices.AsNoTracking().Where(invoice => invoice.Id == id).Select(invoice => new InvoiceOwner(invoice.StudentId));

    internal static IQueryable<PayrollOwner> PayrollOwnerQuery(AccountsDbContext db, Guid id) =>
        db.StaffPayrolls.AsNoTracking().Where(payroll => payroll.Id == id).Select(payroll => new PayrollOwner(payroll.StaffId));

    private static NotificationRaised Create(string kind, string sourceKey, Guid entityId, string reference,
        DateTimeOffset occurredAt, Guid? studentId = null) =>
        new(NotificationEventIdentity.Create("accounts", kind, sourceKey), kind, entityId,
            reference.Length > 256 ? reference[..256] : reference, occurredAt,
            studentId is { } owner && owner != Guid.Empty ? new[] { owner } : null);

    internal sealed record InvoiceOwner(Guid StudentId);
    internal sealed record PayrollOwner(Guid StaffId);
}
