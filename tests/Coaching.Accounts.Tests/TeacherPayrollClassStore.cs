using Coaching.Accounts.Application;
using Coaching.Accounts.Domain;

namespace Coaching.Accounts.Tests;

internal sealed class TeacherPayrollClassStore(params TeacherClassSession[] sessions) : ITeacherClassStore
{
    public List<TeacherClassSession> Sessions { get; } = [..sessions];
    public int MonthReads { get; private set; }
    public Action? OnMonthRead { get; set; }
    public bool ReturnUnscopedRows { get; set; }

    public Task<bool> HasHistoryAsync(Guid teacherId, CancellationToken ct) =>
        Task.FromResult(Sessions.Any(session => session.TeacherId == teacherId));

    public Task<IReadOnlyList<TeacherClassSession>> MonthForPayrollAsync(Guid teacherId, DateOnly month, CancellationToken ct)
    {
        MonthReads++;
        var action = OnMonthRead; OnMonthRead = null; action?.Invoke();
        return Task.FromResult<IReadOnlyList<TeacherClassSession>>(ReturnUnscopedRows ? Sessions.ToArray()
            : Sessions.Where(session => session.TeacherId == teacherId && session.ClassDate >= month
                && session.ClassDate < month.AddMonths(1)).ToArray());
    }

    public Task<TeacherClassPageData> ListAsync(TeacherClassFilter filter, IReadOnlyList<Guid>? allowedBatchIds, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<TeacherClassReference>> TeachersAsync(string? search, CancellationToken ct) => throw new NotSupportedException();
    public Task<TeacherClassRead?> GetAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
    public Task<TeacherClassSession?> GetForUpdateAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
    public Task<TeacherClassSession?> ByRequestIdAsync(Guid requestId, CancellationToken ct) => throw new NotSupportedException();
    public Task<bool> OverlapsAsync(Guid teacherId, DateOnly date, TimeOnly startsAt, TimeOnly endsAt, Guid? exceptId, CancellationToken ct) => throw new NotSupportedException();
    public Task<bool> IsMonthLockedAsync(Guid teacherId, DateOnly month, CancellationToken ct) => throw new NotSupportedException();
    public Task AddAsync(TeacherClassSession session, CancellationToken ct) => throw new NotSupportedException();
}
