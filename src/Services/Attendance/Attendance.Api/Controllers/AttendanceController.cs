using Coaching.BuildingBlocks.Security;
using Coaching.Attendance.Application.Features;
using Coaching.Attendance.Domain;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Attendance.Api.Controllers;

public record MarkRequest(AttendanceStatus Status);
public record SaveRegisterRequest(IReadOnlyList<AttendanceMark>? Marks);

[ApiController]
[Route("api/attendance")]
[Authorize]
public class AttendanceController(ISender sender) : ControllerBase
{
    [HttpPost("sessions")]
    [RequirePermission("student-attendance", "create")]
    public async Task<IActionResult> CreateSession(CreateSessionCommand cmd, CancellationToken ct)
    {
        try
        {
            return Created(string.Empty, new { id = await sender.Send(cmd, ct) });
        }
        catch (AttendanceInputException exception)
        {
            return AttendanceValidationProblem(exception);
        }
    }

    [HttpPost("sessions/batch")]
    [RequirePermission("student-attendance", "create")]
    public async Task<IActionResult> CreateBatchSession(CreateBatchAttendanceSessionCommand cmd, CancellationToken ct)
    {
        try
        {
            return Created(string.Empty, new { id = await sender.Send(cmd, ct) });
        }
        catch (AttendanceInputException exception)
        {
            return AttendanceValidationProblem(exception);
        }
    }

    [HttpGet("sessions")]
    [RequirePermission("student-attendance", "view")]
    public async Task<IActionResult> Sessions(
        [FromQuery] int? classLevel,
        [FromQuery] Guid? batchId,
        [FromQuery] DateTimeOffset? startsFrom,
        [FromQuery] DateTimeOffset? startsTo,
        CancellationToken ct)
    {
        try
        {
            return Ok(await sender.Send(new ListAttendanceSessionsQuery(classLevel, startsFrom, startsTo, batchId), ct));
        }
        catch (AttendanceInputException exception)
        {
            return AttendanceValidationProblem(exception);
        }
    }

    [HttpGet("sessions/{sessionId:guid}/records")]
    [RequirePermission("student-attendance", "view")]
    public async Task<IActionResult> Records(Guid sessionId, CancellationToken ct)
    {
        try
        {
            return Ok(await sender.Send(new GetSessionAttendanceQuery(sessionId), ct));
        }
        catch (AttendanceInputException exception)
        {
            return AttendanceValidationProblem(exception);
        }
        catch (AttendanceNotFoundException exception)
        {
            return AttendanceNotFoundProblem(exception);
        }
    }

    [HttpGet("sessions/{sessionId:guid}/register")]
    [RequirePermission("student-attendance", "view")]
    public async Task<IActionResult> Register(Guid sessionId, CancellationToken ct)
    {
        try
        {
            return Ok(await sender.Send(new GetSessionRegisterQuery(sessionId), ct));
        }
        catch (AttendanceInputException exception)
        {
            return AttendanceValidationProblem(exception);
        }
        catch (AttendanceNotFoundException exception)
        {
            return AttendanceNotFoundProblem(exception);
        }
    }

    [HttpGet("students")]
    [RequirePermission("student-attendance", "view")]
    public async Task<IActionResult> Students(
        [FromQuery] string? search,
        [FromQuery] int? classLevel,
        [FromQuery] Guid? batchId,
        [FromQuery] int? limit,
        CancellationToken ct)
    {
        try
        {
            return Ok(await sender.Send(new SearchAttendanceStudentsQuery(search, classLevel, batchId, limit), ct));
        }
        catch (AttendanceInputException exception)
        {
            return AttendanceValidationProblem(exception);
        }
    }

    [HttpGet("students/{studentId:guid}/monthly-history")]
    [RequirePermission("student-attendance", "view")]
    public async Task<IActionResult> MonthlyHistory(
        Guid studentId,
        [FromQuery] string? month,
        CancellationToken ct)
    {
        try
        {
            return Ok(await sender.Send(new GetStudentMonthlyAttendanceQuery(studentId, month), ct));
        }
        catch (AttendanceInputException exception)
        {
            return AttendanceValidationProblem(exception);
        }
        catch (AttendanceNotFoundException exception)
        {
            return AttendanceNotFoundProblem(exception);
        }
    }

    [HttpPut("sessions/{sessionId:guid}/students/{studentId:guid}")]
    [RequirePermission("student-attendance", "edit")]
    public async Task<IActionResult> Mark(Guid sessionId, Guid studentId, MarkRequest body, CancellationToken ct)
    {
        try
        {
            await sender.Send(new MarkAttendanceCommand(sessionId, studentId, body.Status), ct);
            return NoContent();
        }
        catch (AttendanceInputException exception)
        {
            return AttendanceValidationProblem(exception);
        }
        catch (AttendanceNotFoundException exception)
        {
            return AttendanceNotFoundProblem(exception);
        }
    }

    [HttpPut("sessions/{sessionId:guid}/register")]
    [RequirePermission("student-attendance", "edit")]
    public async Task<IActionResult> SaveRegister(Guid sessionId, SaveRegisterRequest body, CancellationToken ct)
    {
        try
        {
            await sender.Send(new SaveAttendanceRegisterCommand(sessionId, body.Marks), ct);
            return NoContent();
        }
        catch (AttendanceInputException exception)
        {
            return AttendanceValidationProblem(exception);
        }
        catch (AttendanceNotFoundException exception)
        {
            return AttendanceNotFoundProblem(exception);
        }
    }

    private IActionResult AttendanceValidationProblem(AttendanceInputException exception) =>
        ValidationProblem(new ValidationProblemDetails(
            new Dictionary<string, string[]> { [exception.Field] = [exception.Message] }));

    private IActionResult AttendanceNotFoundProblem(AttendanceNotFoundException exception) =>
        NotFound(new ProblemDetails
        {
            Title = "Attendance record was not found",
            Detail = exception.Message,
            Status = StatusCodes.Status404NotFound,
        });
}
