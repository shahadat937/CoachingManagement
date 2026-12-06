using Coaching.BuildingBlocks.Security;
using Coaching.Identity.Application.Features;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Identity.Api.Controllers;

public sealed record CreateAppUserRequest(string? Email, string? FullName, string? Role, string? Password, Guid? StudentId = null, Guid? StaffId = null);
public sealed record UpdateAppUserRequest(int Revision, string? FullName, string? Role, Guid? StudentId, Guid? StaffId);
public sealed record UserRevisionRequest(int Revision);
public sealed record ResetUserPasswordRequest(int Revision, string? NewPassword);

[ApiController]
[Route("api/users")]
[Authorize]
public sealed class AppUsersController(ISender sender) : ControllerBase
{
    [HttpGet]
    [RequirePermission("user-accounts", "view")]
    public Task<IActionResult> List([FromQuery] string? search, [FromQuery] string? role, [FromQuery] bool? isActive, CancellationToken ct) =>
        Execute(async () => Ok(await sender.Send(new ListAppUsersQuery(search, role, isActive), ct)));

    [HttpGet("profiles")]
    [RequireAnyPermission("user-accounts.view", "user-accounts.create", "user-accounts.edit")]
    public Task<IActionResult> Profiles([FromQuery] string? role, [FromQuery] string? search, CancellationToken ct) =>
        Execute(async () => Ok(await sender.Send(new SearchAccountProfilesQuery(role, search), ct)));

    [HttpPost]
    [RequirePermission("user-accounts", "create")]
    public Task<IActionResult> Create(CreateAppUserRequest request, CancellationToken ct) => Execute(async () =>
    {
        var user = await sender.Send(new CreateAppUserCommand(request.Email, request.FullName, request.Role,
            request.Password, request.StudentId, request.StaffId, ActorId()), ct);
        return Created($"/api/users/{user.Id}", user);
    });

    [HttpPut("{id:guid}")]
    [RequirePermission("user-accounts", "edit")]
    public Task<IActionResult> Update(Guid id, UpdateAppUserRequest request, CancellationToken ct) => Execute(async () =>
        Ok(await sender.Send(new UpdateAppUserCommand(id, request.Revision, request.FullName, request.Role,
            request.StudentId, request.StaffId, ActorId()), ct)));

    [HttpPost("{id:guid}/activate")]
    [RequirePermission("user-accounts", "status")]
    public Task<IActionResult> Activate(Guid id, UserRevisionRequest request, CancellationToken ct) => Execute(async () =>
        Ok(await sender.Send(new SetAppUserActiveCommand(id, request.Revision, true, ActorId()), ct)));

    [HttpPost("{id:guid}/deactivate")]
    [RequirePermission("user-accounts", "status")]
    public Task<IActionResult> Deactivate(Guid id, UserRevisionRequest request, CancellationToken ct) => Execute(async () =>
        Ok(await sender.Send(new SetAppUserActiveCommand(id, request.Revision, false, ActorId()), ct)));

    [HttpPost("{id:guid}/reset-password")]
    [RequirePermission("user-accounts", "edit")]
    public Task<IActionResult> Reset(Guid id, ResetUserPasswordRequest request, CancellationToken ct) => Execute(async () =>
        Ok(await sender.Send(new ResetAppUserPasswordCommand(id, request.Revision, request.NewPassword, ActorId()), ct)));

    private Guid ActorId() => Guid.TryParse(User.FindFirst("sub")?.Value, out var id) && id != Guid.Empty
        ? id : throw new UnauthorizedAccessException();

    private async Task<IActionResult> Execute(Func<Task<IActionResult>> action)
    {
        try { return await action(); }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (UserInputException exception)
        { return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { ["user"] = [exception.Message] })); }
        catch (DuplicateEmailException) { return Problem("This email already belongs to an account.", statusCode: 409, title: "User account already exists"); }
        catch (UserConflictException exception) { return Problem(exception.Message, statusCode: 409, title: "User account changed"); }
        catch (UserNotFoundException exception) { return Problem(exception.Message, statusCode: 404, title: "User account was not found"); }
        catch (UserDependencyException exception) { return Problem(exception.Message, statusCode: 503, title: "Profile lookup is unavailable"); }
    }
}
