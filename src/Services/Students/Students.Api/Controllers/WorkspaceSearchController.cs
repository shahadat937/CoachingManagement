using Coaching.Students.Application.Features;
using Coaching.BuildingBlocks.Security;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Students.Api.Controllers;

[ApiController]
[Authorize]
public sealed class WorkspaceSearchController(ISender sender) : ControllerBase
{
    [HttpGet("/api/students/search")]
    [RequirePermission("students", "view")]
    public Task<IActionResult> Students([FromQuery] string? q, [FromQuery] int limit = 5, CancellationToken ct = default) => Execute(async () =>
        Ok(await sender.Send(new SearchStudentsDirectoryQuery(q, limit), ct)));

    [HttpGet("/api/students/me/search")]
    [Authorize(Policy = AuthorizationPolicies.StudentSelfService)]
    public Task<IActionResult> OwnStudent([FromQuery] string? q, [FromQuery] int limit = 5, CancellationToken ct = default) => Execute(async () =>
    {
        if (!Guid.TryParse(User.FindFirst(JwtClaimTypes.StudentId)?.Value, out var studentId) || studentId == Guid.Empty) return Unauthorized();
        return Ok(await sender.Send(new SearchStudentsDirectoryQuery(q, limit, studentId), ct));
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

