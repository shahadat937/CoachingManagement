using Coaching.Accounts.Domain;
using MediatR;

namespace Coaching.Accounts.Application.Features;

public sealed record LedgerActor(Guid Id, string Name);
public sealed record LedgerHeadDto(Guid Id, string Name, string Kind, string Code, bool IsSystem, bool IsActive, int Revision);
public sealed record ExpenseDto(Guid Id, Guid RequestId, string VoucherNo, Guid HeadId, string HeadName, decimal Amount,
    DateOnly PaidOn, string Method, string Payee, string Description, string? Reference, string? Notes,
    DateTimeOffset CreatedAt, string CreatedByName, bool IsVoided, string? VoidReason, DateTimeOffset? VoidedAt,
    string? VoidedByName, int Revision);
public sealed record ExpensePage(IReadOnlyList<ExpenseDto> Items, int TotalCount, int Page, int PageSize, int TotalPages, decimal TotalAmount);
public sealed record LedgerOpeningDto(Guid Id, Guid RequestId, int Revision, DateOnly AsOf, decimal Cash, decimal Bank,
    decimal BKash, decimal Nagad, string Reason, DateTimeOffset CreatedAt, string CreatedByName);
public sealed record LedgerOpeningHistory(LedgerOpeningDto? Current, IReadOnlyList<LedgerOpeningDto> History);
public sealed record LedgerRow(Guid Id, string Source, Guid SourceId, DateOnly Date, DateTimeOffset CreatedAt,
    string VoucherNo, Guid HeadId, string HeadName, string HeadCode, string Description, string Party, string Method,
    decimal Income, decimal Expense, decimal? Balance);
public sealed record LedgerHeadTotal(Guid HeadId, string HeadName, string HeadCode, decimal Income, decimal Expense);
public sealed record LedgerMethodTotal(string Method, decimal Income, decimal Expense);
public sealed record LedgerReport(DateOnly From, DateOnly To, Guid? HeadId, string? Method, bool OpeningConfigured,
    DateOnly? OpeningAsOf, decimal? OpeningBalance, decimal TotalIncome, decimal TotalExpense, decimal NetMovement,
    decimal? ClosingBalance, IReadOnlyList<LedgerRow> Items, int TotalCount, int Page, int PageSize, int TotalPages,
    IReadOnlyList<LedgerHeadTotal> HeadTotals, IReadOnlyList<LedgerMethodTotal> MethodTotals,
    decimal LegacyStudentCollections, decimal LegacySalaryPayouts, string Version);

public sealed record GetLedgerHeadsQuery : IRequest<IReadOnlyList<LedgerHeadDto>>;
public sealed class GetLedgerHeadsHandler(IOrganizationLedgerStore store) : IRequestHandler<GetLedgerHeadsQuery, IReadOnlyList<LedgerHeadDto>>
{
    public async Task<IReadOnlyList<LedgerHeadDto>> Handle(GetLedgerHeadsQuery query, CancellationToken ct) =>
        (await store.HeadsAsync(ct)).Select(LedgerRules.Head).ToArray();
}

public sealed record CreateLedgerHeadCommand(Guid RequestId, string? Name, LedgerActor Actor) : IRequest<LedgerHeadDto>;
public sealed class CreateLedgerHeadHandler(IOrganizationLedgerStore store) : IRequestHandler<CreateLedgerHeadCommand, LedgerHeadDto>
{
    public async Task<LedgerHeadDto> Handle(CreateLedgerHeadCommand command, CancellationToken ct)
    {
        LedgerRules.Actor(command.Actor); LedgerRules.Id(command.RequestId, "requestId");
        var name = FinanceInput.RequiredText(command.Name, 2, 100, "name");
        var existing = await store.HeadByRequestAsync(command.RequestId, ct);
        if (existing is not null) return Replay(existing, name);
        var head = new LedgerHead { RequestId = command.RequestId, Name = name, OriginalName = name, NormalizedName = name.ToUpperInvariant() };
        await store.AddHeadAsync(head, ct);
        try { await store.SaveAsync(ct); }
        catch (FinanceConflictException)
        {
            store.ClearChanges(); existing = await store.HeadByRequestAsync(command.RequestId, ct);
            if (existing is null) throw;
            return Replay(existing, name);
        }
        return LedgerRules.Head(head);
    }
    private static LedgerHeadDto Replay(LedgerHead head, string name) => head.OriginalName == name
        ? LedgerRules.Head(head) : throw new FinanceConflictException("This request ID was used for a different expense head.");
}

public sealed record UpdateLedgerHeadCommand(Guid Id, int Revision, string? Name, bool IsActive, LedgerActor Actor) : IRequest<LedgerHeadDto>;
public sealed class UpdateLedgerHeadHandler(IOrganizationLedgerStore store) : IRequestHandler<UpdateLedgerHeadCommand, LedgerHeadDto>
{
    public async Task<LedgerHeadDto> Handle(UpdateLedgerHeadCommand command, CancellationToken ct)
    {
        LedgerRules.Actor(command.Actor); LedgerRules.Id(command.Id, "headId");
        var name = FinanceInput.RequiredText(command.Name, 2, 100, "name");
        var head = await store.HeadAsync(command.Id, true, ct) ?? throw new FinanceNotFoundException("Expense head was not found.");
        if (head.IsSystem) throw new FinanceConflictException("Automatic student and salary heads cannot be changed.");
        LedgerRules.Revision(head.Revision, command.Revision);
        head.Name = name; head.NormalizedName = name.ToUpperInvariant(); head.IsActive = command.IsActive; head.Revision++;
        await store.SaveAsync(ct);
        return LedgerRules.Head(head);
    }
}

public sealed record ListExpensesQuery(DateOnly From, DateOnly To, Guid? HeadId = null, bool IncludeVoided = false, int Page = 1, int PageSize = 10) : IRequest<ExpensePage>;
public sealed class ListExpensesHandler(IOrganizationLedgerStore store) : IRequestHandler<ListExpensesQuery, ExpensePage>
{
    public Task<ExpensePage> Handle(ListExpensesQuery query, CancellationToken ct) => store.ExpensesAsync(
        LedgerRules.Filter(query.From, query.To, query.HeadId, null, query.Page, query.PageSize), query.IncludeVoided, ct);
}
public sealed record GetExpenseQuery(Guid Id) : IRequest<ExpenseDto>;
public sealed class GetExpenseHandler(IOrganizationLedgerStore store) : IRequestHandler<GetExpenseQuery, ExpenseDto>
{
    public async Task<ExpenseDto> Handle(GetExpenseQuery query, CancellationToken ct)
    {
        LedgerRules.Id(query.Id, "expenseId");
        return LedgerRules.Expense(await store.ExpenseAsync(query.Id, false, ct) ?? throw new FinanceNotFoundException("Expense voucher was not found."));
    }
}

public sealed record CreateExpenseCommand(Guid RequestId, Guid HeadId, decimal Amount, DateOnly PaidOn, string? Method,
    string? Payee, string? Description, string? Reference, string? Notes, LedgerActor Actor) : IRequest<ExpenseDto>;
public sealed class CreateExpenseHandler(IOrganizationLedgerStore store, TimeProvider clock) : IRequestHandler<CreateExpenseCommand, ExpenseDto>
{
    public async Task<ExpenseDto> Handle(CreateExpenseCommand command, CancellationToken ct)
    {
        LedgerRules.Actor(command.Actor); LedgerRules.Id(command.RequestId, "requestId"); LedgerRules.Id(command.HeadId, "headId");
        FinanceInput.Money(command.Amount, "amount"); FinanceInput.Date(command.PaidOn, "paidOn");
        if (command.PaidOn > FinanceReports.Today(clock)) throw new FinanceInputException("paidOn", "Expense payment date cannot be in the future.");
        var method = FinanceInput.Method(command.Method); var payee = FinanceInput.RequiredText(command.Payee, 2, 200, "payee");
        var description = FinanceInput.RequiredText(command.Description, 2, 300, "description");
        var reference = FinanceInput.OptionalText(command.Reference, 100, "reference"); var notes = FinanceInput.OptionalText(command.Notes, 500, "notes");
        var existing = await store.ExpenseByRequestAsync(command.RequestId, ct);
        if (existing is not null) return Replay(existing);
        var opening = (await store.OpeningsAsync(ct)).MaxBy(item => item.Revision);
        if (opening is not null && command.PaidOn < opening.AsOf)
            throw new FinanceInputException("paidOn", "Expense payment date must be on or after the configured opening balance date.");
        var head = await store.HeadAsync(command.HeadId, true, ct) ?? throw new FinanceNotFoundException("Expense head was not found.");
        if (head.IsSystem || head.Kind != "Expense") throw new FinanceInputException("headId", "Choose a manual expense head. Salary payouts appear automatically.");
        if (!head.IsActive) throw new FinanceConflictException("Reactivate the expense head before recording another expense.");
        var expense = new ExpenseVoucher { RequestId = command.RequestId, HeadId = head.Id, HeadName = head.Name,
            Amount = command.Amount, PaidOn = command.PaidOn, Method = method, Payee = payee, Description = description,
            Reference = reference, Notes = notes, CreatedById = command.Actor.Id, CreatedByName = command.Actor.Name };
        expense.VoucherNo = $"EXP-{FinanceReports.Today(clock):yyyyMMdd}-{expense.Id:N}";
        await store.AddExpenseAsync(expense, ct);
        // Serialize recording with head deactivation/rename so a snapshot never
        // silently bypasses a concurrent change to the selected head.
        head.Revision++;
        try { await store.SaveAsync(ct); }
        catch (FinanceConflictException)
        {
            store.ClearChanges(); existing = await store.ExpenseByRequestAsync(command.RequestId, ct);
            if (existing is null) throw;
            return Replay(existing);
        }
        return LedgerRules.Expense(expense);

        ExpenseDto Replay(ExpenseVoucher saved)
        {
            if (saved.HeadId != command.HeadId || saved.Amount != command.Amount || saved.PaidOn != command.PaidOn
                || saved.Method != method || saved.Payee != payee || saved.Description != description || saved.Reference != reference || saved.Notes != notes)
                throw new FinanceConflictException("This request ID was used for a different expense voucher.");
            return LedgerRules.Expense(saved);
        }
    }
}

public sealed record VoidExpenseCommand(Guid Id, int Revision, string? Reason, LedgerActor Actor) : IRequest<ExpenseDto>;
public sealed class VoidExpenseHandler(IOrganizationLedgerStore store, TimeProvider clock) : IRequestHandler<VoidExpenseCommand, ExpenseDto>
{
    public async Task<ExpenseDto> Handle(VoidExpenseCommand command, CancellationToken ct)
    {
        LedgerRules.Actor(command.Actor); LedgerRules.Id(command.Id, "expenseId");
        var reason = FinanceInput.RequiredText(command.Reason, 2, 500, "reason");
        var expense = await store.ExpenseAsync(command.Id, true, ct) ?? throw new FinanceNotFoundException("Expense voucher was not found.");
        if (expense.IsVoided)
        {
            if (expense.VoidReason != reason || command.Revision < 0 || command.Revision > expense.Revision)
                throw new FinanceConflictException("This expense voucher was already voided with different details.");
            return LedgerRules.Expense(expense);
        }
        LedgerRules.Revision(expense.Revision, command.Revision);
        expense.IsVoided = true; expense.VoidReason = reason; expense.VoidedAt = clock.GetUtcNow();
        expense.VoidedById = command.Actor.Id; expense.VoidedByName = command.Actor.Name; expense.Revision++;
        await store.SaveAsync(ct);
        return LedgerRules.Expense(expense);
    }
}

public sealed record GetLedgerOpeningQuery : IRequest<LedgerOpeningHistory>;
public sealed class GetLedgerOpeningHandler(IOrganizationLedgerStore store) : IRequestHandler<GetLedgerOpeningQuery, LedgerOpeningHistory>
{
    public async Task<LedgerOpeningHistory> Handle(GetLedgerOpeningQuery query, CancellationToken ct)
    {
        var history = (await store.OpeningsAsync(ct)).OrderByDescending(item => item.Revision).Select(LedgerRules.Opening).ToArray();
        return new(history.FirstOrDefault(), history);
    }
}
public sealed record SetLedgerOpeningCommand(Guid RequestId, int Revision, DateOnly AsOf, decimal Cash, decimal Bank,
    decimal BKash, decimal Nagad, string? Reason, LedgerActor Actor) : IRequest<LedgerOpeningDto>;
public sealed class SetLedgerOpeningHandler(IOrganizationLedgerStore store, TimeProvider clock) : IRequestHandler<SetLedgerOpeningCommand, LedgerOpeningDto>
{
    public async Task<LedgerOpeningDto> Handle(SetLedgerOpeningCommand command, CancellationToken ct)
    {
        LedgerRules.Actor(command.Actor); LedgerRules.Id(command.RequestId, "requestId"); FinanceInput.Date(command.AsOf, "asOf");
        if (command.AsOf > FinanceReports.Today(clock)) throw new FinanceInputException("asOf", "Opening balance date cannot be in the future.");
        foreach (var amount in new[] { command.Cash, command.Bank, command.BKash, command.Nagad })
            if (amount is < -1_000_000_000 or > 1_000_000_000 || decimal.Round(amount, 2) != amount)
                throw new FinanceInputException("balance", "Opening balances must be between -1000000000 and 1000000000 with at most two decimal places.");
        var reason = FinanceInput.RequiredText(command.Reason, 2, 500, "reason");
        var existing = await store.OpeningByRequestAsync(command.RequestId, ct);
        if (existing is not null) return Replay(existing);
        var previous = (await store.OpeningsAsync(ct)).MaxBy(item => item.Revision);
        LedgerRules.Revision(previous?.Revision ?? 0, command.Revision);
        var opening = new LedgerOpening { RequestId = command.RequestId, Revision = checked(command.Revision + 1),
            AsOf = command.AsOf, Cash = command.Cash, Bank = command.Bank, BKash = command.BKash, Nagad = command.Nagad,
            Reason = reason, CreatedById = command.Actor.Id, CreatedByName = command.Actor.Name };
        await store.AddOpeningAsync(opening, ct);
        try { await store.SaveAsync(ct); }
        catch (FinanceConflictException)
        {
            store.ClearChanges(); existing = await store.OpeningByRequestAsync(command.RequestId, ct);
            if (existing is null) throw;
            return Replay(existing);
        }
        return LedgerRules.Opening(opening);

        LedgerOpeningDto Replay(LedgerOpening saved)
        {
            if (saved.Revision != (long)command.Revision + 1 || saved.AsOf != command.AsOf || saved.Cash != command.Cash
                || saved.Bank != command.Bank || saved.BKash != command.BKash || saved.Nagad != command.Nagad || saved.Reason != reason)
                throw new FinanceConflictException("This request ID was used for a different opening balance.");
            return LedgerRules.Opening(saved);
        }
    }
}

public sealed record GetLedgerReportQuery(DateOnly From, DateOnly To, Guid? HeadId = null, string? Method = null, int Page = 1, int PageSize = 10, string? ExpectedVersion = null) : IRequest<LedgerReport>;
public sealed class GetLedgerReportHandler(IOrganizationLedgerStore store) : IRequestHandler<GetLedgerReportQuery, LedgerReport>
{
    public Task<LedgerReport> Handle(GetLedgerReportQuery query, CancellationToken ct) => store.ReportAsync(
        LedgerRules.Filter(query.From, query.To, query.HeadId, query.Method, query.Page, query.PageSize) with { ExpectedVersion = FinanceInput.OptionalText(query.ExpectedVersion, 64, "expectedVersion") }, ct);
}

public static class LedgerRules
{
    public static readonly Guid StudentPayments = Guid.Parse("71ed0000-0000-4000-8000-000000000001");
    public static readonly Guid TeacherSalary = Guid.Parse("71ed0000-0000-4000-8000-000000000002");
    public static readonly Guid OfficeStaffSalary = Guid.Parse("71ed0000-0000-4000-8000-000000000003");
    public static void Actor(LedgerActor actor)
    {
        if (actor is null || actor.Id == Guid.Empty || string.IsNullOrWhiteSpace(actor.Name) || actor.Name.Length > 256)
            throw new UnauthorizedAccessException();
    }
    public static void Id(Guid id, string field) { if (id == Guid.Empty) throw new FinanceInputException(field, "Select a valid record."); }
    public static void Revision(int actual, int expected)
    {
        if (expected < 0 || actual != expected || actual == int.MaxValue) throw new FinanceConflictException("This record changed. Reload it and try again.");
    }
    public static LedgerFilter Filter(DateOnly from, DateOnly to, Guid? headId, string? method, int page, int pageSize)
    {
        FinanceInput.Date(from, "from"); FinanceInput.Date(to, "to");
        if (to < from || to.DayNumber - from.DayNumber > 3660) throw new FinanceInputException("to", "Choose a date range of at most ten years ending on or after the start date.");
        if (headId == Guid.Empty) throw new FinanceInputException("headId", "Select a valid head.");
        if (page is < 1 or > 1_000_000 || pageSize is < 1 or > 100) throw new FinanceInputException("page", "Use a valid page and a page size between 1 and 100.");
        return new(from, to, headId, string.IsNullOrWhiteSpace(method) ? null : FinanceInput.Method(method), page, pageSize);
    }
    public static LedgerHeadDto Head(LedgerHead item) => new(item.Id, item.Name, item.Kind, item.Code, item.IsSystem, item.IsActive, item.Revision);
    public static ExpenseDto Expense(ExpenseVoucher item) => new(item.Id, item.RequestId, item.VoucherNo, item.HeadId, item.HeadName,
        item.Amount, item.PaidOn, item.Method, item.Payee, item.Description, item.Reference, item.Notes, item.CreatedAt,
        item.CreatedByName, item.IsVoided, item.VoidReason, item.VoidedAt, item.VoidedByName, item.Revision);
    public static LedgerOpeningDto Opening(LedgerOpening item) => new(item.Id, item.RequestId, item.Revision, item.AsOf,
        item.Cash, item.Bank, item.BKash, item.Nagad, item.Reason, item.CreatedAt, item.CreatedByName);
}
