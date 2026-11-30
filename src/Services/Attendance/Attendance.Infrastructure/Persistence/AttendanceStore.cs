using Coaching.Attendance.Application;
using Coaching.Attendance.Domain;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Attendance.Infrastructure;

public class AttendanceStore(AttendanceDbContext db) : IAttendanceStore
{
    public Task<ClassSession?> GetSessionAsync(Guid id, CancellationToken ct) => db.Sessions.FirstOrDefaultAsync(x => x.Id == id, ct);

    public async Task<IReadOnlyList<ClassSession>> ListSessionsAsync(
        int? classLevel,
        Guid? batchId,
        DateTimeOffset? startsFrom,
        DateTimeOffset? startsTo,
        CancellationToken ct)
    {
        var query = db.Sessions.AsNoTracking();
        if (classLevel is not null)
            query = query.Where(session => session.ClassLevel == classLevel);
        if (batchId is not null)
            query = query.Where(session => session.BatchId == batchId);
        if (startsFrom is not null)
            query = query.Where(session => session.StartsAt >= startsFrom);
        if (startsTo is not null)
            query = query.Where(session => session.StartsAt < startsTo);

        return await query
            .OrderByDescending(session => session.StartsAt)
            .ThenBy(session => session.RoomCode)
            .Take(250)
            .ToListAsync(ct);
    }

    public async Task<ClassSession?> FindOpenSessionAsync(
        int classLevel,
        Guid? batchId,
        string roomCode,
        DateTimeOffset at,
        CancellationToken ct)
    {
        // Batch-wide sessions are manually marked registers; devices continue to
        // resolve only a subject period so overlapping registers are unambiguous.
        var candidates = db.Sessions.Where(x => x.SessionKind == AttendanceSessionKind.Subject
                                              && x.ClassLevel == classLevel && x.RoomCode == roomCode
                                              && x.StartsAt <= at.AddMinutes(15) && x.EndsAt >= at);

        // When a class has overlapping batch sessions in the same room, a device
        // punch belongs to the learner's exact batch. Legacy class-wide sessions
        // remain a fallback for students without a matching batch session.
        if (batchId is not null)
        {
            var batchSession = await candidates
                .Where(session => session.BatchId == batchId)
                .OrderBy(session => session.StartsAt)
                .FirstOrDefaultAsync(ct);
            if (batchSession is not null)
                return batchSession;
        }

        return await candidates
            .Where(session => session.BatchId == null)
            .OrderBy(session => session.StartsAt)
            .FirstOrDefaultAsync(ct);
    }

    public async Task AddSessionAsync(ClassSession s, CancellationToken ct) => await db.Sessions.AddAsync(s, ct);
    public Task<AttendanceRecord?> GetRecordAsync(Guid sessionId, Guid studentId, CancellationToken ct) =>
        db.Records.FirstOrDefaultAsync(x => x.SessionId == sessionId && x.StudentId == studentId, ct);
    public async Task AddRecordAsync(AttendanceRecord r, CancellationToken ct) => await db.Records.AddAsync(r, ct);
    public async Task<IReadOnlyList<AttendanceRecord>> ListRecordsAsync(Guid sessionId, CancellationToken ct) =>
        await db.Records.AsNoTracking().Where(x => x.SessionId == sessionId).ToListAsync(ct);

    public Task<StudentRef?> GetStudentRefAsync(Guid studentId, CancellationToken ct) =>
        db.Students.AsNoTracking().FirstOrDefaultAsync(student => student.StudentId == studentId, ct);

    public async Task<IReadOnlyList<StudentRef>> ListStudentsByClassLevelAsync(
        int classLevel,
        Guid? batchId,
        CancellationToken ct) =>
        await db.Students
            .AsNoTracking()
            .Where(student => student.ClassLevel == classLevel)
            .Where(student => batchId == null || student.BatchId == batchId)
            .OrderBy(student => student.FullName)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<StudentRef>> SearchStudentsAsync(
        string? search,
        int? classLevel,
        Guid? batchId,
        int limit,
        CancellationToken ct)
    {
        var query = db.Students.AsNoTracking();
        if (classLevel is not null)
            query = query.Where(student => student.ClassLevel == classLevel.Value);
        if (batchId is not null)
            query = query.Where(student => student.BatchId == batchId);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var normalized = search.Trim().ToLowerInvariant();
            query = query.Where(student =>
                student.FullName.ToLower().Contains(normalized)
                || (student.DeviceUserId != null && student.DeviceUserId.ToLower().Contains(normalized))
                || (student.StudentNo != null && student.StudentNo.ToLower().Contains(normalized)));
        }

        return await query
            .OrderByDescending(student => student.IsActive)
            .ThenBy(student => student.FullName)
            .ThenBy(student => student.StudentId)
            .Take(limit)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<StudentAttendanceSession>> ListStudentAttendanceSessionsAsync(
        Guid studentId,
        int currentClassLevel,
        Guid? currentBatchId,
        DateTimeOffset startsFrom,
        DateTimeOffset startsTo,
        CancellationToken ct)
    {
        // Keep marks from a former class in a learner's history, while also including
        // unmarked sessions scheduled for their current class.
        var sessions = await db.Sessions
            .AsNoTracking()
            .Where(session =>
                session.StartsAt >= startsFrom
                && session.StartsAt < startsTo
                && ((session.ClassLevel == currentClassLevel
                    && (session.BatchId == null || session.BatchId == currentBatchId))
                    || db.Records.Any(record => record.SessionId == session.Id && record.StudentId == studentId)))
            .OrderByDescending(session => session.StartsAt)
            .ThenBy(session => session.RoomCode)
            .ToListAsync(ct);

        if (sessions.Count == 0)
            return [];

        var sessionIds = sessions.Select(session => session.Id).ToArray();
        var records = await db.Records
            .AsNoTracking()
            .Where(record => record.StudentId == studentId && sessionIds.Contains(record.SessionId))
            .ToDictionaryAsync(record => record.SessionId, ct);

        return sessions
            .Select(session => new StudentAttendanceSession(
                session,
                records.GetValueOrDefault(session.Id)))
            .ToArray();
    }

    public Task<StudentRef?> FindStudentByDeviceUserIdAsync(string id, CancellationToken ct) =>
        db.Students.AsNoTracking().FirstOrDefaultAsync(x => x.DeviceUserId == id && x.IsActive, ct);

    public async Task UpsertStudentAsync(StudentRef s, CancellationToken ct)
    {
        var e = await db.Students.FindAsync([s.StudentId], ct);
        if (e is null) await db.Students.AddAsync(s, ct);
        else
        {
            e.StudentNo = s.StudentNo;
            e.FullName = s.FullName;
            e.ClassLevel = s.ClassLevel;
            e.BatchId = s.BatchId;
            e.BatchName = s.BatchName;
            e.DeviceUserId = s.DeviceUserId;
            e.IsActive = s.IsActive;
        }
    }
    public Task<int> SaveChangesAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}
