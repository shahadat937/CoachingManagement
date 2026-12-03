using Coaching.Accounts.Application;
using Coaching.Accounts.Domain;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Accounts.Infrastructure;

public sealed class TeacherClassStore(AccountsDbContext db) : ITeacherClassStore
{
    public Task<bool> HasHistoryAsync(Guid teacherId, CancellationToken ct) =>
        db.TeacherClassSessions.AnyAsync(item => item.TeacherId == teacherId, ct);
    private IQueryable<TeacherClassRead> ReadQuery(IQueryable<TeacherClassSession> query) => query.Select(session =>
        new TeacherClassRead(session, db.StaffPayrolls.Any(payroll => payroll.StaffId == session.TeacherId && payroll.IsAttendanceBased
            && payroll.Month.Year == session.ClassDate.Year && payroll.Month.Month == session.ClassDate.Month)));

    public async Task<TeacherClassPageData> ListAsync(TeacherClassFilter filter, IReadOnlyList<Guid>? allowedBatchIds, CancellationToken ct)
    {
        var end = filter.Month.AddMonths(1);
        var query = db.TeacherClassSessions.AsNoTracking().Where(item => item.ClassDate >= filter.Month && item.ClassDate < end);
        if (allowedBatchIds is not null) query = query.Where(item => allowedBatchIds.Contains(item.BatchId));
        if (filter.TeacherId is { } teacher) query = query.Where(item => item.TeacherId == teacher);
        if (filter.BatchId is { } batch) query = query.Where(item => item.BatchId == batch);
        if (filter.Status is not null) query = query.Where(item => item.Status == filter.Status);
        var summary = await query.GroupBy(_ => 1).Select(group => new
        {
            Total = group.Count(), Pending = group.Count(item => item.Status == "Scheduled"),
            Present = group.Count(item => item.Status == "Present"), Late = group.Count(item => item.Status == "Late"),
            Absent = group.Count(item => item.Status == "Absent"), Cancelled = group.Count(item => item.Status == "Cancelled"),
            Completed = group.Count(item => item.IsCompleted),
        }).SingleOrDefaultAsync(ct);
        var locked = await query.CountAsync(session => db.StaffPayrolls.Any(payroll => payroll.StaffId == session.TeacherId && payroll.IsAttendanceBased
            && payroll.Month.Year == session.ClassDate.Year && payroll.Month.Month == session.ClassDate.Month), ct);
        var rows = await ReadQuery(query.OrderByDescending(item => item.ClassDate).ThenBy(item => item.StartsAt)
            .ThenBy(item => item.Id).Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize)).ToListAsync(ct);
        return new(rows, summary?.Total ?? 0, summary?.Pending ?? 0, summary?.Present ?? 0, summary?.Late ?? 0,
            summary?.Absent ?? 0, summary?.Cancelled ?? 0, summary?.Completed ?? 0, locked);
    }

    public async Task<IReadOnlyList<TeacherClassReference>> TeachersAsync(string? search, CancellationToken ct)
    {
        var query = db.StaffMembers.AsNoTracking().Where(item => item.StaffType == "Teacher" && item.IsActive);
        if (search is not null)
        {
            var pattern = "%" + search.Replace("!", "!!").Replace("%", "!%").Replace("_", "!_") + "%";
            query = query.Where(item => EF.Functions.ILike(item.StaffNo, pattern, "!") || EF.Functions.ILike(item.FullName, pattern, "!"));
        }
        return await query.OrderBy(item => item.FullName).ThenBy(item => item.StaffNo).ThenBy(item => item.Id).Take(50)
            .Select(item => new TeacherClassReference(item.Id, item.StaffNo, item.FullName)).ToListAsync(ct);
    }
    public Task<TeacherClassRead?> GetAsync(Guid id, CancellationToken ct) =>
        ReadQuery(db.TeacherClassSessions.AsNoTracking().Where(item => item.Id == id)).SingleOrDefaultAsync(ct);
    public Task<TeacherClassSession?> GetForUpdateAsync(Guid id, CancellationToken ct) => db.TeacherClassSessions.SingleOrDefaultAsync(item => item.Id == id, ct);
    public Task<TeacherClassSession?> ByRequestIdAsync(Guid requestId, CancellationToken ct) =>
        db.TeacherClassSessions.AsNoTracking().SingleOrDefaultAsync(item => item.RequestId == requestId, ct);
    public Task<bool> OverlapsAsync(Guid teacherId, DateOnly date, TimeOnly startsAt, TimeOnly endsAt, Guid? exceptId, CancellationToken ct) =>
        db.TeacherClassSessions.AnyAsync(item => item.TeacherId == teacherId && item.ClassDate == date && item.Status != "Cancelled"
            && item.StartsAt < endsAt && item.EndsAt > startsAt && (!exceptId.HasValue || item.Id != exceptId.Value), ct);
    public Task<bool> IsMonthLockedAsync(Guid teacherId, DateOnly month, CancellationToken ct) =>
        db.StaffPayrolls.AnyAsync(item => item.StaffId == teacherId && item.Month == month && item.IsAttendanceBased, ct);
    public async Task<IReadOnlyList<TeacherClassSession>> MonthForPayrollAsync(Guid teacherId, DateOnly month, CancellationToken ct)
    {
        var end = month.AddMonths(1);
        return await db.TeacherClassSessions.Where(item => item.TeacherId == teacherId && item.ClassDate >= month && item.ClassDate < end)
            .OrderBy(item => item.ClassDate).ThenBy(item => item.StartsAt).ThenBy(item => item.Id).ToListAsync(ct);
    }
    public async Task AddAsync(TeacherClassSession session, CancellationToken ct) => await db.TeacherClassSessions.AddAsync(session, ct);
}
