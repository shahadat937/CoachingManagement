using Coaching.BuildingBlocks.Security;
using Coaching.Accounts.Application.Features;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Accounts.Api.Controllers;

[ApiController]
[Route("api/fee-invoices")]
[Authorize]
public class FeeInvoicesController(ISender sender) : ControllerBase
{
    [HttpGet]
    [RequirePermission("fee-collections", "view")]
    public Task<IActionResult> List([FromQuery] string? search, [FromQuery] string? status,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default) =>
        Execute(async () => Ok(await sender.Send(new ListFeeInvoicesQuery(search, status, page, pageSize), ct)));

    [HttpGet("students")]
    [RequirePermission("fee-collections", "view")]
    public Task<IActionResult> Students([FromQuery] string? search, CancellationToken ct) =>
        Execute(async () => Ok(await sender.Send(new SearchFinanceStudentsQuery(search), ct)));

    [HttpGet("{id:guid}")]
    [RequirePermission("fee-collections", "view")]
    public Task<IActionResult> Get(Guid id, CancellationToken ct) =>
        Execute(async () => Ok(await sender.Send(new GetFeeInvoiceQuery(id), ct)));

    [HttpPost]
    [RequirePermission("fee-collections", "create")]
    public Task<IActionResult> Create(CreateFeeInvoiceRequest request, CancellationToken ct) => Execute(async () =>
    {
        var detail = await sender.Send(new CreateFeeInvoiceCommand(request.StudentId, request.Title, request.Amount, request.DueDate), ct);
        return Created($"/api/fee-invoices/{detail.Invoice.Id}", detail);
    });

    [HttpPost("{id:guid}/payments")]
    [RequirePermission("fee-collections", "create")]
    public Task<IActionResult> RecordPayment(Guid id, RecordFeePaymentRequest request, CancellationToken ct) =>
        Execute(async () => Ok(await sender.Send(new RecordFeePaymentCommand(id, request.RequestId,
            request.Amount, request.PaidOn, request.Method, request.Reference, request.Notes), ct)));

    [HttpPost("{id:guid}/cancel")]
    [RequirePermission("fee-collections", "status")]
    public Task<IActionResult> Cancel(Guid id, CancelFeeInvoiceRequest request, CancellationToken ct) =>
        Execute(async () => Ok(await sender.Send(new CancelFeeInvoiceCommand(id, request.Reason), ct)));

    private async Task<IActionResult> Execute(Func<Task<IActionResult>> action)
    {
        try { return await action(); }
        catch (FinanceInputException exception)
        {
            return ValidationProblem(new ValidationProblemDetails(
                new Dictionary<string, string[]> { [exception.Field] = [exception.Message] }));
        }
        catch (FinanceNotFoundException exception) { return Problem(exception.Message, statusCode: 404, title: "Invoice was not found"); }
        catch (FinanceConflictException exception) { return Problem(exception.Message, statusCode: 409, title: "Invoice cannot be changed"); }
        catch (FinanceDependencyException exception) { return Problem(exception.Message, statusCode: 503, title: "Student directory is unavailable"); }
    }
}

public sealed record CreateFeeInvoiceRequest(Guid StudentId, string? Title, decimal Amount, DateOnly DueDate);
public sealed record RecordFeePaymentRequest(Guid RequestId, decimal Amount, DateOnly PaidOn, string? Method, string? Reference = null, string? Notes = null);
public sealed record CancelFeeInvoiceRequest(string? Reason);
