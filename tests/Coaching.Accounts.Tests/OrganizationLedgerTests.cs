using Coaching.Accounts.Application;
using Coaching.Accounts.Application.Features;
using Coaching.Accounts.Domain;
using Xunit;

namespace Coaching.Accounts.Tests;

public sealed class OrganizationLedgerTests
{
    private static readonly LedgerActor Actor = new(Guid.NewGuid(), "Finance operator");
    private static readonly DateOnly Today = new(2026, 12, 5);
    private static readonly TimeProvider Clock = new FrozenClock(new DateTimeOffset(2026, 12, 4, 19, 0, 0, TimeSpan.Zero));
    private static LedgerHead Head() => new() { RequestId = Guid.NewGuid(), Name = "Rent", OriginalName = "Rent", NormalizedName = "RENT" };
    private static CreateExpenseCommand Expense(LedgerHead head) => new(Guid.NewGuid(), head.Id, 1234.56m, Today,
        "Cash", "Building owner", "December rent", "REF-1", "Office floor", Actor);
    private static SetLedgerOpeningCommand Opening(int revision = 0) => new(Guid.NewGuid(), revision, new(2026, 12, 1),
        10000.25m, -500.50m, 50, 25.75m, "Reconciled opening balances", Actor);

    [Fact]
    public async Task Head_create_normalizes_and_replays_original_request_after_rename()
    {
        var store = new FakeStore(); var handler = new CreateLedgerHeadHandler(store);
        var request = new CreateLedgerHeadCommand(Guid.NewGuid(), "  Office   supplies  ", Actor);
        var first = await handler.Handle(request, default);
        var saved = Assert.Single(store.Heads);
        Assert.Equal("Office supplies", first.Name); Assert.Equal("Expense", first.Kind); Assert.False(first.IsSystem);
        Assert.Equal("OFFICE SUPPLIES", saved.NormalizedName);
        await new UpdateLedgerHeadHandler(store).Handle(new(first.Id, 0, "Stationery", true, Actor), default);
        var replay = await handler.Handle(request, default);
        Assert.Equal("Stationery", replay.Name); Assert.Single(store.Heads);
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(request with { Name = "Other" }, default));
    }

    [Fact]
    public async Task Head_update_requires_current_revision_and_cannot_change_system_heads()
    {
        var store = new FakeStore(); var head = Head(); store.Heads.Add(head);
        var handler = new UpdateLedgerHeadHandler(store);
        var updated = await handler.Handle(new(head.Id, 0, "Office rent", false, Actor), default);
        Assert.False(updated.IsActive); Assert.Equal(1, updated.Revision);
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(new(head.Id, 0, "Rent", true, Actor), default));
        var automatic = LedgerHead.System(LedgerRules.TeacherSalary, "Teacher salary", "Expense", "TeacherSalary"); store.Heads.Add(automatic);
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(new(automatic.Id, 0, "Manual salary", false, Actor), default));
    }

    [Theory]
    [InlineData(0)] [InlineData(-0.01)] [InlineData(10000000.01)] [InlineData(1.001)]
    public async Task Expense_rejects_invalid_money_before_staging_any_write(decimal amount)
    {
        var store = new FakeStore(); var head = Head(); store.Heads.Add(head);
        await Assert.ThrowsAsync<FinanceInputException>(() => new CreateExpenseHandler(store, Clock).Handle(Expense(head) with { Amount = amount }, default));
        Assert.Empty(store.Expenses); Assert.Equal(0, store.Saves);
    }

    [Fact]
    public async Task Expense_snapshots_head_and_signed_actor_and_replays_without_double_payment()
    {
        var store = new FakeStore(); var head = Head(); store.Heads.Add(head);
        var handler = new CreateExpenseHandler(store, Clock); var request = Expense(head);
        var first = await handler.Handle(request, default);
        Assert.Equal(1234.56m, first.Amount); Assert.Equal("Rent", first.HeadName);
        Assert.Equal(Actor.Name, first.CreatedByName); Assert.Equal(Actor.Id, store.Expenses.Single().CreatedById);
        Assert.StartsWith("EXP-20261205-", first.VoucherNo); Assert.Equal(1, head.Revision);
        head.Name = "Renamed rent"; head.IsActive = false;
        var replay = await handler.Handle(request, default);
        Assert.Equal(first.Id, replay.Id); Assert.Equal("Rent", replay.HeadName); Assert.Single(store.Expenses); Assert.Equal(1, store.Saves);
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(request with { Amount = 999 }, default));
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(request with { PaidOn = Today.AddDays(-1) }, default));
    }

    [Theory]
    [InlineData("StudentPayments", "Income")]
    [InlineData("TeacherSalary", "Expense")]
    [InlineData("OfficeStaffSalary", "Expense")]
    public async Task Automatic_income_and_salary_heads_cannot_receive_manual_expenses(string code, string kind)
    {
        var store = new FakeStore(); var head = LedgerHead.System(Guid.NewGuid(), code, kind, code); store.Heads.Add(head);
        await Assert.ThrowsAsync<FinanceInputException>(() => new CreateExpenseHandler(store, Clock).Handle(Expense(head), default));
        Assert.Empty(store.Expenses);
    }

    [Fact]
    public async Task Inactive_missing_and_future_expenses_are_rejected()
    {
        var store = new FakeStore(); var head = Head(); store.Heads.Add(head); var handler = new CreateExpenseHandler(store, Clock);
        head.IsActive = false;
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(Expense(head), default));
        head.IsActive = true;
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(Expense(head) with { PaidOn = Today.AddDays(1) }, default));
        await Assert.ThrowsAsync<FinanceNotFoundException>(() => handler.Handle(Expense(head) with { HeadId = Guid.NewGuid() }, default));
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(Expense(head) with { Method = "Cheque" }, default));
        Assert.Empty(store.Expenses);
    }

    [Fact]
    public async Task Expense_cutoff_protects_new_entries_but_preserves_prior_request_replay()
    {
        var store = new FakeStore(); var head = Head(); store.Heads.Add(head); var handler = new CreateExpenseHandler(store, Clock);
        var request = Expense(head) with { PaidOn = new(2026, 11, 30) };
        var saved = await handler.Handle(request, default);
        await new SetLedgerOpeningHandler(store, Clock).Handle(Opening(), default);
        Assert.Equal(saved.Id, (await handler.Handle(request, default)).Id);
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(request with { RequestId = Guid.NewGuid() }, default));
        Assert.Single(store.Expenses);
    }

    [Fact]
    public async Task Void_preserves_original_voucher_and_captures_reason_actor_and_time()
    {
        var store = new FakeStore(); var head = Head(); store.Heads.Add(head);
        var created = await new CreateExpenseHandler(store, Clock).Handle(Expense(head), default);
        var handler = new VoidExpenseHandler(store, Clock); var command = new VoidExpenseCommand(created.Id, 0, "Duplicate paper entry", Actor);
        var result = await handler.Handle(command, default);
        Assert.True(result.IsVoided); Assert.Equal(1, result.Revision); Assert.Equal(created.Amount, result.Amount);
        Assert.Equal(Actor.Name, result.VoidedByName); Assert.Equal(Clock.GetUtcNow(), result.VoidedAt); Assert.Single(store.Expenses);
        Assert.Equal(result, await handler.Handle(command, default));
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(command with { Reason = "Different reason" }, default));
        Assert.Equal(2, store.Saves);
    }

    [Fact]
    public async Task Void_requires_reason_and_current_revision_before_changing_payment()
    {
        var store = new FakeStore(); var head = Head(); store.Heads.Add(head);
        var created = await new CreateExpenseHandler(store, Clock).Handle(Expense(head), default);
        var handler = new VoidExpenseHandler(store, Clock);
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(new(created.Id, 0, "", Actor), default));
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(new(created.Id, 1, "Correction", Actor), default));
        Assert.False(store.Expenses.Single().IsVoided);
    }

    [Fact]
    public async Task Opening_is_append_only_signed_and_replays_original_version_after_subsequent_change()
    {
        var store = new FakeStore(); var handler = new SetLedgerOpeningHandler(store, Clock);
        var command = Opening(); var first = await handler.Handle(command, default);
        var second = await handler.Handle(Opening(1) with { Cash = 12000, Reason = "Cash count correction" }, default);
        Assert.Equal(1, first.Revision); Assert.Equal(2, second.Revision); Assert.Equal(-500.50m, first.Bank);
        Assert.Equal(first.Id, (await handler.Handle(command, default)).Id); Assert.Equal(2, store.Openings.Count);
        var history = await new GetLedgerOpeningHandler(store).Handle(new(), default);
        Assert.Equal(second.Id, history.Current!.Id); Assert.Equal(new[] { 2, 1 }, history.History.Select(item => item.Revision));
        Assert.Equal(Actor.Id, store.Openings.First().CreatedById);
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(command with { Cash = 999 }, default));
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(Opening(), default));
    }

    [Theory]
    [InlineData(1000000000.01)] [InlineData(-1000000000.01)] [InlineData(1.001)]
    public async Task Opening_rejects_out_of_bounds_or_fractional_paisa(decimal amount)
    {
        var store = new FakeStore();
        await Assert.ThrowsAsync<FinanceInputException>(() => new SetLedgerOpeningHandler(store, Clock).Handle(Opening() with { Cash = amount }, default));
        Assert.Empty(store.Openings);
    }

    [Fact]
    public async Task Opening_rejects_future_dates_and_empty_reason_without_writes()
    {
        var store = new FakeStore(); var handler = new SetLedgerOpeningHandler(store, Clock);
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(Opening() with { AsOf = Today.AddDays(1) }, default));
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(Opening() with { Reason = " " }, default));
        Assert.Empty(store.Openings);
    }

    [Fact]
    public async Task Report_validates_filters_and_passes_normalized_method_and_version()
    {
        var store = new FakeStore(); var handler = new GetLedgerReportHandler(store);
        await handler.Handle(new(Today, Today, null, " bank ", 2, 1, " abc "), default);
        Assert.NotNull(store.Filter); Assert.Equal("Bank", store.Filter!.Method); Assert.Equal("abc", store.Filter.ExpectedVersion); Assert.Equal(2, store.Filter.Page);
        Assert.Throws<FinanceInputException>(() => LedgerRules.Filter(Today, Today.AddDays(-1), null, null, 1, 10));
        Assert.Throws<FinanceInputException>(() => LedgerRules.Filter(Today, Today.AddYears(11), null, null, 1, 10));
        Assert.Throws<FinanceInputException>(() => LedgerRules.Filter(Today, Today, Guid.Empty, null, 1, 10));
        Assert.Throws<FinanceInputException>(() => LedgerRules.Filter(Today, Today, null, "Card", 1, 10));
        Assert.Throws<FinanceInputException>(() => LedgerRules.Filter(Today, Today, null, null, 0, 10));
        Assert.Throws<FinanceInputException>(() => LedgerRules.Filter(Today, Today, null, null, 1, 101));
    }

    [Fact]
    public async Task Missing_actor_identity_cannot_create_financial_records()
    {
        var store = new FakeStore(); var head = Head(); store.Heads.Add(head); var badActor = Actor with { Id = Guid.Empty };
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new CreateExpenseHandler(store, Clock).Handle(Expense(head) with { Actor = badActor }, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new SetLedgerOpeningHandler(store, Clock).Handle(Opening() with { Actor = badActor }, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new CreateLedgerHeadHandler(store).Handle(new(Guid.NewGuid(), "Rent", badActor), default));
        Assert.Equal(0, store.Saves);
    }

    private sealed class FrozenClock(DateTimeOffset now) : TimeProvider { public override DateTimeOffset GetUtcNow() => now; }
    private sealed class FakeStore : IOrganizationLedgerStore
    {
        public List<LedgerHead> Heads { get; } = [];
        public List<ExpenseVoucher> Expenses { get; } = [];
        public List<LedgerOpening> Openings { get; } = [];
        public int Saves { get; private set; }
        public LedgerFilter? Filter { get; private set; }
        public Task<IReadOnlyList<LedgerHead>> HeadsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<LedgerHead>>(Heads);
        public Task<LedgerHead?> HeadAsync(Guid id, bool tracked, CancellationToken ct) => Task.FromResult(Heads.SingleOrDefault(item => item.Id == id));
        public Task<LedgerHead?> HeadByRequestAsync(Guid requestId, CancellationToken ct) => Task.FromResult(Heads.SingleOrDefault(item => item.RequestId == requestId));
        public Task AddHeadAsync(LedgerHead head, CancellationToken ct) { Heads.Add(head); return Task.CompletedTask; }
        public Task<ExpenseVoucher?> ExpenseAsync(Guid id, bool tracked, CancellationToken ct) => Task.FromResult(Expenses.SingleOrDefault(item => item.Id == id));
        public Task<ExpenseVoucher?> ExpenseByRequestAsync(Guid requestId, CancellationToken ct) => Task.FromResult(Expenses.SingleOrDefault(item => item.RequestId == requestId));
        public Task AddExpenseAsync(ExpenseVoucher expense, CancellationToken ct) { Expenses.Add(expense); return Task.CompletedTask; }
        public Task<ExpensePage> ExpensesAsync(LedgerFilter filter, bool includeVoided, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<LedgerOpening>> OpeningsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<LedgerOpening>>(Openings);
        public Task<LedgerOpening?> OpeningByRequestAsync(Guid requestId, CancellationToken ct) => Task.FromResult(Openings.SingleOrDefault(item => item.RequestId == requestId));
        public Task AddOpeningAsync(LedgerOpening opening, CancellationToken ct) { Openings.Add(opening); return Task.CompletedTask; }
        public Task<LedgerReport> ReportAsync(LedgerFilter filter, CancellationToken ct)
        {
            Filter = filter;
            return Task.FromResult(new LedgerReport(filter.From, filter.To, filter.HeadId, filter.Method, false, null, 0, 0, 0, 0, 0,
                [], 0, filter.Page, filter.PageSize, 0, [], [], 0, 0, "version"));
        }
        public Task SaveAsync(CancellationToken ct) { Saves++; return Task.CompletedTask; }
        public void ClearChanges() { }
    }
}
