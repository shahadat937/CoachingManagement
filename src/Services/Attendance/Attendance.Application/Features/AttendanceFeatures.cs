using Coaching.Attendance.Domain;
using Coaching.BuildingBlocks;
using Coaching.BuildingBlocks.Contracts;
using FluentValidation;
using MediatR;
using System.Globalization;

namespace Coaching.Attendance.Application.Features;

public sealed class AttendanceInputException(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}

public sealed class AttendanceNotFoundException(string message) : Exception(message);

public sealed record AttendanceSessionResponse(
    Guid Id,
    int ClassLevel,
    AttendanceSessionKind SessionKind,
    Guid? SubjectId,
    string? SubjectName,
    string RoomCode,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    int LateAfterMinutes,
    Guid? BatchId,
    string? BatchName)
{
    public static AttendanceSessionResponse From(ClassSession session) => new(
        session.Id,
        session.ClassLevel,
        session.SessionKind,
        session.SubjectId,
        session.SubjectName,
        session.RoomCode,
        session.StartsAt,
        session.EndsAt,
        session.LateAfterMinutes,
        session.BatchId,
        session.BatchName);
}

public sealed record AttendanceRegisterRow(
    Guid StudentId,
    string? StudentNo,
    string FullName,
    string? Status,
    string? Source,
    DateTimeOffset? MarkedAt);

public sealed record AttendanceRegisterResponse(
    AttendanceSessionResponse Session,
    IReadOnlyList<AttendanceRegisterRow> Rows);

public sealed record AttendanceStudentResponse(
    Guid StudentId,
    string FullName,
    int ClassLevel,
    bool IsActive,
    Guid? BatchId,
    string? BatchName,
    string? StudentNo);

public sealed record MonthlyAttendanceEntry(
    Guid SessionId,
    AttendanceSessionKind SessionKind,
    string? SubjectName,
    string RoomCode,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    string? Status,
    string? Source,
    DateTimeOffset? MarkedAt);

public sealed record StudentMonthlyAttendanceResponse(
    Guid StudentId,
    string FullName,
    int ClassLevel,
    bool IsActive,
    string Month,
    int TotalSessions,
    int MarkedSessions,
    int PresentCount,
    int LateCount,
    int AbsentCount,
    int ExcusedCount,
    int UnmarkedCount,
    decimal AttendancePercentage,
    IReadOnlyList<MonthlyAttendanceEntry> Entries);

// ---- Create session ----
public record CreateSessionCommand(int ClassLevel, Guid SubjectId, string SubjectName, string RoomCode,
    DateTimeOffset StartsAt, DateTimeOffset EndsAt, Guid? BatchId = null, string? BatchName = null) : IRequest<Guid>;

public class CreateSessionValidator : AbstractValidator<CreateSessionCommand>
{
    public CreateSessionValidator()
    {
        RuleFor(x => x.ClassLevel).InclusiveBetween(1, 12);
        RuleFor(x => x.RoomCode).NotEmpty();
        RuleFor(x => x.EndsAt).GreaterThan(x => x.StartsAt);
    }
}

public class CreateSessionHandler(IAttendanceStore store) : IRequestHandler<CreateSessionCommand, Guid>
{
    public async Task<Guid> Handle(CreateSessionCommand c, CancellationToken ct)
    {
        var input = AttendanceInput.ValidateSession(c);
        var s = new ClassSession(
            input.ClassLevel,
            input.SubjectId,
            input.SubjectName,
            input.RoomCode,
            input.StartsAt,
            input.EndsAt,
            batchId: input.BatchId,
            batchName: input.BatchName);
        await store.AddSessionAsync(s, ct);
        await store.SaveChangesAsync(ct);
        return s.Id;
    }
}

// ---- Batch-wide attendance (manual register, no subject) ----
public record CreateBatchAttendanceSessionCommand(
    int ClassLevel,
    Guid? BatchId,
    string? BatchName,
    string? RoomCode,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt) : IRequest<Guid>;

public class CreateBatchAttendanceSessionValidator : AbstractValidator<CreateBatchAttendanceSessionCommand>
{
    public CreateBatchAttendanceSessionValidator()
    {
        RuleFor(x => x.ClassLevel).InclusiveBetween(1, 12);
        RuleFor(x => x.RoomCode).NotEmpty();
        RuleFor(x => x.EndsAt).GreaterThan(x => x.StartsAt);
    }
}

public class CreateBatchAttendanceSessionHandler(IAttendanceStore store)
    : IRequestHandler<CreateBatchAttendanceSessionCommand, Guid>
{
    public async Task<Guid> Handle(CreateBatchAttendanceSessionCommand command, CancellationToken ct)
    {
        var input = AttendanceInput.ValidateBatchSession(command);
        var session = ClassSession.CreateBatch(
            input.ClassLevel,
            input.BatchId,
            input.BatchName,
            input.RoomCode,
            input.StartsAt,
            input.EndsAt);
        await store.AddSessionAsync(session, ct);
        await store.SaveChangesAsync(ct);
        return session.Id;
    }
}

// ---- Session directory ----
public record ListAttendanceSessionsQuery(
    int? ClassLevel = null,
    DateTimeOffset? StartsFrom = null,
    DateTimeOffset? StartsTo = null,
    Guid? BatchId = null) : IRequest<IReadOnlyList<AttendanceSessionResponse>>;

public class ListAttendanceSessionsHandler(IAttendanceStore store)
    : IRequestHandler<ListAttendanceSessionsQuery, IReadOnlyList<AttendanceSessionResponse>>
{
    public async Task<IReadOnlyList<AttendanceSessionResponse>> Handle(ListAttendanceSessionsQuery query, CancellationToken ct)
    {
        var filter = AttendanceInput.ValidateSessionFilter(
            query.ClassLevel,
            query.StartsFrom,
            query.StartsTo,
            query.BatchId);
        return (await store.ListSessionsAsync(query.ClassLevel, query.BatchId, filter.StartsFrom, filter.StartsTo, ct))
            .Select(AttendanceSessionResponse.From)
            .ToArray();
    }
}

// ---- Manual mark / correction by teacher ----
public record MarkAttendanceCommand(Guid SessionId, Guid StudentId, AttendanceStatus Status) : IRequest;

public class MarkAttendanceHandler(IAttendanceStore store) : IRequestHandler<MarkAttendanceCommand>
{
    public async Task Handle(MarkAttendanceCommand c, CancellationToken ct)
    {
        if (c.SessionId == Guid.Empty)
            throw new AttendanceInputException("sessionId", "Session is required.");
        if (c.StudentId == Guid.Empty)
            throw new AttendanceInputException("studentId", "Student is required.");
        AttendanceInput.ValidateStatus(c.Status);

        var session = await store.GetSessionAsync(c.SessionId, ct)
            ?? throw new AttendanceNotFoundException("Session was not found.");
        await AttendanceInput.EnsureStudentBelongsToSessionAsync(store, session, c.StudentId, ct);
        var existing = await store.GetRecordAsync(c.SessionId, c.StudentId, ct);
        if (existing is null)
            await store.AddRecordAsync(new AttendanceRecord(c.SessionId, c.StudentId, c.Status, AttendanceSource.Manual, DateTimeOffset.UtcNow), ct);
        else
            existing.Change(c.Status, AttendanceSource.Manual);
        await store.SaveChangesAsync(ct);
    }
}

public sealed record AttendanceMark(Guid StudentId, AttendanceStatus Status);
public sealed record SaveAttendanceRegisterCommand(Guid SessionId, IReadOnlyList<AttendanceMark>? Marks) : IRequest;

public sealed class SaveAttendanceRegisterHandler(IAttendanceStore store)
    : IRequestHandler<SaveAttendanceRegisterCommand>
{
    public async Task Handle(SaveAttendanceRegisterCommand command, CancellationToken ct)
    {
        if (command.SessionId == Guid.Empty)
            throw new AttendanceInputException("sessionId", "Session is required.");
        if (command.Marks is null || command.Marks.Count == 0)
            throw new AttendanceInputException("marks", "At least one attendance mark is required.");
        if (command.Marks.GroupBy(mark => mark.StudentId).Any(group => group.Count() > 1))
            throw new AttendanceInputException("marks", "Each student may be marked only once per submission.");

        var session = await store.GetSessionAsync(command.SessionId, ct)
            ?? throw new AttendanceNotFoundException("Session was not found.");

        foreach (var mark in command.Marks)
        {
            if (mark.StudentId == Guid.Empty)
                throw new AttendanceInputException("studentId", "Student is required.");
            AttendanceInput.ValidateStatus(mark.Status);
            await AttendanceInput.EnsureStudentBelongsToSessionAsync(store, session, mark.StudentId, ct);
        }

        foreach (var mark in command.Marks)
        {
            var existing = await store.GetRecordAsync(session.Id, mark.StudentId, ct);
            if (existing is not null)
                existing.Change(mark.Status, AttendanceSource.Manual);
            else
                await store.AddRecordAsync(new AttendanceRecord(
                    session.Id,
                    mark.StudentId,
                    mark.Status,
                    AttendanceSource.Manual,
                    DateTimeOffset.UtcNow), ct);
        }

        await store.SaveChangesAsync(ct);
    }
}

public sealed record GetSessionRegisterQuery(Guid SessionId) : IRequest<AttendanceRegisterResponse>;

public sealed class GetSessionRegisterHandler(IAttendanceStore store)
    : IRequestHandler<GetSessionRegisterQuery, AttendanceRegisterResponse>
{
    public async Task<AttendanceRegisterResponse> Handle(GetSessionRegisterQuery query, CancellationToken ct)
    {
        if (query.SessionId == Guid.Empty)
            throw new AttendanceInputException("sessionId", "Session is required.");

        var session = await store.GetSessionAsync(query.SessionId, ct)
            ?? throw new AttendanceNotFoundException("Session was not found.");
        var records = (await store.ListRecordsAsync(session.Id, ct))
            .ToDictionary(record => record.StudentId);
        var students = await store.ListStudentsByClassLevelAsync(session.ClassLevel, session.BatchId, ct);

        var rows = students
            .Where(student => student.IsActive || records.ContainsKey(student.StudentId))
            .Select(student =>
            {
                records.TryGetValue(student.StudentId, out var record);
                return new AttendanceRegisterRow(
                    student.StudentId,
                    student.StudentNo,
                    student.FullName,
                    record?.Status.ToString(),
                    record?.Source.ToString(),
                    record?.MarkedAt);
            })
            .ToDictionary(row => row.StudentId);

        // A learner can change class or become inactive after a session. Preserve their
        // existing historical mark even when they no longer belong to today's roster.
        foreach (var record in records.Values.Where(record => !rows.ContainsKey(record.StudentId)))
        {
            var student = await store.GetStudentRefAsync(record.StudentId, ct);
            rows[record.StudentId] = new AttendanceRegisterRow(
                record.StudentId,
                student?.StudentNo,
                student?.FullName ?? $"Student {record.StudentId}",
                record.Status.ToString(),
                record.Source.ToString(),
                record.MarkedAt);
        }

        var orderedRows = rows.Values
            .OrderBy(row => row.FullName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.StudentId)
            .ToArray();

        return new AttendanceRegisterResponse(AttendanceSessionResponse.From(session), orderedRows);
    }
}

// ---- Student directory and monthly history ----
public sealed record SearchAttendanceStudentsQuery(
    string? Search = null,
    int? ClassLevel = null,
    Guid? BatchId = null,
    int? Limit = null) : IRequest<IReadOnlyList<AttendanceStudentResponse>>;

public sealed class SearchAttendanceStudentsHandler(IAttendanceStore store)
    : IRequestHandler<SearchAttendanceStudentsQuery, IReadOnlyList<AttendanceStudentResponse>>
{
    public async Task<IReadOnlyList<AttendanceStudentResponse>> Handle(
        SearchAttendanceStudentsQuery query,
        CancellationToken ct)
    {
        var input = AttendanceInput.ValidateStudentSearch(query.Search, query.ClassLevel, query.BatchId, query.Limit);
        return (await store.SearchStudentsAsync(input.Search, input.ClassLevel, input.BatchId, input.Limit, ct))
            .Select(student => new AttendanceStudentResponse(
                student.StudentId,
                student.FullName,
                student.ClassLevel,
                student.IsActive,
                student.BatchId,
                student.BatchName,
                student.StudentNo))
            .ToArray();
    }
}

public sealed record GetStudentMonthlyAttendanceQuery(Guid StudentId, string? Month)
    : IRequest<StudentMonthlyAttendanceResponse>;

public sealed class GetStudentMonthlyAttendanceHandler(IAttendanceStore store)
    : IRequestHandler<GetStudentMonthlyAttendanceQuery, StudentMonthlyAttendanceResponse>
{
    public async Task<StudentMonthlyAttendanceResponse> Handle(
        GetStudentMonthlyAttendanceQuery query,
        CancellationToken ct)
    {
        if (query.StudentId == Guid.Empty)
            throw new AttendanceInputException("studentId", "Student is required.");

        var month = AttendanceInput.ValidateReportMonth(query.Month);
        var student = await store.GetStudentRefAsync(query.StudentId, ct)
            ?? throw new AttendanceNotFoundException("Student was not found.");
        var attendance = await store.ListStudentAttendanceSessionsAsync(
            student.StudentId,
            student.ClassLevel,
            student.BatchId,
            month.StartsAt,
            month.EndsAt,
            ct);
        var entries = attendance
            .Select(item => new MonthlyAttendanceEntry(
                item.Session.Id,
                item.Session.SessionKind,
                item.Session.SubjectName,
                item.Session.RoomCode,
                item.Session.StartsAt,
                item.Session.EndsAt,
                item.Record?.Status.ToString(),
                item.Record?.Source.ToString(),
                item.Record?.MarkedAt))
            .ToArray();
        var presentCount = entries.Count(entry => entry.Status == nameof(AttendanceStatus.Present));
        var lateCount = entries.Count(entry => entry.Status == nameof(AttendanceStatus.Late));
        var absentCount = entries.Count(entry => entry.Status == nameof(AttendanceStatus.Absent));
        var excusedCount = entries.Count(entry => entry.Status == nameof(AttendanceStatus.Excused));
        var markedSessions = presentCount + lateCount + absentCount + excusedCount;
        var totalSessions = entries.Length;
        var attendancePercentage = totalSessions == 0
            ? 0m
            : decimal.Round((presentCount + lateCount) * 100m / totalSessions, 1, MidpointRounding.AwayFromZero);

        return new StudentMonthlyAttendanceResponse(
            student.StudentId,
            student.FullName,
            student.ClassLevel,
            student.IsActive,
            month.Value,
            totalSessions,
            markedSessions,
            presentCount,
            lateCount,
            absentCount,
            excusedCount,
            totalSessions - markedSessions,
            attendancePercentage,
            entries);
    }
}

// ---- Device punch -> subject-wise attendance ----
public record RecordDevicePunchCommand(string DeviceUserId, string RoomCode, DateTimeOffset PunchedAt, string DeviceSerial) : IRequest<bool>;

public class RecordDevicePunchHandler(IAttendanceStore store, IEventBus bus) : IRequestHandler<RecordDevicePunchCommand, bool>
{
    public async Task<bool> Handle(RecordDevicePunchCommand c, CancellationToken ct)
    {
        var student = await store.FindStudentByDeviceUserIdAsync(c.DeviceUserId, ct);
        if (student is null || !student.IsActive) return false;               // unknown or inactive card/finger

        // The punch's room + time + the student's class decide WHICH SUBJECT session this belongs to.
        var session = await store.FindOpenSessionAsync(
            student.ClassLevel,
            student.BatchId,
            c.RoomCode,
            c.PunchedAt,
            ct);
        if (session is null || !session.AcceptsPunchAt(c.PunchedAt)) return false;

        if (await store.GetRecordAsync(session.Id, student.StudentId, ct) is not null) return false; // first punch wins

        var status = session.StatusFor(c.PunchedAt);
        await store.AddRecordAsync(new AttendanceRecord(session.Id, student.StudentId, status, AttendanceSource.Device, c.PunchedAt, c.DeviceSerial), ct);
        await store.SaveChangesAsync(ct);
        await bus.PublishAsync(new AttendanceMarked(session.Id, student.StudentId, status.ToString(), c.PunchedAt), ct); // -> notifications to guardians
        return true;
    }
}

// ---- Student read-model sync ----
public record UpsertStudentRefCommand(
    Guid StudentId,
    string FullName,
    int ClassLevel,
    string? DeviceUserId,
    bool IsActive = true,
    Guid? BatchId = null,
    string? BatchName = null,
    string? StudentNo = null) : IRequest;

public class UpsertStudentRefHandler(IAttendanceStore store) : IRequestHandler<UpsertStudentRefCommand>
{
    public async Task Handle(UpsertStudentRefCommand c, CancellationToken ct)
    {
        await store.UpsertStudentAsync(new StudentRef
        {
            StudentId = c.StudentId,
            StudentNo = c.StudentNo,
            FullName = c.FullName,
            ClassLevel = c.ClassLevel,
            DeviceUserId = c.DeviceUserId,
            IsActive = c.IsActive,
            BatchId = c.BatchId,
            BatchName = c.BatchName,
        }, ct);
        await store.SaveChangesAsync(ct);
    }
}

// ---- Query ----
public record AttendanceRow(Guid StudentId, string Status, string Source, DateTimeOffset MarkedAt);
public record GetSessionAttendanceQuery(Guid SessionId) : IRequest<IReadOnlyList<AttendanceRow>>;

public class GetSessionAttendanceHandler(IAttendanceStore store) : IRequestHandler<GetSessionAttendanceQuery, IReadOnlyList<AttendanceRow>>
{
    public async Task<IReadOnlyList<AttendanceRow>> Handle(GetSessionAttendanceQuery q, CancellationToken ct)
    {
        if (q.SessionId == Guid.Empty)
            throw new AttendanceInputException("sessionId", "Session is required.");
        _ = await store.GetSessionAsync(q.SessionId, ct)
            ?? throw new AttendanceNotFoundException("Session was not found.");

        return (await store.ListRecordsAsync(q.SessionId, ct))
            .Select(r => new AttendanceRow(r.StudentId, r.Status.ToString(), r.Source.ToString(), r.MarkedAt)).ToList();
    }
}

internal sealed record ValidatedSessionInput(
    int ClassLevel,
    Guid SubjectId,
    string SubjectName,
    string RoomCode,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    Guid? BatchId,
    string? BatchName);

internal sealed record ValidatedBatchSessionInput(
    int ClassLevel,
    Guid BatchId,
    string BatchName,
    string RoomCode,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt);

internal sealed record ValidatedStudentSearch(
    string? Search,
    int? ClassLevel,
    Guid? BatchId,
    int Limit);

internal sealed record ValidatedSessionFilter(
    DateTimeOffset? StartsFrom,
    DateTimeOffset? StartsTo);

internal sealed record ValidatedReportMonth(
    string Value,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt);

internal static class AttendanceInput
{
    public static ValidatedSessionInput ValidateSession(CreateSessionCommand command)
    {
        ValidateClassLevel(command.ClassLevel);
        if (command.SubjectId == Guid.Empty)
            throw new AttendanceInputException("subjectId", "Subject is required.");
        if (command.EndsAt <= command.StartsAt)
            throw new AttendanceInputException("endsAt", "Session end time must be after the start time.");

        var batch = ValidateBatch(command.BatchId, command.BatchName);
        return new ValidatedSessionInput(
            command.ClassLevel,
            command.SubjectId,
            NormalizeRequired(command.SubjectName, "subjectName", "Subject name", 200),
            NormalizeRequired(command.RoomCode, "roomCode", "Room", 60),
            command.StartsAt,
            command.EndsAt,
            batch.BatchId,
            batch.BatchName);
    }

    public static ValidatedBatchSessionInput ValidateBatchSession(CreateBatchAttendanceSessionCommand command)
    {
        ValidateClassLevel(command.ClassLevel);
        if (command.EndsAt <= command.StartsAt)
            throw new AttendanceInputException("endsAt", "Session end time must be after the start time.");

        var batch = ValidateBatch(command.BatchId, command.BatchName);
        if (batch.BatchId is null || batch.BatchName is null)
            throw new AttendanceInputException("batchId", "A batch is required for batch-wide attendance.");

        return new ValidatedBatchSessionInput(
            command.ClassLevel,
            batch.BatchId.Value,
            batch.BatchName,
            NormalizeRequired(command.RoomCode, "roomCode", "Room", 60),
            command.StartsAt,
            command.EndsAt);
    }

    public static ValidatedSessionFilter ValidateSessionFilter(
        int? classLevel,
        DateTimeOffset? startsFrom,
        DateTimeOffset? startsTo,
        Guid? batchId)
    {
        if (classLevel is not null)
            ValidateClassLevel(classLevel.Value);
        if (batchId == Guid.Empty)
            throw new AttendanceInputException("batchId", "Batch is invalid.");

        if (startsFrom is null && startsTo is null)
            return new ValidatedSessionFilter(null, null);
        if (startsFrom is null || startsTo is null)
            throw new AttendanceInputException("dateRange", "Both session start range values are required.");

        // PostgreSQL's timestamp-with-time-zone mapping requires UTC DateTimeOffset
        // values. Browser clients send UTC ISO strings, but normalizing here also
        // supports valid API callers using a Bangladesh (+06:00) offset.
        var normalizedStartsFrom = startsFrom.Value.ToUniversalTime();
        var normalizedStartsTo = startsTo.Value.ToUniversalTime();
        if (normalizedStartsTo <= normalizedStartsFrom)
            throw new AttendanceInputException("startsTo", "Session end range must be after the start range.");
        if (normalizedStartsTo - normalizedStartsFrom > TimeSpan.FromDays(31))
            throw new AttendanceInputException("dateRange", "A session list range may not exceed 31 days.");

        return new ValidatedSessionFilter(normalizedStartsFrom, normalizedStartsTo);
    }

    public static ValidatedStudentSearch ValidateStudentSearch(
        string? search,
        int? classLevel,
        Guid? batchId,
        int? limit)
    {
        if (classLevel is not null)
            ValidateClassLevel(classLevel.Value);
        if (batchId == Guid.Empty)
            throw new AttendanceInputException("batchId", "Batch is invalid.");

        var normalizedSearch = NormalizeOptional(search, "search", "Search text", 100);
        var selectedLimit = limit ?? 25;
        if (selectedLimit is < 1 or > 50)
            throw new AttendanceInputException("limit", "Student result limit must be between 1 and 50.");

        return new ValidatedStudentSearch(normalizedSearch, classLevel, batchId, selectedLimit);
    }

    public static ValidatedReportMonth ValidateReportMonth(string? month)
    {
        if (string.IsNullOrWhiteSpace(month)
            || !DateTime.TryParseExact(
                month.Trim(),
                "yyyy-MM",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsed)
            || parsed.Year is < 2000 or > 2100)
        {
            throw new AttendanceInputException("month", "Month must use YYYY-MM format.");
        }

        // Attendance is operated on the Bangladesh business calendar. Define the
        // boundary at UTC+06:00, then convert it to UTC before using it with
        // PostgreSQL's timestamp-with-time-zone columns (Npgsql requires UTC offsets).
        var businessMonthStart = new DateTimeOffset(parsed.Year, parsed.Month, 1, 0, 0, 0, TimeSpan.FromHours(6));
        return new ValidatedReportMonth(
            businessMonthStart.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            businessMonthStart.ToUniversalTime(),
            businessMonthStart.AddMonths(1).ToUniversalTime());
    }

    public static void ValidateStatus(AttendanceStatus status)
    {
        if (!Enum.IsDefined(status))
            throw new AttendanceInputException("status", "Attendance status is invalid.");
    }

    public static async Task EnsureStudentBelongsToSessionAsync(
        IAttendanceStore store,
        ClassSession session,
        Guid studentId,
        CancellationToken ct)
    {
        var student = await store.GetStudentRefAsync(studentId, ct);
        if (student is null
            || !student.IsActive
            || student.ClassLevel != session.ClassLevel
            || (session.BatchId is not null && student.BatchId != session.BatchId))
        {
            throw new AttendanceInputException(
                "studentId",
                "Student must be active and belong to the session's class and batch.");
        }
    }

    private static ValidatedBatchInput ValidateBatch(Guid? batchId, string? batchName)
    {
        if (batchId == Guid.Empty)
            throw new AttendanceInputException("batchId", "Batch is invalid.");

        var normalizedName = NormalizeOptional(batchName, "batchName", "Batch name", 100);
        if (batchId is null)
        {
            if (normalizedName is not null)
                throw new AttendanceInputException("batchId", "Select a batch for the supplied batch name.");

            return new ValidatedBatchInput(null, null);
        }

        if (normalizedName is null)
            throw new AttendanceInputException("batchName", "Batch name is required when a batch is selected.");

        return new ValidatedBatchInput(batchId, normalizedName);
    }

    private static void ValidateClassLevel(int classLevel)
    {
        if (classLevel is < 1 or > 12)
            throw new AttendanceInputException("classLevel", "Class level must be between 1 and 12.");
    }

    private static string NormalizeRequired(string? value, string field, string displayName, int maximumLength)
    {
        var parts = value?.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var normalized = parts is { Length: > 0 } ? string.Join(' ', parts) : null;
        if (string.IsNullOrEmpty(normalized))
            throw new AttendanceInputException(field, $"{displayName} is required.");
        if (normalized.Length > maximumLength)
            throw new AttendanceInputException(field, $"{displayName} must be {maximumLength} characters or fewer.");

        return normalized;
    }

    private static string? NormalizeOptional(string? value, string field, string displayName, int maximumLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var normalized = string.Join(
            ' ',
            value.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (normalized.Length > maximumLength)
            throw new AttendanceInputException(field, $"{displayName} must be {maximumLength} characters or fewer.");

        return normalized;
    }
}

internal sealed record ValidatedBatchInput(Guid? BatchId, string? BatchName);
