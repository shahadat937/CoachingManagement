using Coaching.Students.Domain;
using Coaching.Students.Infrastructure;
using Coaching.Students.Infrastructure.Persistence;
using Xunit;

namespace Coaching.Students.Tests;

public class StudentProjectionSnapshotReconcilerTests
{
    [Fact]
    public void CreateMissingSnapshots_stages_only_students_without_a_student_number_snapshot()
    {
        var coveredStudent = new Student
        {
            StudentNo = "ST-2026-001",
            FullName = "Covered Learner",
            ClassLevel = 8,
            GuardianPhone = "+8801712345678",
        };
        var batchId = Guid.NewGuid();
        var missingStudent = new Student
        {
            StudentNo = "ST-2026-002",
            FullName = "Snapshot Learner",
            ClassLevel = 9,
            GuardianPhone = "+8801812345678",
            DeviceUserId = "DEVICE-02",
            BatchId = batchId,
            BatchName = "Evening Batch",
            IsActive = false,
        };
        var occurredAt = new DateTimeOffset(2026, 11, 29, 9, 0, 0, TimeSpan.Zero);

        var snapshots = StudentProjectionSnapshotReconciler.CreateMissingSnapshots(
            [coveredStudent, missingStudent],
            new HashSet<Guid> { coveredStudent.Id },
            occurredAt);

        var snapshot = Assert.Single(snapshots);
        Assert.Equal(missingStudent.Id, snapshot.StudentId);
        Assert.Equal("ST-2026-002", snapshot.StudentNo);
        Assert.Equal("Snapshot Learner", snapshot.FullName);
        Assert.Equal(9, snapshot.ClassLevel);
        Assert.Equal("DEVICE-02", snapshot.DeviceUserId);
        Assert.Equal("+8801812345678", snapshot.GuardianPhone);
        Assert.False(snapshot.IsActive);
        Assert.Equal(batchId, snapshot.BatchId);
        Assert.Equal("Evening Batch", snapshot.BatchName);
        Assert.Equal(occurredAt, snapshot.OccurredAt);
        Assert.Null(snapshot.PublishedAt);
    }

    [Fact]
    public void CreateMissingSnapshots_is_idempotent_when_every_student_has_a_number_snapshot()
    {
        var first = new Student
        {
            StudentNo = "ST-2026-001",
            FullName = "First Learner",
            ClassLevel = 8,
            GuardianPhone = "+8801712345678",
        };
        var second = new Student
        {
            StudentNo = "ST-2026-002",
            FullName = "Second Learner",
            ClassLevel = 9,
            GuardianPhone = "+8801812345679",
        };

        var snapshots = StudentProjectionSnapshotReconciler.CreateMissingSnapshots(
            [first, second],
            new HashSet<Guid> { first.Id, second.Id },
            DateTimeOffset.UtcNow);

        Assert.Empty(snapshots);
    }
}
