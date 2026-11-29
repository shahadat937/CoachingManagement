using Coaching.Attendance.Domain;

namespace Coaching.Attendance.Application;

public interface IAttendanceStore
{
    Task<ClassSession?> GetSessionAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<ClassSession>> ListSessionsAsync(
        int? classLevel,
        DateTimeOffset? startsFrom,
        DateTimeOffset? startsTo,
        CancellationToken ct);
    Task<ClassSession?> FindOpenSessionAsync(int classLevel, string roomCode, DateTimeOffset at, CancellationToken ct);
    Task AddSessionAsync(ClassSession session, CancellationToken ct);
    Task<AttendanceRecord?> GetRecordAsync(Guid sessionId, Guid studentId, CancellationToken ct);
    Task AddRecordAsync(AttendanceRecord record, CancellationToken ct);
    Task<IReadOnlyList<AttendanceRecord>> ListRecordsAsync(Guid sessionId, CancellationToken ct);
    Task<StudentRef?> GetStudentRefAsync(Guid studentId, CancellationToken ct);
    Task<IReadOnlyList<StudentRef>> ListStudentsByClassLevelAsync(int classLevel, CancellationToken ct);
    Task<IReadOnlyList<StudentRef>> SearchStudentsAsync(
        string? search,
        int? classLevel,
        int limit,
        CancellationToken ct);
    Task<IReadOnlyList<StudentAttendanceSession>> ListStudentAttendanceSessionsAsync(
        Guid studentId,
        int currentClassLevel,
        DateTimeOffset startsFrom,
        DateTimeOffset startsTo,
        CancellationToken ct);
    Task<StudentRef?> FindStudentByDeviceUserIdAsync(string deviceUserId, CancellationToken ct);
    Task UpsertStudentAsync(StudentRef student, CancellationToken ct);
    Task<int> SaveChangesAsync(CancellationToken ct);
}

/// <summary>
/// A scheduled class session together with this learner's mark, when one exists.
/// </summary>
public sealed record StudentAttendanceSession(
    ClassSession Session,
    AttendanceRecord? Record);
