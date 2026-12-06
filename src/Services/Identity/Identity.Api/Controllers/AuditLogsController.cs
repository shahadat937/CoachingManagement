using Coaching.BuildingBlocks.Security;
using Coaching.Identity.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Identity.Api.Controllers;

[ApiController]
[Authorize]
[RequirePermission("audit-log", "view")]
[Route("api/audit-logs")]
public sealed class AuditLogsController(IAuditLogStore store) : ControllerBase
{
    [HttpGet]
    public Task<IActionResult> List([FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] DateOnly? from = null, [FromQuery] DateOnly? to = null,
        [FromQuery] string? module = null, [FromQuery] string? action = null,
        [FromQuery] string? search = null, [FromQuery] Guid? actorId = null, CancellationToken ct = default) => Execute(async () =>
            Ok(await store.ListAsync(new(page, pageSize, from, to, module, action, search, actorId), ct)));

    [HttpGet("{id:guid}")]
    public Task<IActionResult> Detail(Guid id, CancellationToken ct) => Execute(async () =>
        await store.FindAsync(id, ct) is { } row ? Ok(row) : NotFound());

    private async Task<IActionResult> Execute(Func<Task<IActionResult>> action)
    {
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        try { return await action(); }
        catch (ArgumentException exception)
        {
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { ["auditLog"] = [exception.Message] }));
        }
    }
}
