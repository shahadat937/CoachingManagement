using Coaching.Attendance.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Coaching.Attendance.Infrastructure;

/// <summary>
/// Adds clearly labelled, local-only batch-attendance data for manually
/// exercising the batch register screen. It is deliberately disabled by
/// default and never changes non-demo attendance projections or records.
/// The learner numbers intentionally mirror the Students demo dataset so
/// the monthly-history search can be exercised while a local message broker
/// is unavailable.
/// </summary>
public static class AttendanceDemoDataSeeder
{
    public const string SectionName = "AttendanceDemoData";

    private const string StudentNoPrefix = "DEMO-ST-";
    private const string RoomPrefix = "DEMO-BATCH-ATTENDANCE-";
    private const int DefaultStudentCount = 12;
    private static readonly TimeSpan BangladeshOffset = TimeSpan.FromHours(6);
    private static readonly string[] DemoGivenNames =
    [
        "Aarif", "Afsana", "Amina", "Arif", "Farhan", "Fatima", "Hasan", "Ishrat", "Jannat", "Mahin",
        "Maliha", "Mehedi", "Mim", "Nabila", "Nafis", "Nusrat", "Rafi", "Sadia", "Sakib", "Tania",
    ];
    private static readonly string[] DemoFamilyNames =
    [
        "Ahmed", "Akter", "Begum", "Chowdhury", "Das", "Hossain", "Islam", "Khan", "Rahman", "Sarkar",
    ];

    public static async Task SeedAttendanceDemoDataAsync(
        this IServiceProvider services,
        IHostEnvironment environment,
        IConfiguration configuration,
        CancellationToken ct = default)
    {
        if (!environment.IsDevelopment() || !configuration.GetValue<bool>($"{SectionName}:Enabled"))
            return;

        var options = ReadOptions(configuration);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>()
            .CreateLogger("AttendanceDemoDataSeeder");

        var students = await EnsureDemoStudentsAsync(db, options, ct);
        var sessions = await EnsureDemoSessionsAsync(db, options, ct);
        var recordsAdded = await EnsureDemoRecordsAsync(db, sessions, students, ct);

        logger.LogInformation(
            "Attendance demo data ready for {BatchName}: {StudentCount} demo learners, {SessionCount} batch sessions, and {RecordCount} marks added.",
            options.BatchName,
            students.Count,
            sessions.Count,
            recordsAdded);
    }

    private static AttendanceDemoDataOptions ReadOptions(IConfiguration configuration)
    {
        var classLevel = configuration.GetValue<int?>($"{SectionName}:ClassLevel");
        if (classLevel is null or < 1 or > 12)
            throw new InvalidOperationException($"{SectionName}:ClassLevel must be between 1 and 12 when demo data is enabled.");

        var batchIdValue = configuration[$"{SectionName}:BatchId"];
        if (!Guid.TryParse(batchIdValue, out var batchId) || batchId == Guid.Empty)
            throw new InvalidOperationException($"{SectionName}:BatchId must be a valid batch identifier when demo data is enabled.");

        var batchName = NormalizeBatchName(configuration[$"{SectionName}:BatchName"]);
        if (batchName is null)
            throw new InvalidOperationException($"{SectionName}:BatchName is required when demo data is enabled.");

        var studentCount = configuration.GetValue<int?>($"{SectionName}:StudentCount") ?? DefaultStudentCount;
        if (studentCount is < 4 or > 50)
            throw new InvalidOperationException($"{SectionName}:StudentCount must be between 4 and 50.");

        return new AttendanceDemoDataOptions(classLevel.Value, batchId, batchName, studentCount);
    }

    private static async Task<IReadOnlyList<StudentRef>> EnsureDemoStudentsAsync(
        AttendanceDbContext db,
        AttendanceDemoDataOptions options,
        CancellationToken ct)
    {
        var demoLearners = Enumerable.Range(0, options.StudentCount)
            .Select(index => CreateDemoLearner(options.ClassLevel, index))
            .ToArray();
        var demoStudentNumbers = demoLearners.Select(learner => learner.StudentNo).ToArray();
        var existing = await db.Students
            .Where(student => student.StudentNo != null && demoStudentNumbers.Contains(student.StudentNo))
            .ToListAsync(ct);
        var byNumber = existing.ToDictionary(student => student.StudentNo!, StringComparer.OrdinalIgnoreCase);
        var students = new List<StudentRef>(options.StudentCount);

        foreach (var learner in demoLearners)
        {
            if (!byNumber.TryGetValue(learner.StudentNo, out var student))
            {
                student = new StudentRef { StudentId = Guid.NewGuid() };
                await db.Students.AddAsync(student, ct);
            }

            // Only the exact, known demo identifiers above are touched. The definition
            // matches StudentDemoDataGenerator: one learner from this class per cycle.
            student.StudentNo = learner.StudentNo;
            student.FullName = learner.FullName;
            student.ClassLevel = options.ClassLevel;
            student.BatchId = options.BatchId;
            student.BatchName = options.BatchName;
            student.DeviceUserId = null;
            student.IsActive = true;
            students.Add(student);
        }

        if (db.ChangeTracker.HasChanges())
            await db.SaveChangesAsync(ct);

        return students;
    }

    private static DemoLearner CreateDemoLearner(int classLevel, int index)
    {
        // StudentDemoDataGenerator cycles class levels from 1 through 12. Selecting
        // every twelfth record yields learners that really belong to this class,
        // including DEMO-ST-0001 for a Class 1 batch.
        var studentNumber = classLevel + (index * 12);
        var givenName = DemoGivenNames[(studentNumber - 1) % DemoGivenNames.Length];
        var familyName = DemoFamilyNames[((studentNumber - 1) / DemoGivenNames.Length) % DemoFamilyNames.Length];
        return new DemoLearner($"{StudentNoPrefix}{studentNumber:D4}", $"{givenName} {familyName}");
    }

    private static async Task<IReadOnlyList<ClassSession>> EnsureDemoSessionsAsync(
        AttendanceDbContext db,
        AttendanceDemoDataOptions options,
        CancellationToken ct)
    {
        var businessToday = BangladeshBusinessDayStart(DateTimeOffset.UtcNow);
        var todayDayOfMonth = businessToday.ToOffset(BangladeshOffset).Day;
        var monthStart = businessToday.AddDays(1 - todayDayOfMonth);
        var days = new[]
        {
            1,
            Math.Min(8, todayDayOfMonth),
            Math.Min(15, todayDayOfMonth),
            Math.Min(22, todayDayOfMonth),
            todayDayOfMonth,
        };
        var definitions = new[]
        {
            new DemoSessionDefinition($"{RoomPrefix}01", monthStart.AddDays(days[0] - 1).AddHours(8).AddMinutes(30)),
            new DemoSessionDefinition($"{RoomPrefix}02", monthStart.AddDays(days[1] - 1).AddHours(17)),
            new DemoSessionDefinition($"{RoomPrefix}03", monthStart.AddDays(days[2] - 1).AddHours(8).AddMinutes(30)),
            new DemoSessionDefinition($"{RoomPrefix}04", monthStart.AddDays(days[3] - 1).AddHours(17)),
            new DemoSessionDefinition($"{RoomPrefix}05", monthStart.AddDays(days[4] - 1).AddHours(8).AddMinutes(30)),
        };

        var starts = definitions.Select(definition => definition.StartsAt).ToArray();
        var existing = await db.Sessions
            .Where(session => session.SessionKind == AttendanceSessionKind.Batch
                && session.BatchId == options.BatchId
                && starts.Contains(session.StartsAt)
                && session.RoomCode.StartsWith(RoomPrefix))
            .ToListAsync(ct);
        var sessions = new List<ClassSession>(definitions.Length);

        foreach (var definition in definitions)
        {
            var session = existing.SingleOrDefault(candidate => candidate.RoomCode == definition.RoomCode
                && candidate.StartsAt == definition.StartsAt);
            if (session is null)
            {
                session = ClassSession.CreateBatch(
                    options.ClassLevel,
                    options.BatchId,
                    options.BatchName,
                    definition.RoomCode,
                    definition.StartsAt,
                    definition.StartsAt.AddMinutes(45));
                await db.Sessions.AddAsync(session, ct);
            }

            sessions.Add(session);
        }

        if (db.ChangeTracker.HasChanges())
            await db.SaveChangesAsync(ct);

        return sessions;
    }

    private static async Task<int> EnsureDemoRecordsAsync(
        AttendanceDbContext db,
        IReadOnlyList<ClassSession> sessions,
        IReadOnlyList<StudentRef> students,
        CancellationToken ct)
    {
        var sessionIds = sessions.Select(session => session.Id).ToArray();
        var existingKeys = await db.Records
            .AsNoTracking()
            .Where(record => sessionIds.Contains(record.SessionId))
            .Select(record => new DemoRecordKey(record.SessionId, record.StudentId))
            .ToHashSetAsync(ct);
        var recordsToAdd = new List<AttendanceRecord>();

        for (var sessionIndex = 0; sessionIndex < sessions.Count; sessionIndex++)
        {
            var session = sessions[sessionIndex];
            for (var studentIndex = 0; studentIndex < students.Count; studentIndex++)
            {
                // Keep some learners unmarked so the register demonstrates that state too.
                if ((studentIndex + sessionIndex) % 7 == 0)
                    continue;

                var student = students[studentIndex];
                var key = new DemoRecordKey(session.Id, student.StudentId);
                if (existingKeys.Contains(key))
                    continue;

                var status = ((studentIndex + sessionIndex) % 6) switch
                {
                    0 => AttendanceStatus.Absent,
                    1 => AttendanceStatus.Late,
                    2 => AttendanceStatus.Excused,
                    _ => AttendanceStatus.Present,
                };
                recordsToAdd.Add(new AttendanceRecord(
                    session.Id,
                    student.StudentId,
                    status,
                    AttendanceSource.Manual,
                    session.StartsAt.AddMinutes(5 + studentIndex)));
            }
        }

        if (recordsToAdd.Count > 0)
        {
            await db.Records.AddRangeAsync(recordsToAdd, ct);
            await db.SaveChangesAsync(ct);
        }

        return recordsToAdd.Count;
    }

    private static DateTimeOffset BangladeshBusinessDayStart(DateTimeOffset now)
    {
        var bangladeshNow = now.ToOffset(BangladeshOffset);
        return new DateTimeOffset(
            bangladeshNow.Year,
            bangladeshNow.Month,
            bangladeshNow.Day,
            0,
            0,
            0,
            BangladeshOffset).ToUniversalTime();
    }

    private static string? NormalizeBatchName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var normalized = string.Join(' ', value.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (normalized.Length > 100)
            throw new InvalidOperationException($"{SectionName}:BatchName must be 100 characters or fewer.");

        return normalized;
    }

    private sealed record AttendanceDemoDataOptions(int ClassLevel, Guid BatchId, string BatchName, int StudentCount);
    private sealed record DemoLearner(string StudentNo, string FullName);
    private sealed record DemoSessionDefinition(string RoomCode, DateTimeOffset StartsAt);
    private sealed record DemoRecordKey(Guid SessionId, Guid StudentId);
}
