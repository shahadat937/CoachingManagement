using Coaching.Academic.Application.Features;
using Coaching.BuildingBlocks.Security;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Academic.Api.Controllers;

[ApiController]
[Route("api/academic/teacher-class-options")]
[Authorize(Policy = AuthorizationPolicies.TeacherClassManagement)]
public sealed class TeacherClassOptionsController(ISender sender) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<TeacherClassOptionsResponse>> Get(CancellationToken ct)
    {
        // Handlers share the scoped Academic context; avoid concurrent EF reads.
        var classes = await sender.Send(new ListAcademicClassesQuery(), ct);
        var batches = await sender.Send(new ListBatchesQuery(), ct);
        var subjects = await sender.Send(new ListSubjectsQuery(), ct);
        return Ok(new TeacherClassOptionsResponse(
            classes.Select(item => new TeachingClassIdentity(item.ClassLevel, item.Name)).ToArray(),
            batches.Select(item => new RegisterBatchIdentity(item.Id, item.ClassLevel, item.Name, item.CoordinatorUserId)).ToArray(),
            subjects.Select(item => new RegisterSubjectIdentity(item.Id, item.ClassLevel, item.Name)).ToArray()));
    }
}

public sealed record RegisterBatchIdentity(Guid Id, int ClassLevel, string Name, Guid? CoordinatorUserId);
public sealed record RegisterSubjectIdentity(Guid Id, int ClassLevel, string Name);
public sealed record TeacherClassOptionsResponse(IReadOnlyList<TeachingClassIdentity> Classes,
    IReadOnlyList<RegisterBatchIdentity> Batches, IReadOnlyList<RegisterSubjectIdentity> Subjects);
