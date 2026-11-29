using Coaching.Students.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Coaching.Students.Infrastructure.Persistence;

/// <summary>
/// Adds one current student snapshot to the outbox for projections created before
/// StudentNo was included in <c>StudentEnrolled</c>. The reconciliation is
/// idempotent for a database: once a student has a non-null StudentNo snapshot,
/// no further compatibility snapshot is added.
/// </summary>
public static class StudentProjectionSnapshotReconciler
{
    public static async Task<int> ReconcileStudentNumberSnapshotsAsync(
        this IServiceProvider services,
        CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<StudentsDbContext>();

        var studentIdsWithNumberSnapshots = await db.StudentOutbox
            .AsNoTracking()
            .Where(message => message.StudentNo != null)
            .Select(message => message.StudentId)
            .ToHashSetAsync(ct);
        var students = await db.Students
            .AsNoTracking()
            .ToListAsync(ct);
        var snapshots = CreateMissingSnapshots(
            students,
            studentIdsWithNumberSnapshots,
            DateTimeOffset.UtcNow);

        if (snapshots.Count == 0)
            return 0;

        await db.StudentOutbox.AddRangeAsync(snapshots, ct);
        await db.SaveChangesAsync(ct);
        return snapshots.Count;
    }

    internal static IReadOnlyList<StudentOutboxMessage> CreateMissingSnapshots(
        IEnumerable<Student> students,
        ISet<Guid> studentIdsWithNumberSnapshots,
        DateTimeOffset occurredAt)
    {
        return students
            .Where(student => !studentIdsWithNumberSnapshots.Contains(student.Id))
            .Select(student => new StudentOutboxMessage
            {
                StudentId = student.Id,
                StudentNo = student.StudentNo,
                FullName = student.FullName,
                ClassLevel = student.ClassLevel,
                DeviceUserId = student.DeviceUserId,
                GuardianPhone = student.GuardianPhone,
                IsActive = student.IsActive,
                BatchId = student.BatchId,
                BatchName = student.BatchName,
                OccurredAt = occurredAt,
            })
            .ToArray();
    }
}
