using Coaching.BuildingBlocks.Security;
using Coaching.Identity.Application.Features;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Identity.Api.Controllers;

public sealed record CreateAccessRoleRequest(string? Name, string? BaseRole, IReadOnlyList<string>? Permissions);
public sealed record UpdateAccessRoleRequest(int Revision, IReadOnlyList<string>? Permissions, bool IsActive);

[ApiController]
[Route("api/access")]
[Authorize]
public sealed class AccessControlController(ISender sender) : ControllerBase
{
    [HttpGet("me")]
    public IActionResult Me() => Ok(new
    {
        role = User.FindFirst(JwtClaimTypes.Role)?.Value,
        baseRole = User.BaseRole(),
        permissions = User.FindAll(JwtClaimTypes.Permission).Select(claim => claim.Value).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
    });

    [HttpGet("roles")]
    [RequirePermission("access-control", "view")]
    public Task<IActionResult> Roles(CancellationToken ct) => Execute(async () => Ok(await sender.Send(new GetAccessRolesQuery(), ct)));

    [HttpGet("role-options")]
    [RequireAnyPermission("user-accounts.view", "user-accounts.create", "user-accounts.edit")]
    public Task<IActionResult> Options(CancellationToken ct) => Execute(async () => Ok(await sender.Send(new GetAccessRoleOptionsQuery(), ct)));

    [HttpGet("coordinators")]
    [RequireAnyPermission("academics.view", "academics.create", "academics.edit")]
    public Task<IActionResult> Coordinators(CancellationToken ct) => Execute(async () => Ok(await sender.Send(new GetAccessCoordinatorsQuery(), ct)));

    [HttpPost("roles")]
    [RequirePermission("access-control", "create")]
    public Task<IActionResult> Create(CreateAccessRoleRequest request, CancellationToken ct) => Execute(async () =>
    {
        var role = await sender.Send(new CreateAccessRoleCommand(request.Name, request.BaseRole, request.Permissions, ActorId()), ct);
        return Created("/api/access/roles/" + Uri.EscapeDataString(role.Name), role);
    });

    [HttpPut("roles/{name}")]
    [RequireAnyPermission("access-control.edit", "access-control.status")]
    public Task<IActionResult> Update(string name, UpdateAccessRoleRequest request, CancellationToken ct) => Execute(async () =>
        Ok(await sender.Send(new UpdateAccessRoleCommand(name, request.Revision, request.Permissions, request.IsActive, ActorId()), ct)));

    private Guid ActorId() => Guid.TryParse(User.FindFirst("sub")?.Value, out var id) && id != Guid.Empty
        ? id : throw new UnauthorizedAccessException();

    private async Task<IActionResult> Execute(Func<Task<IActionResult>> action)
    {
        try { return await action(); }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (UserInputException exception)
        { return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { ["role"] = [exception.Message] })); }
        catch (UserConflictException exception) { return Problem(exception.Message, statusCode: 409, title: "Role access changed"); }
        catch (UserNotFoundException exception) { return Problem(exception.Message, statusCode: 404, title: "Role was not found"); }
    }
}
