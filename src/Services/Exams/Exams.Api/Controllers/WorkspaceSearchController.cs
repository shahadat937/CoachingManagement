using Coaching.Exams.Application.Features;
using Coaching.BuildingBlocks.Security;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Exams.Api.Controllers;

[ApiController]
[Authorize]
public sealed class WorkspaceSearchController(ISender sender) : ControllerBase
{
    [HttpGet("/api/exams/search")]
    [RequirePermission("exams", "view")]
    public Task<IActionResult> Exams([FromQuery] string? q, [FromQuery] int limit = 5, CancellationToken ct = default) => Execute(async () =>
        Ok(await sender.Send(new SearchExamsDirectoryQuery(q, limit), ct)));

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

