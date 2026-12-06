using System.Text.Json;
using Coaching.Accounts.Domain;
using Coaching.Accounts.Infrastructure;
using Coaching.Accounts.Infrastructure.Messaging;
using Coaching.BuildingBlocks.Contracts;
using Coaching.BuildingBlocks.Messaging.Notifications;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coaching.Accounts.Tests;

public sealed class NotificationEventTests
{
    private static readonly Guid StudentId = Guid.Parse("a9100000-0000-4000-8000-000000000001");
    private static readonly Guid StaffId = Guid.Parse("a9100000-0000-4000-8000-000000000002");

    [Fact]
    public async Task New_invoice_stages_one_stable_owner_scoped_fact()
    {
        using var db = Context();
        var invoice = Invoice(); db.FeeInvoices.Add(invoice);
        var factory = new AccountsNotificationEventFactory();
        var first = Assert.Single(await factory.CreateAsync(db, CancellationToken.None));
        var retry = Assert.Single(await factory.CreateAsync(db, CancellationToken.None));
        Assert.Equal("invoice.created", first.Kind); Assert.Equal(invoice.Id, first.EntityId);
        Assert.Equal(invoice.InvoiceNo, first.Reference); Assert.Equal(new[] { StudentId }, first.StudentIds);
        Assert.Equal(first.EventId, retry.EventId);
        Assert.Equal(NotificationEventIdentity.Create("accounts", "invoice.created", invoice.Id.ToString("N")), first.EventId);
        Assert.Equal(EntityState.Added, db.Entry(invoice).State);
    }

    [Fact]
    public async Task A_receipt_targets_its_invoice_and_verifies_owner_from_the_tracked_aggregate()
    {
        using var db = Context();
        var invoice = Invoice(); db.FeeInvoices.Attach(invoice);
        var receipt = new FeePayment { InvoiceId = invoice.Id, ReceiptNo = "RCPT-001", Amount = 123.45m, Notes = "Private note" };
        db.FeePayments.Add(receipt);
        var message = Assert.Single(await new AccountsNotificationEventFactory().CreateAsync(db, CancellationToken.None));
        Assert.Equal("payment.received", message.Kind); Assert.Equal(invoice.Id, message.EntityId);
        Assert.Equal("RCPT-001", message.Reference); Assert.Equal(new[] { StudentId }, message.StudentIds);
        var payload = JsonSerializer.Serialize(message);
        Assert.DoesNotContain("123.45", payload); Assert.DoesNotContain("Private note", payload);
        Assert.DoesNotContain(invoice.StudentName, payload); Assert.DoesNotContain(invoice.Title, payload);
    }

    [Fact]
    public async Task A_salary_receipt_targets_employee_without_salary_or_payment_details()
    {
        using var db = Context();
        var payroll = new StaffPayroll { StaffId = StaffId, Amount = 76543.21m, StaffName = "Private salary name" };
        db.StaffPayrolls.Attach(payroll);
        db.StaffPayrollPayments.Add(new StaffPayrollPayment
        { PayrollId = payroll.Id, VoucherNo = "SAL-001", Amount = 76543.21m, Reference = "Private bank reference" });
        var message = Assert.Single(await new AccountsNotificationEventFactory().CreateAsync(db, CancellationToken.None));
        Assert.Equal("payroll.paid", message.Kind); Assert.Equal(StaffId, message.EntityId);
        Assert.Equal("SAL-001", message.Reference); Assert.Null(message.StudentIds);
        var payload = JsonSerializer.Serialize(message);
        Assert.DoesNotContain("76543.21", payload); Assert.DoesNotContain("Private", payload);
    }

    [Fact]
    public async Task Expense_creation_and_voiding_are_distinct_facts()
    {
        using var db = Context();
        var expense = new ExpenseVoucher { VoucherNo = "EXP-001", Amount = 100, Payee = "Private payee", Description = "Private description" };
        db.ExpenseVouchers.Add(expense);
        var factory = new AccountsNotificationEventFactory();
        var created = Assert.Single(await factory.CreateAsync(db, CancellationToken.None));
        Assert.Equal("expense.created", created.Kind); Assert.Equal(expense.Id, created.EntityId);
        db.ChangeTracker.AcceptAllChanges();
        expense.IsVoided = true; expense.Revision++;
        var cancelled = Assert.Single(await factory.CreateAsync(db, CancellationToken.None));
        Assert.Equal("expense.voided", cancelled.Kind); Assert.Equal("EXP-001", cancelled.Reference);
        Assert.NotEqual(created.EventId, cancelled.EventId);
        db.ChangeTracker.AcceptAllChanges();
        Assert.Empty(await factory.CreateAsync(db, CancellationToken.None));
    }

    [Fact]
    public async Task Read_only_replays_and_unrelated_finance_changes_do_not_emit_notifications()
    {
        using var db = Context();
        var invoice = Invoice(); db.FeeInvoices.Attach(invoice);
        var expense = new ExpenseVoucher { VoucherNo = "EXP-002", Amount = 100, IsVoided = true };
        db.ExpenseVouchers.Attach(expense);
        invoice.PaidAmount = 25; invoice.Revision++;
        expense.VoidReason = "Note correction";
        Assert.Empty(await new AccountsNotificationEventFactory().CreateAsync(db, CancellationToken.None));
    }

    [Fact]
    public async Task Outbox_delivery_updates_cannot_recursively_create_more_events()
    {
        using var db = Context();
        var pending = new NotificationOutboxMessage { Id = Guid.NewGuid(), Payload = "{}", OccurredAt = DateTimeOffset.UtcNow };
        db.Set<NotificationOutboxMessage>().Attach(pending);
        pending.PublishedAt = DateTimeOffset.UtcNow;
        Assert.Empty(await new AccountsNotificationEventFactory().CreateAsync(db, CancellationToken.None));
    }

    [Fact]
    public void Missing_tracked_owner_queries_project_only_ids_and_share_the_domain_context_model()
    {
        using var db = Context();
        var invoiceSql = AccountsNotificationEventFactory.InvoiceOwnerQuery(db, Guid.NewGuid()).ToQueryString();
        var payrollSql = AccountsNotificationEventFactory.PayrollOwnerQuery(db, Guid.NewGuid()).ToQueryString();
        Assert.Contains("\"StudentId\"", invoiceSql); Assert.DoesNotContain("\"StudentName\"", invoiceSql);
        Assert.DoesNotContain("\"Amount\"", invoiceSql); Assert.Contains("\"StaffId\"", payrollSql);
        Assert.DoesNotContain("\"StaffName\"", payrollSql); Assert.DoesNotContain("\"Rate\"", payrollSql);
        Assert.Equal("NotificationOutbox", db.Model.FindEntityType(typeof(NotificationOutboxMessage))!.GetTableName());
    }

    private static FeeInvoice Invoice() => new()
    { InvoiceNo = "INV-001", StudentId = StudentId, StudentNo = "ST-001", StudentName = "Private student name", Title = "Private invoice title", Amount = 1000 };
    private static AccountsDbContext Context() => new(new DbContextOptionsBuilder<AccountsDbContext>()
        .UseNpgsql("Host=localhost;Database=translation_only;Username=test;Password=test").Options);
}
