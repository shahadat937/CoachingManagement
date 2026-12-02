using Coaching.Accounts.Domain;

namespace Coaching.Accounts.Application;

public interface ITeacherAcademicDirectory
{
    Task<TeachingOptions> GetOptionsAsync(CancellationToken ct);
}

public sealed record TeachingClassOption(int ClassLevel, string Name);
public sealed record TeachingBatchOption(Guid Id, int ClassLevel, string Name);
public sealed record TeachingOptions(IReadOnlyList<TeachingClassOption> Classes, IReadOnlyList<TeachingBatchOption> Batches);

public interface ITeacherAssignmentStore
{
    Task<bool> HasAssignmentsAsync(Guid staffId, CancellationToken ct = default);
    Task<TeacherAssignmentData?> ReadAsync(Guid staffId, CancellationToken ct = default);
    Task ReplaceAsync(Guid staffId, IReadOnlyList<TeacherClassAssignment> assignments, CancellationToken ct = default);
}

public sealed record TeacherAssignmentData(StaffMember Staff, IReadOnlyList<TeacherClassAssignment> Assignments);
