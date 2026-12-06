using Coaching.Accounts.Application.Features;
using Coaching.BuildingBlocks.Security;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Accounts.Api.Controllers;

[ApiController]
[Route("api/fee-invoices/me")]
[Authorize(Policy = AuthorizationPolicies.StudentSelfService)]
public sealed class StudentPortalFinanceController(ISender sender) : ControllerBase
{
    [HttpGet]
    public Task<IActionResult> List([FromQuery] string? status, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10, CancellationToken ct = default) => Execute(async studentId =>
            Ok(await sender.Send(new ListOwnFeeInvoicesQuery(studentId, status, page, pageSize), ct)));

    [HttpGet("{invoiceId:guid}")]
    public Task<IActionResult> Detail(Guid invoiceId, CancellationToken ct) => Execute(async studentId =>
        Ok(await sender.Send(new GetOwnFeeInvoiceQuery(studentId, invoiceId), ct)));

    private async Task<IActionResult> Execute(Func<Guid, Task<IActionResult>> action)
    {
        if (!Guid.TryParse(User.FindFirst(JwtClaimTypes.StudentId)?.Value, out var studentId) || studentId == Guid.Empty)
            return Unauthorized();
        try { return await action(studentId); }
        catch (FinanceInputException exception)
        { return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { [exception.Field] = [exception.Message] })); }
        catch (FinanceNotFoundException exception) { return Problem(exception.Message, statusCode: 404, title: "Invoice was not found"); }
    }
}
