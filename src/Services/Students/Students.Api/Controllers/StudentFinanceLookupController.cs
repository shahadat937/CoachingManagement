using Coaching.BuildingBlocks.Security;
using Coaching.Students.Application.Features;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Students.Api.Controllers;

[ApiController]
[Route("api/students/finance-lookup")]
[RequireAnyPermission("fee-collections.view", "user-accounts.view")]
public sealed class StudentFinanceLookupController(ISender sender) : ControllerBase
{
    [HttpGet]
    public Task<IActionResult> Search([FromQuery] string? search, CancellationToken ct) =>
        Execute(async () => Ok(await sender.Send(new SearchStudentFinanceLookupQuery(search), ct)));

    [HttpGet("{id:guid}")]
    public Task<IActionResult> Get(Guid id, CancellationToken ct) => Execute(async () =>
    {
        var student = await sender.Send(new GetStudentFinanceLookupQuery(id), ct);
        return student is null ? NotFound() : Ok(student);
    });

    private async Task<IActionResult> Execute(Func<Task<IActionResult>> action)
    {
        try { return await action(); }
        catch (StudentInputException exception)
        {
            return ValidationProblem(new ValidationProblemDetails(
                new Dictionary<string, string[]> { [exception.Field] = [exception.Message] }));
        }
    }
}
