using Coaching.Accounts.Domain;

namespace Coaching.Accounts.Application;

public sealed record TeacherClassActor(Guid UserId, string Name, bool IsManager);
public sealed record TeacherRegisterBatch(Guid Id, int ClassLevel, string Name, Guid? CoordinatorUserId);
public sealed record TeacherRegisterSubject(Guid Id, int ClassLevel, string Name);
public sealed record TeacherRegisterOptions(IReadOnlyList<TeachingClassOption> Classes,
    IReadOnlyList<TeacherRegisterBatch> Batches, IReadOnlyList<TeacherRegisterSubject> Subjects);
public interface ITeacherClassAcademicDirectory
{
    Task<TeacherRegisterOptions> GetOptionsAsync(CancellationToken ct);
}
public sealed record TeacherClassReference(Guid Id, string StaffNo, string FullName);
public sealed record TeacherClassFilter(DateOnly Month, Guid? TeacherId, Guid? BatchId, string? Status, int Page, int PageSize);
public sealed record TeacherClassRead(TeacherClassSession Session, bool IsPayrollLocked);
public sealed record TeacherClassPageData(IReadOnlyList<TeacherClassRead> Items, int TotalCount,
    int PendingCount, int PresentCount, int LateCount, int AbsentCount, int CancelledCount, int VerifiedCompletedCount, int PayrollLockedCount);

public interface ITeacherClassStore
{
    Task<bool> HasHistoryAsync(Guid teacherId, CancellationToken ct);
    Task<TeacherClassPageData> ListAsync(TeacherClassFilter filter, IReadOnlyList<Guid>? allowedBatchIds, CancellationToken ct);
    Task<IReadOnlyList<TeacherClassReference>> TeachersAsync(string? search, CancellationToken ct);
    Task<TeacherClassRead?> GetAsync(Guid id, CancellationToken ct);
    Task<TeacherClassSession?> GetForUpdateAsync(Guid id, CancellationToken ct);
    Task<TeacherClassSession?> ByRequestIdAsync(Guid requestId, CancellationToken ct);
    Task<bool> OverlapsAsync(Guid teacherId, DateOnly date, TimeOnly startsAt, TimeOnly endsAt, Guid? exceptId, CancellationToken ct);
    Task<bool> IsMonthLockedAsync(Guid teacherId, DateOnly month, CancellationToken ct);
    Task<IReadOnlyList<TeacherClassSession>> MonthForPayrollAsync(Guid teacherId, DateOnly month, CancellationToken ct);
    Task AddAsync(TeacherClassSession session, CancellationToken ct);
}
