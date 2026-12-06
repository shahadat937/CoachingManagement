using Coaching.BuildingBlocks.Security;
using Coaching.Exams.Application.Features;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Exams.Api.Controllers;

[ApiController]
[Route("api/exams")]
[Authorize]
public class ExamsController(ISender sender) : ControllerBase
{
    [HttpGet]
    [RequirePermission("exams", "view")]
    public Task<IActionResult> List([FromQuery] int? classLevel, [FromQuery] Guid? batchId, CancellationToken ct) =>
        Execute(async () => Ok(await sender.Send(new ListExamsQuery(classLevel, batchId), ct)));

    [HttpPost]
    [RequirePermission("exams", "create")]
    public Task<IActionResult> Create(CreateExamRequest request, CancellationToken ct) => Execute(async () =>
    {
        var exam = await sender.Send(new CreateExamCommand(request.Title, request.ClassLevel,
            request.BatchId, request.SubjectId, request.ExamDate, request.TotalMarks, request.PassMarks), ct);
        return Created($"/api/exams/{exam.Id}/register", exam);
    });

    [HttpGet("{id:guid}/register")]
    [RequirePermission("exams", "view")]
    public Task<IActionResult> Register(Guid id, CancellationToken ct) =>
        Execute(async () => Ok(await sender.Send(new GetExamRegisterQuery(id), ct)));

    [HttpPut("{id:guid}/marks")]
    [RequirePermission("exams", "edit")]
    public Task<IActionResult> SaveMarks(Guid id, SaveExamMarksRequest request, CancellationToken ct) =>
        Execute(async () => Ok(await sender.Send(new SaveExamMarksCommand(id, request.Marks), ct)));

    [HttpPost("{id:guid}/publish")]
    [RequirePermission("exams", "status")]
    public Task<IActionResult> Publish(Guid id, CancellationToken ct) =>
        Execute(async () => Ok(await sender.Send(new PublishExamCommand(id), ct)));

    [HttpPost("{id:guid}/reopen")]
    [RequirePermission("exams", "status")]
    public Task<IActionResult> Reopen(Guid id, CancellationToken ct) =>
        Execute(async () => Ok(await sender.Send(new ReopenExamCommand(id), ct)));

    private async Task<IActionResult> Execute(Func<Task<IActionResult>> action)
    {
        try { return await action(); }
        catch (ExamInputException exception)
        {
            return ValidationProblem(new ValidationProblemDetails(
                new Dictionary<string, string[]> { [exception.Field] = [exception.Message] }));
        }
        catch (ExamNotFoundException exception) { return Problem(exception.Message, statusCode: 404, title: "Exam was not found"); }
        catch (ExamConflictException exception) { return Problem(exception.Message, statusCode: 409, title: "Exam cannot be changed"); }
        catch (ExamDependencyException exception) { return Problem(exception.Message, statusCode: 503, title: "Exam setup service is unavailable"); }
    }
}

public sealed record CreateExamRequest(string? Title, int ClassLevel, Guid BatchId, Guid SubjectId,
    DateOnly ExamDate, decimal TotalMarks, decimal PassMarks);
public sealed record SaveExamMarksRequest(IReadOnlyList<ExamMark>? Marks);
