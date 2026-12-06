using Coaching.Accounts.Application.Features;
using Coaching.BuildingBlocks.Security;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Accounts.Api.Controllers;

[ApiController]
[Route("api/staff/organogram")]
[Authorize]
public sealed class OrganogramController(ISender sender) : ControllerBase
{
    [HttpGet]
    [RequirePermission("organogram", "view")]
    public Task<IActionResult> Get(CancellationToken ct) => Execute(async () =>
        Ok(await sender.Send(new GetOrganogramQuery(CanManage()), ct)));

    [HttpPut]
    [RequireAnyPermission("organogram.create", "organogram.edit", "organogram.status")]
    [Authorize]
    public Task<IActionResult> Save(SaveOrganogramRequest request, CancellationToken ct) => Execute(async () =>
        Ok(await sender.Send(new SaveOrganogramCommand(request.RequestId, request.Revision, request.Positions, Actor()), ct)));

    private bool CanManage() => User.HasPermission("organogram", "create")
        || User.HasPermission("organogram", "edit") || User.HasPermission("organogram", "status");
    private OrgChartActor Actor()
    {
        if (!Guid.TryParse(User.FindFirst("sub")?.Value, out var id) || id == Guid.Empty) throw new UnauthorizedAccessException();
        var name = User.FindFirst("name")?.Value ?? User.Identity?.Name;
        if (string.IsNullOrWhiteSpace(name) || name.Length > 256) throw new UnauthorizedAccessException();
        return new(id, name, User.HasPermission("organogram", "create"),
            User.HasPermission("organogram", "edit"), User.HasPermission("organogram", "status"));
    }
    private async Task<IActionResult> Execute(Func<Task<IActionResult>> action)
    {
        try { return await action(); }
        catch (OrganogramAccessException) { return Forbid(); }
        catch (UnauthorizedAccessException) { return Unauthorized(); }
        catch (FinanceInputException exception)
        { return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { [exception.Field] = [exception.Message] })); }
        catch (FinanceNotFoundException exception) { return Problem(exception.Message, statusCode: 404, title: "Organization record was not found"); }
        catch (FinanceConflictException exception) { return Problem(exception.Message, statusCode: 409, title: "Organization chart changed"); }
    }
}

public sealed record SaveOrganogramRequest(Guid RequestId, int Revision, IReadOnlyList<OrgPositionInput>? Positions);
