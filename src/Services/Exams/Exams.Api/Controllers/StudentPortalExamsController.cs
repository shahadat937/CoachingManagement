using Coaching.BuildingBlocks.Security;
using Coaching.Exams.Application.Features;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Exams.Api.Controllers;

[ApiController]
[Route("api/exams/me")]
[Authorize(Policy = AuthorizationPolicies.StudentSelfService)]
public sealed class StudentPortalExamsController(ISender sender) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Results([FromQuery] int? year, [FromQuery] int page = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default)
    {
        if (!Guid.TryParse(User.FindFirst(JwtClaimTypes.StudentId)?.Value, out var studentId) || studentId == Guid.Empty)
            return Unauthorized();
        try { return Ok(await sender.Send(new GetOwnExamResultsQuery(studentId, year, page, pageSize), ct)); }
        catch (ExamInputException exception)
        { return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { [exception.Field] = [exception.Message] })); }
    }
}
