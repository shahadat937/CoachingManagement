using Coaching.Accounts.Application;
using Coaching.Accounts.Application.Features;
using Coaching.Accounts.Domain;
using Coaching.Accounts.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coaching.Accounts.Tests;

public sealed class StudentFinancePortalTests
{
    [Fact]
    public void Owned_invoice_query_applies_student_predicate_before_status_totals_or_pagination()
    {
        using var db = new AccountsDbContext(new DbContextOptionsBuilder<AccountsDbContext>()
            .UseNpgsql("Host=localhost;Database=translation_only;Username=test;Password=test").Options);
        var studentId = Guid.NewGuid();
        var sql = new StudentFinanceStore(db).OwnedInvoicesQuery(studentId)
            .Where(invoice => !invoice.IsCancelled).OrderBy(invoice => invoice.Id).Skip(5).Take(5).ToQueryString();
        Assert.Contains(studentId.ToString(), sql);
        Assert.Contains("\"StudentId\" =", sql);
        Assert.True(sql.IndexOf("WHERE", StringComparison.Ordinal) < sql.IndexOf("LIMIT", StringComparison.Ordinal));
    }

    [Fact]
    public async Task List_uses_linked_owner_and_full_matching_totals_without_recalculating_from_the_visible_page()
    {
        var owner = Guid.NewGuid(); var invoice = Invoice(owner);
        var store = new Store { Data = new([invoice], 21, 2100.75m, 1000.25m, 1100.50m, 500.25m) };
        var result = await new ListOwnFeeInvoicesHandler(store, TimeProvider.System).Handle(new(owner, "partial", 2, 10), default);
        Assert.Equal(owner, store.LastOwner); Assert.Equal("Partial", store.LastStatus);
        Assert.Equal(21, result.TotalCount); Assert.Equal(3, result.TotalPages);
        Assert.Equal(2100.75m, result.Summary.TotalAmount); Assert.Equal(1000.25m, result.Summary.PaidAmount);
        Assert.Single(result.Items);
    }

    [Fact]
    public async Task List_rejects_a_store_result_containing_another_learners_invoice()
    {
        var store = new Store { Data = new([Invoice(Guid.NewGuid())], 1, 100, 0, 100, 0) };
        await Assert.ThrowsAsync<FinanceNotFoundException>(() => new ListOwnFeeInvoicesHandler(store, TimeProvider.System)
            .Handle(new(Guid.NewGuid()), default));
    }

    [Fact]
    public async Task Detail_passes_both_owner_and_invoice_and_returns_own_payment_history()
    {
        var invoice = Invoice(Guid.NewGuid());
        var payment = new FeePayment { InvoiceId = invoice.Id, Amount = 25.25m, ReceiptNo = "OWN-RECEIPT", Method = "Cash", PaidOn = new(2026, 12, 1) };
        var store = new Store { Detail = new(invoice, [payment]) };
        var result = await new GetOwnFeeInvoiceHandler(store, TimeProvider.System).Handle(new(invoice.StudentId, invoice.Id), default);
        Assert.Equal(invoice.StudentId, store.LastOwner); Assert.Equal(invoice.Id, store.LastInvoice);
        Assert.Equal(25.25m, Assert.Single(result.Payments).Amount);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("other-owner")]
    [InlineData("other-invoice")]
    [InlineData("other-receipt")]
    public async Task Detail_never_returns_another_owners_record_or_receipt(string scenario)
    {
        var invoice = Invoice(Guid.NewGuid()); var requested = invoice.Id; var owner = invoice.StudentId;
        var store = new Store { Detail = scenario == "missing" ? null : new(invoice,
            scenario == "other-receipt" ? [new FeePayment { InvoiceId = Guid.NewGuid() }] : []) };
        if (scenario == "other-owner") owner = Guid.NewGuid();
        if (scenario == "other-invoice") requested = Guid.NewGuid();
        await Assert.ThrowsAsync<FinanceNotFoundException>(() => new GetOwnFeeInvoiceHandler(store, TimeProvider.System)
            .Handle(new(owner, requested), default));
    }

    [Theory]
    [InlineData("invalid", 1, 10)]
    [InlineData(null, 0, 10)]
    [InlineData(null, 1, 101)]
    public async Task Invalid_filters_do_not_query_the_store(string? status, int page, int size)
    {
        var store = new Store();
        await Assert.ThrowsAsync<FinanceInputException>(() => new ListOwnFeeInvoicesHandler(store, TimeProvider.System)
            .Handle(new(Guid.NewGuid(), status, page, size), default));
        Assert.Null(store.LastOwner);
    }

    private static FeeInvoice Invoice(Guid owner) => new()
    { StudentId = owner, StudentNo = "ST-1", StudentName = "Own learner", InvoiceNo = "INV-OWN", Title = "Tuition", Amount = 100.25m, DueDate = new(2026, 12, 10) };
    private sealed class Store : IStudentFinanceStore
    {
        public Guid? LastOwner { get; private set; }
        public Guid? LastInvoice { get; private set; }
        public string? LastStatus { get; private set; }
        public FinanceInvoicePageData Data { get; init; } = new([], 0, 0, 0, 0, 0);
        public FinanceInvoiceDetailData? Detail { get; init; }
        public Task<FinanceInvoicePageData> ListAsync(Guid studentId, string? status, int page, int pageSize, DateOnly today, CancellationToken ct)
        { LastOwner = studentId; LastStatus = status; return Task.FromResult(Data); }
        public Task<FinanceInvoiceDetailData?> DetailAsync(Guid studentId, Guid invoiceId, CancellationToken ct)
        { LastOwner = studentId; LastInvoice = invoiceId; return Task.FromResult(Detail); }
    }
}
