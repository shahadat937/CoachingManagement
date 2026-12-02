using Coaching.Accounts.Application;
using Coaching.Accounts.Application.Features;
using Coaching.Accounts.Domain;
using Xunit;

namespace Coaching.Accounts.Tests;

public class FinanceWorkflowTests
{
    private static readonly DateOnly Today = new(2026, 12, 2);
    private static readonly TimeProvider Clock = new FrozenClock(new DateTimeOffset(2026, 12, 1, 19, 0, 0, TimeSpan.Zero));
    private static FinanceStudent Student() => new(Guid.NewGuid(), "DEMO-ST-0001", "Demo Learner", 14, null, null);
    private static FeeInvoice Invoice(decimal amount = 1000, decimal paid = 0) => new()
    {
        InvoiceNo = "INV-TEST", StudentId = Guid.NewGuid(), StudentNo = "DEMO-ST-0001", StudentName = "Demo Learner",
        ClassLevel = 14, Title = "December fee", Amount = amount, PaidAmount = paid, DueDate = Today,
    };
    private static RecordFeePaymentCommand Payment(FeeInvoice invoice, decimal amount = 300, Guid? requestId = null) =>
        new(invoice.Id, requestId ?? Guid.NewGuid(), amount, Today, "Cash");

    [Fact]
    public async Task Create_snapshots_canonical_student_and_never_accepts_initial_paid_amount()
    {
        var student = Student();
        var store = new FakeStore();
        var result = await new CreateFeeInvoiceHandler(store, new FakeDirectory([student]), Clock)
            .Handle(new(student.Id, "  December   tuition  ", 1500.75m, Today), default);
        Assert.Equal("December tuition", result.Invoice.Title);
        Assert.Equal(student.FullName, result.Invoice.StudentName);
        Assert.Equal(student.StudentNo, result.Invoice.StudentNo);
        Assert.Equal(14, result.Invoice.ClassLevel);
        Assert.Null(result.Invoice.BatchId);
        Assert.Equal(0, result.Invoice.PaidAmount);
        Assert.Equal(1500.75m, result.Invoice.Balance);
        Assert.Equal("Unpaid", result.Invoice.Status);
        Assert.StartsWith("INV-20261202-", result.Invoice.InvoiceNo);
        Assert.Empty(result.Payments);
        Assert.Equal(1, store.Saves);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(10000000.01)]
    [InlineData(1.001)]
    public async Task Invalid_invoice_amount_never_inserts_any_invoice(decimal amount)
    {
        var student = Student();
        var store = new FakeStore();
        await Assert.ThrowsAsync<FinanceInputException>(() => new CreateFeeInvoiceHandler(store, new FakeDirectory([student]), Clock)
            .Handle(new(student.Id, "December fee", amount, Today), default));
        Assert.Empty(store.Invoices);
        Assert.Equal(0, store.Saves);
    }

    [Fact]
    public async Task Missing_or_inactive_student_cannot_receive_invoice()
    {
        var store = new FakeStore();
        await Assert.ThrowsAsync<FinanceInputException>(() => new CreateFeeInvoiceHandler(store, new FakeDirectory([]), Clock)
            .Handle(new(Guid.NewGuid(), "December fee", 100, Today), default));
        Assert.Empty(store.Invoices);
    }

    [Fact]
    public async Task Mismatched_student_directory_response_never_inserts_invoice()
    {
        var store = new FakeStore();
        var directory = new FakeDirectory([Student()]) { ReturnFirstForEveryId = true };
        await Assert.ThrowsAsync<FinanceDependencyException>(() => new CreateFeeInvoiceHandler(store, directory, Clock)
            .Handle(new(Guid.NewGuid(), "December fee", 100, Today), default));
        Assert.Empty(store.Invoices);
    }

    [Fact]
    public async Task Payment_updates_balance_adds_receipt_and_final_payment_clears_due()
    {
        var invoice = Invoice();
        var store = new FakeStore(invoice);
        var handler = new RecordFeePaymentHandler(store, Clock);
        var first = await handler.Handle(Payment(invoice, 300.25m) with { Method = " bkash ", Reference = " TRX-001 " }, default);
        Assert.Equal(699.75m, first.Invoice.Balance);
        Assert.Equal("Partial", first.Invoice.Status);
        Assert.Equal("bKash", Assert.Single(first.Payments).Method);
        Assert.Equal("TRX-001", first.Payments[0].Reference);
        Assert.StartsWith("RCPT-20261202-", first.Payments[0].ReceiptNo);
        var paid = await handler.Handle(Payment(invoice, 699.75m), default);
        Assert.Equal(1000, paid.Invoice.PaidAmount);
        Assert.Equal(0, paid.Invoice.Balance);
        Assert.Equal("Paid", paid.Invoice.Status);
        Assert.Equal(2, paid.Payments.Count);
        Assert.Equal(2, invoice.Revision);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(0.001)]
    [InlineData(10000000.01)]
    public async Task Invalid_payment_amount_has_no_side_effects(decimal amount)
    {
        var invoice = Invoice();
        var store = new FakeStore(invoice);
        await Assert.ThrowsAsync<FinanceInputException>(() => new RecordFeePaymentHandler(store, Clock).Handle(Payment(invoice, amount), default));
        Assert.Equal(0, invoice.PaidAmount);
        Assert.Equal(0, invoice.Revision);
        Assert.Empty(store.Payments);
        Assert.Equal(0, store.Saves);
    }

    [Fact]
    public async Task Overpayment_does_not_mutate_invoice_or_add_receipt()
    {
        var invoice = Invoice(paid: 900);
        var store = new FakeStore(invoice);
        await Assert.ThrowsAsync<FinanceConflictException>(() => new RecordFeePaymentHandler(store, Clock).Handle(Payment(invoice, 100.01m), default));
        Assert.Equal(900, invoice.PaidAmount);
        Assert.Empty(store.Payments);
        Assert.Equal(0, store.Saves);
    }

    [Theory]
    [InlineData("Card")]
    [InlineData("")]
    [InlineData(null)]
    public async Task Unsupported_payment_methods_are_rejected(string? method)
    {
        var invoice = Invoice();
        var store = new FakeStore(invoice);
        await Assert.ThrowsAsync<FinanceInputException>(() => new RecordFeePaymentHandler(store, Clock)
            .Handle(Payment(invoice) with { Method = method }, default));
        Assert.Empty(store.Payments);
    }

    [Fact]
    public async Task Future_payment_date_is_rejected_in_Dhaka_business_time()
    {
        var invoice = Invoice();
        var store = new FakeStore(invoice);
        Assert.Equal(Today, FinanceReports.Today(Clock)); // It is still Dec 1 UTC.
        await Assert.ThrowsAsync<FinanceInputException>(() => new RecordFeePaymentHandler(store, Clock)
            .Handle(Payment(invoice) with { PaidOn = Today.AddDays(1) }, default));
        Assert.Empty(store.Payments);
        await new RecordFeePaymentHandler(store, Clock).Handle(Payment(invoice), default);
        Assert.Single(store.Payments);
    }

    [Fact]
    public async Task Long_reference_or_notes_are_rejected_before_mutating_balance()
    {
        var invoice = Invoice();
        var store = new FakeStore(invoice);
        var handler = new RecordFeePaymentHandler(store, Clock);
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(Payment(invoice) with { Reference = new string('a', 101) }, default));
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(Payment(invoice) with { Notes = new string('a', 501) }, default));
        Assert.Empty(store.Payments);
        Assert.Equal(0, invoice.PaidAmount);
    }

    [Fact]
    public async Task Identical_retry_returns_existing_receipt_without_charging_twice_even_after_fully_paid()
    {
        var invoice = Invoice();
        var store = new FakeStore(invoice);
        var handler = new RecordFeePaymentHandler(store, Clock);
        var command = Payment(invoice, 1000) with { Method = "Cash", Notes = "  Paid  in office " };
        var first = await handler.Handle(command, default);
        var retry = await handler.Handle(command with { Method = "cash", Notes = "Paid in office" }, default);
        Assert.Equal(first.Payments[0].Id, retry.Payments[0].Id);
        Assert.Equal(first.Payments[0].ReceiptNo, retry.Payments[0].ReceiptNo);
        Assert.Equal(1000, invoice.PaidAmount);
        Assert.Single(store.Payments);
        Assert.Equal(1, store.Saves);
    }

    [Fact]
    public async Task Reusing_request_id_for_changed_payload_or_different_invoice_conflicts()
    {
        var invoice = Invoice();
        var other = Invoice();
        var store = new FakeStore(invoice, other);
        var handler = new RecordFeePaymentHandler(store, Clock);
        var command = Payment(invoice);
        await handler.Handle(command, default);
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(command with { Amount = 301 }, default));
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(command with { InvoiceId = other.Id }, default));
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(command with { PaidOn = Today.AddDays(-1) }, default));
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(command with { Reference = "Changed" }, default));
        Assert.Single(store.Payments);
        Assert.Equal(0, other.PaidAmount);
    }

    [Fact]
    public async Task Identical_retry_committing_between_initial_lookup_and_invoice_read_is_replayed()
    {
        var invoice = Invoice();
        var store = new FakeStore(invoice);
        var command = Payment(invoice, 1000);
        var winning = new FeePayment
        {
            InvoiceId = invoice.Id, RequestId = command.RequestId, ReceiptNo = "RCPT-WINNER",
            Amount = command.Amount, PaidOn = command.PaidOn, Method = "Cash",
        };
        store.BeforeInvoiceUpdateRead = () =>
        {
            invoice.PaidAmount = 1000;
            invoice.Revision++;
            store.Payments.Add(winning);
        };
        var result = await new RecordFeePaymentHandler(store, Clock).Handle(command, default);
        Assert.Equal(winning.Id, Assert.Single(result.Payments).Id);
        Assert.Equal(0, result.Invoice.Balance);
        Assert.Equal(0, store.Saves);
    }

    [Fact]
    public async Task Concurrent_save_conflict_replays_winning_identical_payment()
    {
        var invoice = Invoice();
        var store = new FakeStore(invoice);
        var command = Payment(invoice, 1000);
        var winning = new FeePayment
        {
            InvoiceId = invoice.Id, RequestId = command.RequestId, ReceiptNo = "RCPT-WINNER",
            Amount = command.Amount, PaidOn = command.PaidOn, Method = "Cash",
        };
        store.OnSave = () =>
        {
            store.Payments.Clear();
            store.Payments.Add(winning);
            throw new FinanceConflictException("Simulated unique request race");
        };
        var result = await new RecordFeePaymentHandler(store, Clock).Handle(command, default);
        Assert.Equal(winning.Id, Assert.Single(result.Payments).Id);
        Assert.True(store.ChangesCleared);
        Assert.Equal(1000, result.Invoice.PaidAmount);
    }

    [Fact]
    public async Task Concurrent_distinct_payment_conflict_is_reported_for_reload()
    {
        var invoice = Invoice();
        var store = new FakeStore(invoice) { OnSave = () => throw new FinanceConflictException("Changed") };
        store.OnClear = () => store.Payments.Clear();
        await Assert.ThrowsAsync<FinanceConflictException>(() => new RecordFeePaymentHandler(store, Clock).Handle(Payment(invoice), default));
        Assert.True(store.ChangesCleared);
    }

    [Fact]
    public async Task Cancellation_keeps_invoice_history_and_rejects_further_payment()
    {
        var invoice = Invoice();
        var store = new FakeStore(invoice);
        var cancelled = await new CancelFeeInvoiceHandler(store, Clock).Handle(new(invoice.Id, "  Duplicate invoice "), default);
        Assert.Equal("Cancelled", cancelled.Invoice.Status);
        Assert.Equal("Duplicate invoice", cancelled.Invoice.CancelReason);
        Assert.Equal(0, cancelled.Invoice.Balance);
        Assert.Single(store.Invoices);
        Assert.Equal(Clock.GetUtcNow(), invoice.CancelledAt);
        await Assert.ThrowsAsync<FinanceConflictException>(() => new RecordFeePaymentHandler(store, Clock).Handle(Payment(invoice), default));
        Assert.Empty(store.Payments);
        var retry = await new CancelFeeInvoiceHandler(store, Clock).Handle(new(invoice.Id, "Retry reason"), default);
        Assert.Equal("Duplicate invoice", retry.Invoice.CancelReason);
        Assert.Equal(1, store.Saves);
    }

    [Fact]
    public async Task Invoice_with_any_payment_cannot_be_cancelled()
    {
        var invoice = Invoice(paid: 0.01m);
        var store = new FakeStore(invoice);
        await Assert.ThrowsAsync<FinanceConflictException>(() => new CancelFeeInvoiceHandler(store, Clock).Handle(new(invoice.Id, "Changed mind"), default));
        Assert.False(invoice.IsCancelled);
        Assert.Null(invoice.CancelReason);
        Assert.Equal(0, store.Saves);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a")]
    public async Task Cancellation_requires_a_reason(string? reason)
    {
        var invoice = Invoice();
        var store = new FakeStore(invoice);
        await Assert.ThrowsAsync<FinanceInputException>(() => new CancelFeeInvoiceHandler(store, Clock).Handle(new(invoice.Id, reason), default));
        Assert.False(invoice.IsCancelled);
    }

    [Theory]
    [InlineData(0, -1, false, "Overdue")]
    [InlineData(200, -1, false, "Overdue")]
    [InlineData(200, 0, false, "Partial")]
    [InlineData(0, 0, false, "Unpaid")]
    [InlineData(1000, -1, false, "Paid")]
    [InlineData(0, -1, true, "Cancelled")]
    public void Status_prioritizes_cancellation_paid_and_overdue_correctly(decimal paid, int offset, bool cancelled, string status)
    {
        var invoice = Invoice(paid: paid);
        invoice.DueDate = Today.AddDays(offset);
        invoice.IsCancelled = cancelled;
        Assert.Equal(status, FinanceReports.Invoice(invoice, Today).Status);
    }

    [Fact]
    public async Task List_returns_server_filtered_totals_instead_of_summing_current_page()
    {
        var invoice = Invoice(amount: 10);
        var store = new FakeStore(invoice) { PageData = new([invoice], 21, 2100.75m, 500.25m, 1600.50m, 800) };
        var result = await new ListFeeInvoicesHandler(store, Clock).Handle(new("  DEMO-ST-0001 ", "overdue", 2, 10), default);
        Assert.Equal("DEMO-ST-0001", store.LastFilter!.Search);
        Assert.Equal("Overdue", store.LastFilter.Status);
        Assert.Equal(3, result.TotalPages);
        Assert.Equal(21, result.Summary.InvoiceCount);
        Assert.Equal(2100.75m, result.Summary.TotalAmount);
        Assert.Equal(500.25m, result.Summary.PaidAmount);
        Assert.Equal(1600.50m, result.Summary.OutstandingAmount);
        Assert.Single(result.Items);
    }

    [Theory]
    [InlineData(0,10,null)]
    [InlineData(1000001,10,null)]
    [InlineData(1,0,null)]
    [InlineData(1,101,null)]
    [InlineData(1,10,"Invalid")]
    public async Task Invalid_list_filters_are_rejected(int page, int pageSize, string? status)
    {
        var store = new FakeStore();
        await Assert.ThrowsAsync<FinanceInputException>(() => new ListFeeInvoicesHandler(store, Clock).Handle(new(null, status, page, pageSize), default));
        Assert.Null(store.LastFilter);
    }

    [Fact]
    public async Task Student_search_requires_specific_text_caps_and_deduplicates_results()
    {
        var students = Enumerable.Range(0, 25).Select(_ => Student()).ToArray();
        var directory = new FakeDirectory(students.Concat([students[0]]).ToArray());
        var handler = new SearchFinanceStudentsHandler(directory);
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(new("a"), default));
        var results = await handler.Handle(new("  DEMO-ST-0001  "), default);
        Assert.Equal(20, results.Count);
        Assert.Equal(20, results.Select(student => student.Id).Distinct().Count());
        Assert.Equal("DEMO-ST-0001", directory.LastSearch);
    }

    [Fact]
    public void Legacy_invoice_keeps_existing_balance_without_fabricating_receipts()
    {
        var invoice = new FeeInvoice { StudentId = Guid.NewGuid(), Title = "Old fee", Amount = 500.75m, PaidAmount = 100.25m, DueDate = Today };
        var detail = FinanceReports.Detail(invoice, [], Today);
        Assert.Equal(400.50m, detail.Invoice.Balance);
        Assert.Equal(100.25m, detail.Invoice.PaidAmount);
        Assert.StartsWith("INV-", detail.Invoice.InvoiceNo);
        Assert.Empty(detail.Payments);
    }

    [Fact]
    public async Task Get_payment_replay_and_cancel_responses_use_atomic_detail_snapshot_reads()
    {
        var invoice = Invoice();
        var cancellable = Invoice();
        var store = new FakeStore(invoice, cancellable) { RejectSeparateDetailReads = true };
        var initial = await new GetFeeInvoiceHandler(store, Clock).Handle(new(invoice.Id), default);
        Assert.Equal(1000, initial.Invoice.Balance);
        var command = Payment(invoice);
        var recorded = await new RecordFeePaymentHandler(store, Clock).Handle(command, default);
        Assert.Equal(recorded.Invoice.PaidAmount, recorded.Payments.Sum(payment => payment.Amount));
        var replay = await new RecordFeePaymentHandler(store, Clock).Handle(command, default);
        Assert.Equal(recorded.Payments[0].Id, Assert.Single(replay.Payments).Id);
        var cancelled = await new CancelFeeInvoiceHandler(store, Clock).Handle(new(cancellable.Id, "Duplicate invoice"), default);
        Assert.Equal("Cancelled", cancelled.Invoice.Status);
        Assert.Equal(4, store.AtomicDetailReads);
    }

    private sealed class FrozenClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
    private sealed class FakeDirectory(IReadOnlyList<FinanceStudent> students) : IFinanceStudentDirectory
    {
        public bool ReturnFirstForEveryId { get; init; }
        public string? LastSearch { get; private set; }
        public Task<FinanceStudent?> GetAsync(Guid studentId, CancellationToken ct) => Task.FromResult(
            ReturnFirstForEveryId ? students.FirstOrDefault() : students.FirstOrDefault(student => student.Id == studentId));
        public Task<IReadOnlyList<FinanceStudent>> SearchAsync(string search, CancellationToken ct)
        {
            LastSearch = search;
            return Task.FromResult(students);
        }
    }
    private sealed class FakeStore(params FeeInvoice[] invoices) : IFinanceStore
    {
        public List<FeeInvoice> Invoices { get; } = [.. invoices];
        public List<FeePayment> Payments { get; } = [];
        public int Saves { get; private set; }
        public FinanceInvoiceFilter? LastFilter { get; private set; }
        public FinanceInvoicePageData? PageData { get; init; }
        public Action? BeforeInvoiceUpdateRead { get; set; }
        public Action? OnSave { get; set; }
        public Action? OnClear { get; set; }
        public bool ChangesCleared { get; private set; }
        public bool RejectSeparateDetailReads { get; init; }
        public int AtomicDetailReads { get; private set; }
        public Task<FinanceInvoicePageData> ListAsync(FinanceInvoiceFilter filter, DateOnly today, CancellationToken ct = default)
        {
            LastFilter = filter;
            return Task.FromResult(PageData ?? new(Invoices, Invoices.Count, 0, 0, 0, 0));
        }
        public Task<FeeInvoice?> GetAsync(Guid invoiceId, CancellationToken ct = default)
        {
            if (RejectSeparateDetailReads) throw new InvalidOperationException("Separate invoice reads do not provide a detail snapshot.");
            return Task.FromResult(Invoices.FirstOrDefault(invoice => invoice.Id == invoiceId));
        }
        public Task<FeeInvoice?> GetForUpdateAsync(Guid invoiceId, CancellationToken ct = default)
        {
            BeforeInvoiceUpdateRead?.Invoke();
            return Task.FromResult(Invoices.FirstOrDefault(invoice => invoice.Id == invoiceId));
        }
        public Task<FinanceInvoiceDetailData?> ReadDetailAsync(Guid invoiceId, CancellationToken ct = default)
        {
            AtomicDetailReads++;
            var invoice = Invoices.FirstOrDefault(invoice => invoice.Id == invoiceId);
            return Task.FromResult(invoice is null ? null : new FinanceInvoiceDetailData(invoice, Payments.Where(payment => payment.InvoiceId == invoiceId).ToArray()));
        }
        public Task<IReadOnlyList<FeePayment>> PaymentsAsync(Guid invoiceId, CancellationToken ct = default)
        {
            if (RejectSeparateDetailReads) throw new InvalidOperationException("Separate receipt reads do not provide a detail snapshot.");
            return Task.FromResult<IReadOnlyList<FeePayment>>(Payments.Where(payment => payment.InvoiceId == invoiceId).ToArray());
        }
        public Task<FeePayment?> PaymentByRequestIdAsync(Guid requestId, CancellationToken ct = default) =>
            Task.FromResult(Payments.FirstOrDefault(payment => payment.RequestId == requestId));
        public Task AddInvoiceAsync(FeeInvoice invoice, CancellationToken ct = default) { Invoices.Add(invoice); return Task.CompletedTask; }
        public Task AddPaymentAsync(FeePayment payment, CancellationToken ct = default) { Payments.Add(payment); return Task.CompletedTask; }
        public Task<int> SaveChangesAsync(CancellationToken ct = default) { Saves++; OnSave?.Invoke(); return Task.FromResult(1); }
        public void ClearChanges() { ChangesCleared = true; OnClear?.Invoke(); }
    }
}
