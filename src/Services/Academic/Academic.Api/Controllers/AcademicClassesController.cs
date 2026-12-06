using Coaching.Academic.Application.Features;
using Coaching.BuildingBlocks.Security;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Academic.Api.Controllers;

[ApiController]
[Route("api/academic/classes")]
public sealed class AcademicClassesController(ISender sender) : ControllerBase
{
    [HttpGet]
    [RequireAnyPermission("academics.view", "students.view", "student-attendance.view", "exams.view")]
    [Authorize]
    public async Task<IActionResult> List(CancellationToken ct) =>
        Ok(await sender.Send(new ListAcademicClassesQuery(), ct));

    [HttpPost]
    [RequirePermission("academics", "create")]
    [Authorize]
    public async Task<IActionResult> Create(CreateAcademicClassRequest request, CancellationToken ct)
    {
        try
        {
            var academicClass = await sender.Send(new CreateAcademicClassCommand(request.ClassLevel, request.Name), ct);
            return Created("/api/academic/classes", academicClass);
        }
        catch (AcademicInputException exception)
        {
            return ValidationProblem(new ValidationProblemDetails(
                new Dictionary<string, string[]> { [exception.Field] = [exception.Message] }));
        }
        catch (AcademicConflictException exception)
        {
            return Conflict(new ProblemDetails
            {
                Title = "Academic record already exists",
                Detail = exception.Message,
                Status = StatusCodes.Status409Conflict,
                Extensions = { ["field"] = exception.Field },
            });
        }
    }
}

public sealed record CreateAcademicClassRequest(int? ClassLevel = null, string? Name = null);
