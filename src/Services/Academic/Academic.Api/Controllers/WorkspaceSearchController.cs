using Coaching.Academic.Application.Features;
using Coaching.BuildingBlocks.Security;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Academic.Api.Controllers;

[ApiController]
[Authorize]
public sealed class WorkspaceSearchController(ISender sender) : ControllerBase
{
    [HttpGet("/api/academic/search")]
    [RequirePermission("academics", "view")]
    public Task<IActionResult> Academics([FromQuery] string? q, [FromQuery] int limit = 5, CancellationToken ct = default) => Execute(async () =>
        Ok(await sender.Send(new SearchAcademicDirectoryQuery(q, limit), ct)));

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

