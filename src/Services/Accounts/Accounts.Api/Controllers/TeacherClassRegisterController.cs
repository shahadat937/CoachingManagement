using System.Globalization;
using Coaching.Accounts.Application;
using Coaching.Accounts.Application.Features;
using Coaching.BuildingBlocks.Security;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Accounts.Api.Controllers;

[ApiController]
[Route("api/staff/class-register")]
[Authorize]
public sealed class TeacherClassRegisterController(ISender sender) : ControllerBase
{
    [HttpGet("options")]
    [RequirePermission("teacher-attendance", "view")]
    public Task<IActionResult> Options(CancellationToken ct) => Execute(async () => Ok(await sender.Send(new GetTeacherRegisterOptionsQuery(Actor()), ct)));
    [HttpGet("teachers")]
    [RequirePermission("teacher-attendance", "view")]
    public Task<IActionResult> Teachers([FromQuery] string? search, CancellationToken ct) =>
        Execute(async () => Ok(await sender.Send(new SearchTeacherRegisterTeachersQuery(search, Actor()), ct)));
    [HttpGet("teachers/{id:guid}/assignments")]
    [RequirePermission("teacher-attendance", "view")]
    public Task<IActionResult> Assignments(Guid id, CancellationToken ct) =>
        Execute(async () => Ok(await sender.Send(new GetTeacherRegisterAssignmentsQuery(id, Actor()), ct)));
    [HttpGet]
    [RequirePermission("teacher-attendance", "view")]
    public Task<IActionResult> List([FromQuery] string? month, [FromQuery] Guid? teacherId, [FromQuery] Guid? batchId,
        [FromQuery] string? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default) =>
        Execute(async () => Ok(await sender.Send(new ListTeacherClassesQuery(month, teacherId, batchId, status, page, pageSize, Actor()), ct)));
    [HttpGet("{id:guid}")]
    [RequirePermission("teacher-attendance", "view")]
    public Task<IActionResult> Get(Guid id, CancellationToken ct) =>
        Execute(async () => Ok(await sender.Send(new GetTeacherClassQuery(id, Actor()), ct)));
    [HttpPost]
    [RequirePermission("teacher-attendance", "create")]
    public Task<IActionResult> Create(CreateTeacherClassRequest request, CancellationToken ct) => Execute(async () =>
    {
        var row = await sender.Send(new CreateTeacherClassCommand(request.RequestId, request.TeacherId,
            request.ClassLevel, request.BatchId, request.SubjectId, request.ClassDate, RequiredTime(request.StartsAt, "startsAt"),
            RequiredTime(request.EndsAt, "endsAt"), request.Notes, Actor()), ct);
        return Created($"/api/staff/class-register/{row.Id}", row);
    });
    [HttpPut("{id:guid}/attendance")]
    [RequirePermission("teacher-attendance", "edit")]
    public Task<IActionResult> Mark(Guid id, MarkTeacherClassRequest request, CancellationToken ct) => Execute(async () =>
        Ok(await sender.Send(new MarkTeacherClassCommand(id, request.Revision, request.Status,
            string.IsNullOrWhiteSpace(request.ArrivalTime) ? null : RequiredTime(request.ArrivalTime, "arrivalTime"), request.Notes, Actor()), ct)));
    [HttpPost("{id:guid}/confirm")]
    [RequirePermission("teacher-attendance", "status")]
    public Task<IActionResult> Confirm(Guid id, TeacherClassRevisionRequest request, CancellationToken ct) =>
        Execute(async () => Ok(await sender.Send(new ConfirmTeacherClassCommand(id, request.Revision, Actor()), ct)));
    [HttpPost("{id:guid}/reopen")]
    [RequirePermission("teacher-attendance", "status")]
    public Task<IActionResult> Reopen(Guid id, ReopenTeacherClassRequest request, CancellationToken ct) =>
        Execute(async () => Ok(await sender.Send(new ReopenTeacherClassCommand(id, request.Revision, request.Reason, Actor()), ct)));

    private TeacherClassActor Actor()
    {
        if (!Guid.TryParse(User.FindFirst("sub")?.Value, out var id) || id == Guid.Empty) throw new UnauthorizedAccessException();
        var name = User.FindFirst("name")?.Value ?? User.Identity?.Name ?? "Staff user";
        if (string.IsNullOrWhiteSpace(name) || name.Length > 256) throw new UnauthorizedAccessException();
        // Teacher account types retain their coordinator scope even under a custom role name.
        var baseRole = User.FindFirst("base_role")?.Value ?? User.FindFirst(JwtClaimTypes.Role)?.Value;
        return new(id, name, baseRole is AppRoles.Admin or AppRoles.Accountant or AppRoles.Staff or AppRoles.Guardian);
    }
    private static TimeOnly RequiredTime(string? value, string field) =>
        TimeOnly.TryParseExact(value, ["HH:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? time : throw new FinanceInputException(field, "Use a valid local time in HH:mm format.");
    private async Task<IActionResult> Execute(Func<Task<IActionResult>> action)
    {
        try { return await action(); }
        catch (UnauthorizedAccessException) { return Unauthorized(); }
        catch (TeacherClassForbiddenException) { return Forbid(); }
        catch (FinanceInputException exception) { return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { [exception.Field] = [exception.Message] })); }
        catch (FinanceNotFoundException exception) { return Problem(exception.Message, statusCode: 404, title: "Teacher class was not found"); }
        catch (FinanceConflictException exception) { return Problem(exception.Message, statusCode: 409, title: "Teacher class cannot be changed"); }
        catch (FinanceDependencyException exception) { return Problem(exception.Message, statusCode: 503, title: "Academic setup is unavailable"); }
    }
}

public sealed record CreateTeacherClassRequest(Guid RequestId, Guid TeacherId, int ClassLevel, Guid BatchId,
    Guid SubjectId, DateOnly ClassDate, string? StartsAt, string? EndsAt, string? Notes);
public sealed record MarkTeacherClassRequest(int Revision, string? Status, string? ArrivalTime, string? Notes);
public sealed record TeacherClassRevisionRequest(int Revision);
public sealed record ReopenTeacherClassRequest(int Revision, string? Reason);
