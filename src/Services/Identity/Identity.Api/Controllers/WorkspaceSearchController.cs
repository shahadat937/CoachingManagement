using Coaching.Identity.Application.Features;
using Coaching.BuildingBlocks.Security;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Identity.Api.Controllers;

[ApiController]
[Authorize]
public sealed class WorkspaceSearchController(ISender sender) : ControllerBase
{
    [HttpGet("/api/users/search")]
    [RequirePermission("user-accounts", "view")]
    public Task<IActionResult> Users([FromQuery] string? q, [FromQuery] int limit = 5, CancellationToken ct = default) => Execute(async () =>
        Ok(await sender.Send(new SearchUsersDirectoryQuery(q, limit), ct)));

    [HttpGet("/api/users/{id:guid}")]
    [RequirePermission("user-accounts", "view")]
    public Task<IActionResult> UserById(Guid id, CancellationToken ct) => Execute(async () =>
    {
        var user = await sender.Send(new GetDirectoryUserQuery(id), ct);
        return user is null ? NotFound() : Ok(user);
    });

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

