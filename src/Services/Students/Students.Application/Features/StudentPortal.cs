using MediatR;

namespace Coaching.Students.Application.Features;

public sealed record OwnStudentProfile(Guid StudentId, string StudentNo, string FullName, int ClassLevel,
    Guid? BatchId, string? BatchName, string GuardianPhone, bool IsActive, bool HasPhoto);

public sealed record GetOwnStudentProfileQuery(Guid StudentId) : IRequest<OwnStudentProfile?>;

public sealed class GetOwnStudentProfileHandler(ISender sender)
    : IRequestHandler<GetOwnStudentProfileQuery, OwnStudentProfile?>
{
    public async Task<OwnStudentProfile?> Handle(GetOwnStudentProfileQuery query, CancellationToken ct)
    {
        if (query.StudentId == Guid.Empty) throw new StudentInputException("studentId", "A linked student account is required.");
        var student = await sender.Send(new GetStudentQuery(query.StudentId), ct);
        return student is null || student.Id != query.StudentId ? null : new(student.Id, student.StudentNo, student.FullName, student.ClassLevel,
            student.BatchId, student.BatchName, student.GuardianPhone, student.IsActive, student.HasPhoto);
    }
}
