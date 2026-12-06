using Coaching.Attendance.Application.Features;
using Coaching.BuildingBlocks.Security;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Attendance.Api.Controllers;

[ApiController]
[Route("api/attendance/me")]
[Authorize(Policy = AuthorizationPolicies.StudentSelfService)]
public sealed class StudentPortalAttendanceController(ISender sender) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> MonthlyHistory([FromQuery] string? month, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirst(JwtClaimTypes.StudentId)?.Value, out var studentId) || studentId == Guid.Empty)
            return Unauthorized();
        try { return Ok(await sender.Send(new GetStudentMonthlyAttendanceQuery(studentId, month), ct)); }
        catch (AttendanceInputException exception)
        { return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { [exception.Field] = [exception.Message] })); }
        catch (AttendanceNotFoundException exception) { return Problem(exception.Message, statusCode: 404, title: "Student was not found"); }
    }
}
