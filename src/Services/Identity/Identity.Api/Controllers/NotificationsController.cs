using Coaching.Identity.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Identity.Api.Controllers;

public sealed record NotificationReadRequest(bool IsRead);
public sealed record NotificationReadAllRequest(string? Through);

[ApiController]
[Authorize]
[Route("api/notifications")]
public sealed class NotificationsController(INotificationStore store) : ControllerBase
{
    [HttpGet]
    public Task<IActionResult> List([FromQuery] int page = 1, [FromQuery] int pageSize = 10,
        [FromQuery] bool unreadOnly = false, CancellationToken ct = default) => Execute(async () =>
            Ok(await store.ListAsync(NotificationAudience.From(User), page, pageSize, unreadOnly, ct)));

    [HttpGet("unread-count")]
    public Task<IActionResult> UnreadCount(CancellationToken ct) => Execute(async () =>
        Ok(new { unreadCount = await store.UnreadCountAsync(NotificationAudience.From(User), ct) }));

    [HttpPatch("{id:guid}/read")]
    public Task<IActionResult> SetRead(Guid id, NotificationReadRequest request, CancellationToken ct) => Execute(async () =>
        await store.SetReadAsync(NotificationAudience.From(User), id, request.IsRead, ct) ? NoContent() : NotFound());

    [HttpPost("read-all")]
    public Task<IActionResult> ReadAll(NotificationReadAllRequest request, CancellationToken ct) => Execute(async () =>
    {
        await store.MarkAllReadAsync(NotificationAudience.From(User), NotificationInput.Snapshot(request.Through), ct);
        return NoContent();
    });

    private async Task<IActionResult> Execute(Func<Task<IActionResult>> action)
    {
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        try { return await action(); }
        catch (UnauthorizedAccessException) { return Unauthorized(); }
        catch (ArgumentException exception)
        {
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { ["notifications"] = [exception.Message] }));
        }
    }
}
