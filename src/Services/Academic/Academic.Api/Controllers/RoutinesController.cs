using Coaching.Academic.Application.Features;
using Coaching.BuildingBlocks.Security;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Academic.Api.Controllers;

[ApiController]
[Route("api/academic/routines")]
public sealed class RoutinesController(ISender sender) : ControllerBase
{
    [HttpGet]
    [RequirePermission("academics", "view")]
    [Authorize]
    public async Task<IActionResult> List([FromQuery] Guid batchId, CancellationToken ct)
    {
        try
        {
            return Ok(await sender.Send(new ListBatchRoutineQuery(batchId), ct));
        }
        catch (AcademicInputException exception)
        {
            return AcademicValidationProblem(exception);
        }
        catch (AcademicNotFoundException exception)
        {
            return AcademicNotFoundProblem(exception);
        }
    }

    [HttpPost]
    [RequirePermission("academics", "create")]
    [Authorize]
    public async Task<IActionResult> Create(RoutineRequest request, CancellationToken ct)
    {
        try
        {
            var routine = await sender.Send(new CreateBatchRoutineCommand(
                request.BatchId,
                request.SubjectId,
                request.DayOfWeek,
                request.StartTime,
                request.EndTime,
                request.RoomCode,
                request.TeacherName), ct);
            return Created($"/api/academic/routines/{routine.Id}", routine);
        }
        catch (AcademicInputException exception)
        {
            return AcademicValidationProblem(exception);
        }
        catch (AcademicConflictException exception)
        {
            return AcademicConflictProblem(exception);
        }
        catch (AcademicNotFoundException exception)
        {
            return AcademicNotFoundProblem(exception);
        }
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("academics", "edit")]
    [Authorize]
    public async Task<IActionResult> Update(Guid id, RoutineRequest request, CancellationToken ct)
    {
        try
        {
            return Ok(await sender.Send(new UpdateBatchRoutineCommand(
                id,
                request.BatchId,
                request.SubjectId,
                request.DayOfWeek,
                request.StartTime,
                request.EndTime,
                request.RoomCode,
                request.TeacherName), ct));
        }
        catch (AcademicInputException exception)
        {
            return AcademicValidationProblem(exception);
        }
        catch (AcademicConflictException exception)
        {
            return AcademicConflictProblem(exception);
        }
        catch (AcademicNotFoundException exception)
        {
            return AcademicNotFoundProblem(exception);
        }
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("academics", "status")]
    [Authorize]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        try
        {
            await sender.Send(new DeleteBatchRoutineCommand(id), ct);
            return NoContent();
        }
        catch (AcademicInputException exception)
        {
            return AcademicValidationProblem(exception);
        }
        catch (AcademicNotFoundException exception)
        {
            return AcademicNotFoundProblem(exception);
        }
    }

    private IActionResult AcademicValidationProblem(AcademicInputException exception) =>
        ValidationProblem(new ValidationProblemDetails(
            new Dictionary<string, string[]> { [exception.Field] = [exception.Message] }));

    private IActionResult AcademicConflictProblem(AcademicConflictException exception) =>
        Conflict(new ProblemDetails
        {
            Title = "Routine time conflicts with an existing lesson",
            Detail = exception.Message,
            Status = StatusCodes.Status409Conflict,
            Extensions = { ["field"] = exception.Field },
        });

    private IActionResult AcademicNotFoundProblem(AcademicNotFoundException exception) =>
        NotFound(new ProblemDetails
        {
            Title = "Academic record was not found",
            Detail = exception.Message,
            Status = StatusCodes.Status404NotFound,
        });
}

public sealed record RoutineRequest(
    Guid BatchId,
    Guid SubjectId,
    int DayOfWeek,
    TimeOnly StartTime,
    TimeOnly EndTime,
    string? RoomCode,
    string? TeacherName = null);
