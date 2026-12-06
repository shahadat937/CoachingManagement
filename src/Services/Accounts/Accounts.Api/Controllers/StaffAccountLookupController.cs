using Coaching.Accounts.Application.Features;
using Coaching.BuildingBlocks.Security;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Accounts.Api.Controllers;

[ApiController]
[Route("api/staff/account-lookup")]
[Authorize(Policy = AuthorizationPolicies.UserManagement)]
public sealed class StaffAccountLookupController(ISender sender) : ControllerBase
{
    [HttpGet]
    public Task<IActionResult> Search([FromQuery] string? search, [FromQuery] string? staffType, CancellationToken ct) =>
        Execute(async () => Ok(await sender.Send(new SearchStaffAccountsQuery(search, staffType), ct)));

    [HttpGet("{id:guid}")]
    public Task<IActionResult> Get(Guid id, CancellationToken ct) => Execute(async () =>
    {
        var staff = await sender.Send(new GetStaffAccountQuery(id), ct);
        return staff is null ? NotFound() : Ok(staff);
    });

    private async Task<IActionResult> Execute(Func<Task<IActionResult>> action)
    {
        try { return await action(); }
        catch (FinanceInputException exception)
        {
            return ValidationProblem(new ValidationProblemDetails(
                new Dictionary<string, string[]> { [exception.Field] = [exception.Message] }));
        }
    }
}
