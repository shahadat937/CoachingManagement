using Coaching.BuildingBlocks;

namespace Coaching.Attendance.Domain;

public enum AttendanceStatus { Present = 1, Late = 2, Absent = 3, Excused = 4 }
public enum AttendanceSource { Device = 1, Manual = 2 }
public enum AttendanceSessionKind { Subject = 1, Batch = 2 }

/// <summary>
/// One scheduled attendance period. Subject sessions track a teaching period;
/// batch sessions are a manual, batch-wide register without a subject.
/// </summary>
public class ClassSession : Entity
{
    public int ClassLevel { get; private set; }
    public AttendanceSessionKind SessionKind { get; private set; } = AttendanceSessionKind.Subject;
    /// <summary>
    /// The teaching batch this session is for. A null value represents a legacy
    /// class-wide session created before batch attendance was introduced.
    /// </summary>
    public Guid? BatchId { get; private set; }
    public string? BatchName { get; private set; }
    public Guid? SubjectId { get; private set; }
    public string? SubjectName { get; private set; }
    public string RoomCode { get; private set; } = default!;
    public DateTimeOffset StartsAt { get; private set; }
    public DateTimeOffset EndsAt { get; private set; }
    public int LateAfterMinutes { get; private set; }

    private ClassSession() { }

    public ClassSession(int classLevel, Guid subjectId, string subjectName, string roomCode,
        DateTimeOffset startsAt, DateTimeOffset endsAt, int lateAfterMinutes = 10,
        Guid? batchId = null, string? batchName = null)
    {
        Initialize(
            classLevel,
            AttendanceSessionKind.Subject,
            subjectId,
            subjectName,
            roomCode,
            startsAt,
            endsAt,
            lateAfterMinutes,
            batchId,
            batchName);
    }

    public static ClassSession CreateBatch(
        int classLevel,
        Guid batchId,
        string batchName,
        string roomCode,
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        int lateAfterMinutes = 10)
    {
        var session = new ClassSession();
        session.Initialize(
            classLevel,
            AttendanceSessionKind.Batch,
            null,
            null,
            roomCode,
            startsAt,
            endsAt,
            lateAfterMinutes,
            batchId,
            batchName);
        return session;
    }

    private void Initialize(
        int classLevel,
        AttendanceSessionKind sessionKind,
        Guid? subjectId,
        string? subjectName,
        string roomCode,
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        int lateAfterMinutes,
        Guid? batchId,
        string? batchName)
    {
        if (classLevel is < 1 or > 12) throw new ArgumentOutOfRangeException(nameof(classLevel), "Class must be 1-12");
        if (endsAt <= startsAt) throw new ArgumentException("Session must end after it starts");
        if (!Enum.IsDefined(sessionKind)) throw new ArgumentOutOfRangeException(nameof(sessionKind), "Session kind is invalid");
        if (string.IsNullOrWhiteSpace(roomCode)) throw new ArgumentException("Room is required", nameof(roomCode));

        if (sessionKind == AttendanceSessionKind.Subject)
        {
            if (!subjectId.HasValue || subjectId.Value == Guid.Empty)
                throw new ArgumentException("Subject is required", nameof(subjectId));
            if (string.IsNullOrWhiteSpace(subjectName))
                throw new ArgumentException("Subject name is required", nameof(subjectName));
        }
        else
        {
            if (!batchId.HasValue || batchId.Value == Guid.Empty)
                throw new ArgumentException("Batch is required", nameof(batchId));
            if (string.IsNullOrWhiteSpace(batchName))
                throw new ArgumentException("Batch name is required", nameof(batchName));
            subjectId = null;
            subjectName = null;
        }

        ClassLevel = classLevel;
        SessionKind = sessionKind;
        BatchId = batchId;
        BatchName = batchName;
        SubjectId = subjectId;
        SubjectName = subjectName;
        RoomCode = roomCode;
        StartsAt = startsAt; EndsAt = endsAt; LateAfterMinutes = lateAfterMinutes;
    }

    /// <summary>Punches are accepted from 15 min before start until the session ends.</summary>
    public bool AcceptsPunchAt(DateTimeOffset t) => t >= StartsAt.AddMinutes(-15) && t <= EndsAt;

    public AttendanceStatus StatusFor(DateTimeOffset t) =>
        t > StartsAt.AddMinutes(LateAfterMinutes) ? AttendanceStatus.Late : AttendanceStatus.Present;
}

public class AttendanceRecord : Entity
{
    public Guid SessionId { get; private set; }
    public Guid StudentId { get; private set; }
    public AttendanceStatus Status { get; private set; }
    public AttendanceSource Source { get; private set; }
    public DateTimeOffset MarkedAt { get; private set; }
    public string? DeviceSerial { get; private set; }

    private AttendanceRecord() { }

    public AttendanceRecord(Guid sessionId, Guid studentId, AttendanceStatus status, AttendanceSource source,
        DateTimeOffset markedAt, string? deviceSerial = null)
    {
        SessionId = sessionId; StudentId = studentId; Status = status; Source = source;
        MarkedAt = markedAt; DeviceSerial = deviceSerial;
    }

    public void Change(AttendanceStatus status, AttendanceSource source)
    {
        Status = status; Source = source; MarkedAt = DateTimeOffset.UtcNow;
    }
}

/// <summary>Local read-model of a student, kept in sync via the StudentEnrolled event.</summary>
public class StudentRef
{
    public Guid StudentId { get; set; }
    /// <summary>
    /// The learner number supplied by Students. It is nullable so existing
    /// projections and older StudentEnrolled events remain readable.
    /// </summary>
    public string? StudentNo { get; set; }
    public string FullName { get; set; } = default!;
    public int ClassLevel { get; set; }
    /// <summary>
    /// A cross-service reference to the learner's Academic batch. There is no
    /// database foreign key because Academic owns the batch aggregate.
    /// </summary>
    public Guid? BatchId { get; set; }
    public string? BatchName { get; set; }
    public string? DeviceUserId { get; set; }
    public bool IsActive { get; set; } = true;
}
