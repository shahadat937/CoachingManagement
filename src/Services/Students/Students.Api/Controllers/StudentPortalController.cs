using Coaching.BuildingBlocks.Security;
using Coaching.Students.Application.Features;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Students.Api.Controllers;

[ApiController]
[Route("api/students/me")]
[Authorize(Policy = AuthorizationPolicies.StudentSelfService)]
public sealed class StudentPortalController(ISender sender) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Profile(CancellationToken ct)
    {
        if (!TryStudentId(out var studentId)) return Unauthorized();
        var profile = await sender.Send(new GetOwnStudentProfileQuery(studentId), ct);
        return profile is null ? NotFound() : Ok(profile);
    }

    [HttpGet("photo")]
    [Produces("image/jpeg", "image/png", "image/webp")]
    public async Task<IActionResult> Photo(CancellationToken ct)
    {
        if (!TryStudentId(out var studentId)) return Unauthorized();
        var photo = await sender.Send(new GetStudentPhotoQuery(studentId), ct);
        if (photo is null) return NotFound();
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(photo.Bytes, photo.Metadata.ContentType);
    }

    private bool TryStudentId(out Guid studentId) =>
        Guid.TryParse(User.FindFirst(JwtClaimTypes.StudentId)?.Value, out studentId) && studentId != Guid.Empty;
}
