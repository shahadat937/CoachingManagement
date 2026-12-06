using Coaching.Accounts.Application.Features;
using Coaching.BuildingBlocks.Security;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Accounts.Api.Controllers;

[ApiController]
[Route("api/ledger")]
[Authorize]
public sealed class OrganizationLedgerController(ISender sender) : ControllerBase
{
    [HttpGet("heads")]
    [RequireAnyPermission("expense-heads.view", "expenses.view", "ledger.view")]
    public Task<IActionResult> Heads(CancellationToken ct) => Execute(async () => Ok(await sender.Send(new GetLedgerHeadsQuery(), ct)));
    [HttpPost("heads")]
    [RequirePermission("expense-heads", "create")]
    public Task<IActionResult> CreateHead(CreateLedgerHeadRequest request, CancellationToken ct) => Execute(async () =>
    {
        var head = await sender.Send(new CreateLedgerHeadCommand(request.RequestId, request.Name, Actor()), ct);
        return Created($"/api/ledger/heads/{head.Id}", head);
    });
    [HttpPut("heads/{id:guid}")]
    [RequireAnyPermission("expense-heads.edit", "expense-heads.status")]
    public Task<IActionResult> UpdateHead(Guid id, UpdateLedgerHeadRequest request, CancellationToken ct) => Execute(async () =>
    {
        var original = (await sender.Send(new GetLedgerHeadsQuery(), ct)).FirstOrDefault(head => head.Id == id);
        if (original is not null && ((!string.Equals(original.Name, request.Name?.Trim(), StringComparison.Ordinal)
                && !User.HasPermission("expense-heads", "edit"))
            || (original.IsActive != request.IsActive && !User.HasPermission("expense-heads", "status")))) return Forbid();
        return Ok(await sender.Send(new UpdateLedgerHeadCommand(id, request.Revision, request.Name, request.IsActive, Actor()), ct));
    });
    [HttpGet("expenses")]
    [RequirePermission("expenses", "view")]
    public Task<IActionResult> Expenses([FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] Guid? headId,
        [FromQuery] bool includeVoided = false, [FromQuery] int page = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default) =>
        Execute(async () => Ok(await sender.Send(new ListExpensesQuery(from, to, headId, includeVoided, page, pageSize), ct)));
    [HttpGet("expenses/{id:guid}")]
    [RequirePermission("expenses", "view")]
    public Task<IActionResult> Expense(Guid id, CancellationToken ct) => Execute(async () => Ok(await sender.Send(new GetExpenseQuery(id), ct)));
    [HttpPost("expenses")]
    [RequirePermission("expenses", "create")]
    public Task<IActionResult> CreateExpense(CreateExpenseRequest request, CancellationToken ct) => Execute(async () =>
    {
        var expense = await sender.Send(new CreateExpenseCommand(request.RequestId, request.HeadId, request.Amount,
            request.PaidOn, request.Method, request.Payee, request.Description, request.Reference, request.Notes, Actor()), ct);
        return Created($"/api/ledger/expenses/{expense.Id}", expense);
    });
    [HttpPost("expenses/{id:guid}/void")]
    [RequirePermission("expenses", "status")]
    public Task<IActionResult> VoidExpense(Guid id, VoidExpenseRequest request, CancellationToken ct) => Execute(async () =>
        Ok(await sender.Send(new VoidExpenseCommand(id, request.Revision, request.Reason, Actor()), ct)));
    [HttpGet("opening")]
    [RequirePermission("ledger", "view")]
    public Task<IActionResult> Opening(CancellationToken ct) => Execute(async () => Ok(await sender.Send(new GetLedgerOpeningQuery(), ct)));
    [HttpPost("opening")]
    [RequirePermission("ledger", "edit")]
    public Task<IActionResult> SetOpening(SetLedgerOpeningRequest request, CancellationToken ct) => Execute(async () =>
        Ok(await sender.Send(new SetLedgerOpeningCommand(request.RequestId, request.Revision, request.AsOf,
            request.Cash, request.Bank, request.BKash, request.Nagad, request.Reason, Actor()), ct)));
    [HttpGet("report")]
    [RequirePermission("ledger", "view")]
    public Task<IActionResult> Report([FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] Guid? headId,
        [FromQuery] string? method, [FromQuery] int page = 1, [FromQuery] int pageSize = 10,
        [FromQuery] string? expectedVersion = null, CancellationToken ct = default) => Execute(async () =>
        Ok(await sender.Send(new GetLedgerReportQuery(from, to, headId, method, page, pageSize, expectedVersion), ct)));

    private LedgerActor Actor()
    {
        if (!Guid.TryParse(User.FindFirst("sub")?.Value, out var id) || id == Guid.Empty) throw new UnauthorizedAccessException();
        var name = User.FindFirst("name")?.Value ?? User.Identity?.Name;
        if (string.IsNullOrWhiteSpace(name) || name.Length > 256) throw new UnauthorizedAccessException();
        return new(id, name);
    }
    private async Task<IActionResult> Execute(Func<Task<IActionResult>> action)
    {
        try { return await action(); }
        catch (UnauthorizedAccessException) { return Unauthorized(); }
        catch (FinanceInputException exception)
        { return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { [exception.Field] = [exception.Message] })); }
        catch (FinanceNotFoundException exception) { return Problem(exception.Message, statusCode: 404, title: "Ledger record was not found"); }
        catch (FinanceConflictException exception) { return Problem(exception.Message, statusCode: 409, title: "Ledger record changed"); }
    }
}

public sealed record CreateLedgerHeadRequest(Guid RequestId, string? Name);
public sealed record UpdateLedgerHeadRequest(int Revision, string? Name, bool IsActive);
public sealed record CreateExpenseRequest(Guid RequestId, Guid HeadId, decimal Amount, DateOnly PaidOn, string? Method,
    string? Payee, string? Description, string? Reference = null, string? Notes = null);
public sealed record VoidExpenseRequest(int Revision, string? Reason);
public sealed record SetLedgerOpeningRequest(Guid RequestId, int Revision, DateOnly AsOf, decimal Cash, decimal Bank,
    decimal BKash, decimal Nagad, string? Reason);
