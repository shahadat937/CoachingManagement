using Coaching.Academic.Application.Features;
using Coaching.BuildingBlocks.Security;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Academic.Api.Controllers;

/// <summary>Minimal academic identities for managing staff teaching assignments.</summary>
[ApiController]
[Route("api/academic/teaching-options")]
[Authorize(Policy = AuthorizationPolicies.FinanceManagement)]
public sealed class TeachingOptionsController(ISender sender) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<AcademicTeachingOptionsResponse>> Get(CancellationToken ct)
    {
        // These handlers share a scoped EF context, so read them sequentially.
        var classes = await sender.Send(new ListAcademicClassesQuery(), ct);
        var batches = await sender.Send(new ListBatchesQuery(), ct);
        return Ok(new AcademicTeachingOptionsResponse(
            classes.Select(item => new TeachingClassIdentity(item.ClassLevel, item.Name)).ToArray(),
            batches.Select(item => new TeachingBatchIdentity(item.Id, item.ClassLevel, item.Name)).ToArray()));
    }
}

public sealed record TeachingClassIdentity(int ClassLevel, string Name);
public sealed record TeachingBatchIdentity(Guid Id, int ClassLevel, string Name);
public sealed record AcademicTeachingOptionsResponse(
    IReadOnlyList<TeachingClassIdentity> Classes, IReadOnlyList<TeachingBatchIdentity> Batches);
