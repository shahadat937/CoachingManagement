using Coaching.Accounts.Application.Features;
using Coaching.BuildingBlocks.Security;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Accounts.Api.Controllers;

[ApiController]
[Authorize]
public sealed class WorkspaceSearchController(ISender sender) : ControllerBase
{
    [HttpGet("/api/staff/search")]
    [RequireAnyPermission("employees.view", "payroll.view")]
    public Task<IActionResult> Employees([FromQuery] string? q, [FromQuery] int limit = 5, CancellationToken ct = default) => Execute(async () =>
        Ok(await sender.Send(new SearchEmployeesDirectoryQuery(q, limit), ct)));

    [HttpGet("/api/fee-invoices/search")]
    [RequirePermission("fee-collections", "view")]
    public Task<IActionResult> Invoices([FromQuery] string? q, [FromQuery] int limit = 5, CancellationToken ct = default) => Execute(async () =>
        Ok(await sender.Send(new SearchInvoicesDirectoryQuery(q, limit), ct)));

    private async Task<IActionResult> Execute(Func<Task<IActionResult>> action)
    {
        Response.Headers.CacheControl = "private, no-store";
        try { return await action(); }
        catch (ArgumentException exception)
        {
            return ValidationProblem(new ValidationProblemDetails(
                new Dictionary<string, string[]> { ["search"] = [exception.Message] }));
        }
    }
}

