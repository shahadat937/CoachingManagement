using Coaching.Accounts.Domain;
using MediatR;

namespace Coaching.Accounts.Application.Features;

public sealed class TeacherClassForbiddenException() : Exception("You can manage teacher classes only for batches you coordinate.");
public sealed record TeacherClassRow(Guid Id, DateTimeOffset CreatedAt, Guid TeacherId, string TeacherNo, string TeacherName,
    int ClassLevel, string ClassName, Guid BatchId, string BatchName, Guid SubjectId, string SubjectName,
    DateOnly ClassDate, TimeOnly StartsAt, TimeOnly EndsAt, string Status, TimeOnly? ArrivalTime, bool IsCompleted,
    DateTimeOffset? MarkedAt, Guid? MarkedById, string? MarkedByName, DateTimeOffset? VerifiedAt, Guid? VerifiedById,
    string? VerifiedByName, Guid CreatedById, string CreatedByName, string? Notes, string? ReopenReason,
    DateTimeOffset? ReopenedAt, Guid? ReopenedById, string? ReopenedByName, int Revision, Guid? PayrollId, bool IsPayrollLocked);
public sealed record TeacherClassSummary(int TotalClasses, int PendingCount, int PresentCount, int LateCount,
    int AbsentCount, int CancelledCount, int VerifiedCompletedCount, int PayrollLockedCount);
public sealed record TeacherClassPage(IReadOnlyList<TeacherClassRow> Items, int TotalCount, int Page, int PageSize,
    int TotalPages, TeacherClassSummary Summary);
public sealed record TeacherRegisterTeacherAssignments(Guid TeacherId, IReadOnlyList<TeacherAssignmentClass> Assignments);

public sealed record GetTeacherRegisterOptionsQuery(TeacherClassActor Actor) : IRequest<TeacherRegisterOptions>;
public sealed class GetTeacherRegisterOptionsHandler(ITeacherClassAcademicDirectory directory)
    : IRequestHandler<GetTeacherRegisterOptionsQuery, TeacherRegisterOptions>
{
    public async Task<TeacherRegisterOptions> Handle(GetTeacherRegisterOptionsQuery query, CancellationToken ct)
    {
        TeacherClassRules.Actor(query.Actor);
        var options = TeacherClassRules.Options(await directory.GetOptionsAsync(ct));
        if (query.Actor.IsManager) return options;
        var batches = options.Batches.Where(item => item.CoordinatorUserId == query.Actor.UserId).ToArray();
        var levels = batches.Select(item => item.ClassLevel).ToHashSet();
        return new(options.Classes.Where(item => levels.Contains(item.ClassLevel)).ToArray(), batches,
            options.Subjects.Where(item => levels.Contains(item.ClassLevel)).ToArray());
    }
}

public sealed record SearchTeacherRegisterTeachersQuery(string? Search, TeacherClassActor Actor) : IRequest<IReadOnlyList<TeacherClassReference>>;
public sealed class SearchTeacherRegisterTeachersHandler(ITeacherClassStore store)
    : IRequestHandler<SearchTeacherRegisterTeachersQuery, IReadOnlyList<TeacherClassReference>>
{
    public Task<IReadOnlyList<TeacherClassReference>> Handle(SearchTeacherRegisterTeachersQuery query, CancellationToken ct)
    {
        TeacherClassRules.Actor(query.Actor);
        var search = FinanceInput.OptionalText(query.Search, 100, "search");
        if (search is { Length: < 2 }) throw new FinanceInputException("search", "Enter at least two characters to search teachers.");
        return store.TeachersAsync(search, ct);
    }
}

public sealed record GetTeacherRegisterAssignmentsQuery(Guid TeacherId, TeacherClassActor Actor) : IRequest<TeacherRegisterTeacherAssignments>;
public sealed class GetTeacherRegisterAssignmentsHandler(ITeacherAssignmentStore assignments, ITeacherClassAcademicDirectory directory)
    : IRequestHandler<GetTeacherRegisterAssignmentsQuery, TeacherRegisterTeacherAssignments>
{
    public async Task<TeacherRegisterTeacherAssignments> Handle(GetTeacherRegisterAssignmentsQuery query, CancellationToken ct)
    {
        TeacherClassRules.Actor(query.Actor); StaffInput.Id(query.TeacherId, "teacherId");
        var data = await assignments.ReadAsync(query.TeacherId, ct) ?? throw new FinanceNotFoundException("Teacher was not found.");
        if (data.Staff.StaffType != "Teacher") throw new FinanceInputException("teacherId", "Select a teacher.");
        var allowed = await TeacherClassRules.AllowedBatchesAsync(query.Actor, directory, ct);
        var groups = data.Assignments.Select(item => new TeacherAssignmentClass(item.ClassLevel, item.ClassName,
            item.Batches.Where(batch => allowed is null || allowed.Contains(batch.BatchId))
                .OrderBy(batch => batch.BatchName).Select(batch => new TeacherAssignmentBatch(batch.BatchId, batch.BatchName)).ToArray()))
            .Where(item => query.Actor.IsManager || item.Batches.Count > 0).OrderBy(item => item.ClassLevel).ToArray();
        return new(query.TeacherId, groups);
    }
}

public sealed record ListTeacherClassesQuery(string? Month, Guid? TeacherId, Guid? BatchId, string? Status,
    int Page, int PageSize, TeacherClassActor Actor) : IRequest<TeacherClassPage>;
public sealed class ListTeacherClassesHandler(ITeacherClassStore store, ITeacherClassAcademicDirectory directory, TimeProvider clock)
    : IRequestHandler<ListTeacherClassesQuery, TeacherClassPage>
{
    public async Task<TeacherClassPage> Handle(ListTeacherClassesQuery query, CancellationToken ct)
    {
        TeacherClassRules.Actor(query.Actor);
        var month = query.Month is null ? StaffReports.MonthOf(clock.GetUtcNow()) : StaffInput.Month(query.Month);
        if (query.TeacherId == Guid.Empty || query.BatchId == Guid.Empty) throw new FinanceInputException("filter", "Select valid teacher and batch filters.");
        if (query.Page is < 1 or > 1000000 || query.PageSize is < 1 or > 100)
            throw new FinanceInputException("page", "Use a valid page and a page size between 1 and 100.");
        var status = string.IsNullOrWhiteSpace(query.Status) ? null : TeacherClassRules.Status(query.Status);
        var allowed = await TeacherClassRules.AllowedBatchesAsync(query.Actor, directory, ct);
        if (query.BatchId is { } batch && allowed is not null && !allowed.Contains(batch)) throw new TeacherClassForbiddenException();
        var data = await store.ListAsync(new(month, query.TeacherId, query.BatchId, status, query.Page, query.PageSize), allowed, ct);
        return new(data.Items.Select(TeacherClassRules.Row).ToArray(), data.TotalCount, query.Page, query.PageSize,
            (int)Math.Ceiling(data.TotalCount / (double)query.PageSize), new(data.TotalCount, data.PendingCount,
                data.PresentCount, data.LateCount, data.AbsentCount, data.CancelledCount, data.VerifiedCompletedCount, data.PayrollLockedCount));
    }
}

public sealed record GetTeacherClassQuery(Guid Id, TeacherClassActor Actor) : IRequest<TeacherClassRow>;
public sealed class GetTeacherClassHandler(ITeacherClassStore store, ITeacherClassAcademicDirectory directory)
    : IRequestHandler<GetTeacherClassQuery, TeacherClassRow>
{
    public async Task<TeacherClassRow> Handle(GetTeacherClassQuery query, CancellationToken ct)
    {
        TeacherClassRules.Actor(query.Actor); StaffInput.Id(query.Id, "classId");
        var data = await store.GetAsync(query.Id, ct) ?? throw new FinanceNotFoundException("Teacher class was not found.");
        await TeacherClassRules.AuthorizeAsync(data.Session.BatchId, query.Actor, directory, ct);
        return TeacherClassRules.Row(data);
    }
}

public sealed record CreateTeacherClassCommand(Guid RequestId, Guid TeacherId, int ClassLevel, Guid BatchId, Guid SubjectId,
    DateOnly ClassDate, TimeOnly StartsAt, TimeOnly EndsAt, string? Notes, TeacherClassActor Actor) : IRequest<TeacherClassRow>;
public sealed class CreateTeacherClassHandler(ITeacherClassStore store, IStaffStore staffStore, ITeacherAssignmentStore assignments,
    ITeacherClassAcademicDirectory directory, TimeProvider clock) : IRequestHandler<CreateTeacherClassCommand, TeacherClassRow>
{
    public async Task<TeacherClassRow> Handle(CreateTeacherClassCommand command, CancellationToken ct)
    {
        TeacherClassRules.Actor(command.Actor); StaffInput.Id(command.RequestId, "requestId");
        StaffInput.Id(command.TeacherId, "teacherId"); StaffInput.Id(command.BatchId, "batchId"); StaffInput.Id(command.SubjectId, "subjectId");
        FinanceInput.Date(command.ClassDate, "classDate");
        var notes = FinanceInput.OptionalText(command.Notes, 500, "notes");
        if (command.ClassLevel < 1 || command.EndsAt <= command.StartsAt || command.StartsAt.Ticks % TimeSpan.TicksPerMinute != 0 || command.EndsAt.Ticks % TimeSpan.TicksPerMinute != 0
            || command.ClassDate > FinanceReports.Today(clock).AddDays(366))
            throw new FinanceInputException("schedule", "Select a valid class, date and a start/end time within one day, at minute precision.");
        var existing = await store.ByRequestIdAsync(command.RequestId, ct);
        if (existing is not null) return await ReplayAsync(existing, command, notes, ct);
        var staff = await staffStore.GetStaffForUpdateAsync(command.TeacherId, ct) ?? throw new FinanceNotFoundException("Teacher was not found.");
        existing = await store.ByRequestIdAsync(command.RequestId, ct);
        if (existing is not null) return await ReplayAsync(existing, command, notes, ct);
        try
        {
            if (staff.StaffType != "Teacher" || !staff.IsActive) throw new FinanceInputException("teacherId", "Select an active teacher.");
            if (command.ClassDate < staff.JoinedOn) throw new FinanceInputException("classDate", "The class date cannot precede the teacher's joining date.");
            await TeacherClassRules.UnlockedAsync(store, staff.Id, command.ClassDate, ct);
            var options = TeacherClassRules.Options(await directory.GetOptionsAsync(ct));
            var academicClass = options.Classes.SingleOrDefault(item => item.ClassLevel == command.ClassLevel)
                ?? throw new FinanceInputException("classLevel", "Select an existing class level.");
            var batch = options.Batches.SingleOrDefault(item => item.Id == command.BatchId && item.ClassLevel == command.ClassLevel)
                ?? throw new FinanceInputException("batchId", "Select a batch belonging to the class level.");
            var subject = options.Subjects.SingleOrDefault(item => item.Id == command.SubjectId && item.ClassLevel == command.ClassLevel)
                ?? throw new FinanceInputException("subjectId", "Select a subject belonging to the class level.");
            if (!command.Actor.IsManager && batch.CoordinatorUserId != command.Actor.UserId) throw new TeacherClassForbiddenException();
            var assignment = await assignments.ReadAsync(staff.Id, ct);
            if (assignment is null || !assignment.Assignments.Any(item => item.ClassLevel == command.ClassLevel && item.Batches.Any(link => link.BatchId == batch.Id)))
                throw new FinanceInputException("batchId", "Assign this teacher to the specific batch before scheduling the class.");
            if (await store.OverlapsAsync(staff.Id, command.ClassDate, command.StartsAt, command.EndsAt, null, ct))
                throw new FinanceConflictException("This teacher already has an overlapping class.");
            var session = new TeacherClassSession
            {
                RequestId = command.RequestId, TeacherId = staff.Id, TeacherNo = staff.StaffNo, TeacherName = staff.FullName,
                ClassLevel = academicClass.ClassLevel, ClassName = academicClass.Name, BatchId = batch.Id, BatchName = batch.Name,
                SubjectId = subject.Id, SubjectName = subject.Name, ClassDate = command.ClassDate, StartsAt = command.StartsAt,
                EndsAt = command.EndsAt, Notes = notes, OriginalNotes = notes, CreatedById = command.Actor.UserId, CreatedByName = command.Actor.Name,
            };
            await store.AddAsync(session, ct); staff.Revision++;
            await staffStore.SaveChangesAsync(ct);
            return await TeacherClassRules.ReadAsync(store, session.Id, ct);
        }
        catch (FinanceConflictException)
        {
            // Another identical request can commit during validation, making its
            // class appear as an overlap (or its month become payroll-locked).
            // Resolve the request key before returning any resulting conflict.
            staffStore.ClearChanges(); var concurrent = await store.ByRequestIdAsync(command.RequestId, ct);
            if (concurrent is null) throw;
            return await ReplayAsync(concurrent, command, notes, ct);
        }
    }

    private async Task<TeacherClassRow> ReplayAsync(TeacherClassSession existing, CreateTeacherClassCommand command, string? notes, CancellationToken ct)
    {
        await TeacherClassRules.AuthorizeAsync(existing.BatchId, command.Actor, directory, ct);
        if (existing.TeacherId != command.TeacherId || existing.ClassLevel != command.ClassLevel || existing.BatchId != command.BatchId
            || existing.SubjectId != command.SubjectId || existing.ClassDate != command.ClassDate || existing.StartsAt != command.StartsAt
            || existing.EndsAt != command.EndsAt || existing.OriginalNotes != notes)
            throw new FinanceConflictException("This request ID was already used for a different teacher class.");
        return await TeacherClassRules.ReadAsync(store, existing.Id, ct);
    }
}

public sealed record MarkTeacherClassCommand(Guid Id, int Revision, string? Status, TimeOnly? ArrivalTime, string? Notes,
    TeacherClassActor Actor) : IRequest<TeacherClassRow>;
public sealed class MarkTeacherClassHandler(ITeacherClassStore store, IStaffStore staffStore, ITeacherClassAcademicDirectory directory, TimeProvider clock)
    : IRequestHandler<MarkTeacherClassCommand, TeacherClassRow>
{
    public async Task<TeacherClassRow> Handle(MarkTeacherClassCommand command, CancellationToken ct)
    {
        var (session, staff) = await TeacherClassRules.MutationAsync(command.Id, command.Revision, command.Actor, store, staffStore, directory, ct);
        var status = TeacherClassRules.Status(command.Status); var now = clock.GetUtcNow();
        var notes = FinanceInput.OptionalText(command.Notes, 500, "notes");
        if (session.IsCompleted) throw new FinanceConflictException("Reopen this confirmed class before changing attendance.");
        if (status is "Present" or "Late" or "Absent" && session.ClassDate > FinanceReports.Today(clock))
            throw new FinanceInputException("status", "Attendance cannot be recorded for a future class date.");
        if (status == "Absent" && TeacherClassRules.Instant(session.ClassDate, session.EndsAt) > now)
            throw new FinanceInputException("status", "Wait until the class ends before marking absent.");
        if (command.ArrivalTime is { } arrival && (status is not ("Present" or "Late") || arrival.Ticks % TimeSpan.TicksPerMinute != 0
            || TeacherClassRules.Instant(session.ClassDate, arrival) > now || arrival > session.EndsAt))
            throw new FinanceInputException("arrivalTime", "Arrival time must be at minute precision, no later than now or the class end, and only supplied for present/late attendance.");
        if (session.Status == "Cancelled" && status != "Cancelled"
            && await store.OverlapsAsync(staff.Id, session.ClassDate, session.StartsAt, session.EndsAt, session.Id, ct))
            throw new FinanceConflictException("This cancelled class cannot be restored because the teacher now has an overlapping class.");
        session.Status = status; session.ArrivalTime = command.ArrivalTime; session.Notes = notes;
        session.MarkedAt = now; session.MarkedById = command.Actor.UserId; session.MarkedByName = command.Actor.Name;
        session.Revision++; staff.Revision++; await staffStore.SaveChangesAsync(ct);
        return await TeacherClassRules.ReadAsync(store, session.Id, ct);
    }
}

public sealed record ConfirmTeacherClassCommand(Guid Id, int Revision, TeacherClassActor Actor) : IRequest<TeacherClassRow>;
public sealed class ConfirmTeacherClassHandler(ITeacherClassStore store, IStaffStore staffStore, ITeacherClassAcademicDirectory directory, TimeProvider clock)
    : IRequestHandler<ConfirmTeacherClassCommand, TeacherClassRow>
{
    public async Task<TeacherClassRow> Handle(ConfirmTeacherClassCommand command, CancellationToken ct)
    {
        var (session, staff) = await TeacherClassRules.MutationAsync(command.Id, command.Revision, command.Actor, store, staffStore, directory, ct);
        if (session.Status is not ("Present" or "Late") || TeacherClassRules.Instant(session.ClassDate, session.EndsAt) > clock.GetUtcNow())
            throw new FinanceInputException("classId", "Only a present or late class that has ended can be confirmed as completed.");
        if (!session.IsCompleted)
        {
            session.IsCompleted = true; session.VerifiedAt = clock.GetUtcNow(); session.VerifiedById = command.Actor.UserId;
            session.VerifiedByName = command.Actor.Name; session.Revision++; staff.Revision++; await staffStore.SaveChangesAsync(ct);
        }
        return await TeacherClassRules.ReadAsync(store, session.Id, ct);
    }
}

public sealed record ReopenTeacherClassCommand(Guid Id, int Revision, string? Reason, TeacherClassActor Actor) : IRequest<TeacherClassRow>;
public sealed class ReopenTeacherClassHandler(ITeacherClassStore store, IStaffStore staffStore, ITeacherClassAcademicDirectory directory, TimeProvider clock)
    : IRequestHandler<ReopenTeacherClassCommand, TeacherClassRow>
{
    public async Task<TeacherClassRow> Handle(ReopenTeacherClassCommand command, CancellationToken ct)
    {
        var reason = FinanceInput.RequiredText(command.Reason, 2, 500, "reason");
        var (session, staff) = await TeacherClassRules.MutationAsync(command.Id, command.Revision, command.Actor, store, staffStore, directory, ct);
        if (!session.IsCompleted) throw new FinanceConflictException("Only confirmed classes need reopening.");
        session.IsCompleted = false; session.VerifiedAt = null; session.VerifiedById = null; session.VerifiedByName = null;
        session.ReopenReason = reason; session.ReopenedAt = clock.GetUtcNow(); session.ReopenedById = command.Actor.UserId;
        session.ReopenedByName = command.Actor.Name; session.Revision++; staff.Revision++; await staffStore.SaveChangesAsync(ct);
        return await TeacherClassRules.ReadAsync(store, session.Id, ct);
    }
}

public static class TeacherClassRules
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Dhaka");
    public static DateTimeOffset Instant(DateOnly date, TimeOnly time)
    {
        var local = date.ToDateTime(time, DateTimeKind.Unspecified);
        return new(local, Zone.GetUtcOffset(local));
    }
    public static void Actor(TeacherClassActor actor)
    {
        if (actor is null || actor.UserId == Guid.Empty || string.IsNullOrWhiteSpace(actor.Name) || actor.Name.Length > 256)
            throw new TeacherClassForbiddenException();
    }
    public static string Status(string? value) => StaffInput.Choice(value, ["Scheduled", "Present", "Late", "Absent", "Cancelled"], "status")!;
    public static TeacherRegisterOptions Options(TeacherRegisterOptions? options)
    {
        if (options?.Classes is null || options.Batches is null || options.Subjects is null
            || options.Classes.Any(item => item is null || item.ClassLevel < 1 || string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 100)
            || options.Batches.Any(item => item is null || item.Id == Guid.Empty || string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 100)
            || options.Subjects.Any(item => item is null || item.Id == Guid.Empty || string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 120)
            || options.Classes.Select(item => item.ClassLevel).Distinct().Count() != options.Classes.Count
            || options.Batches.Select(item => item.Id).Distinct().Count() != options.Batches.Count
            || options.Subjects.Select(item => item.Id).Distinct().Count() != options.Subjects.Count)
            throw new FinanceDependencyException("Academic returned invalid teacher class options.");
        var levels = options.Classes.Select(item => item.ClassLevel).ToHashSet();
        if (options.Batches.Any(item => !levels.Contains(item.ClassLevel)) || options.Subjects.Any(item => !levels.Contains(item.ClassLevel)))
            throw new FinanceDependencyException("Academic returned invalid teacher class options.");
        return options;
    }
    public static async Task<IReadOnlyList<Guid>?> AllowedBatchesAsync(TeacherClassActor actor, ITeacherClassAcademicDirectory directory, CancellationToken ct) =>
        actor.IsManager ? null : Options(await directory.GetOptionsAsync(ct)).Batches.Where(item => item.CoordinatorUserId == actor.UserId).Select(item => item.Id).ToArray();
    public static async Task AuthorizeAsync(Guid batchId, TeacherClassActor actor, ITeacherClassAcademicDirectory directory, CancellationToken ct)
    {
        Actor(actor);
        var allowed = await AllowedBatchesAsync(actor, directory, ct);
        if (allowed is not null && !allowed.Contains(batchId)) throw new TeacherClassForbiddenException();
    }
    public static async Task UnlockedAsync(ITeacherClassStore store, Guid teacherId, DateOnly date, CancellationToken ct)
    {
        if (await store.IsMonthLockedAsync(teacherId, new DateOnly(date.Year, date.Month, 1), ct))
            throw new FinanceConflictException("This teacher's month is locked by verified-class payroll. Its class register cannot be changed.");
    }
    public static async Task<(TeacherClassSession Session, StaffMember Staff)> MutationAsync(Guid id, int revision, TeacherClassActor actor,
        ITeacherClassStore store, IStaffStore staffStore, ITeacherClassAcademicDirectory directory, CancellationToken ct)
    {
        Actor(actor); StaffInput.Id(id, "classId");
        var session = await store.GetForUpdateAsync(id, ct) ?? throw new FinanceNotFoundException("Teacher class was not found.");
        await AuthorizeAsync(session.BatchId, actor, directory, ct);
        var staff = await staffStore.GetStaffForUpdateAsync(session.TeacherId, ct) ?? throw new FinanceNotFoundException("Teacher was not found.");
        StaffInput.Revision(session.Revision, revision);
        // Read the profile BEFORE the lock query; its revision serializes this
        // mutation with preparation of the attendance-based monthly payroll.
        await UnlockedAsync(store, staff.Id, session.ClassDate, ct);
        return (session, staff);
    }
    public static async Task<TeacherClassRow> ReadAsync(ITeacherClassStore store, Guid id, CancellationToken ct) =>
        Row(await store.GetAsync(id, ct) ?? throw new FinanceNotFoundException("Teacher class was not found."));
    public static TeacherClassRow Row(TeacherClassRead data)
    {
        var item = data.Session;
        return new(item.Id, item.CreatedAt, item.TeacherId, item.TeacherNo, item.TeacherName, item.ClassLevel, item.ClassName,
            item.BatchId, item.BatchName, item.SubjectId, item.SubjectName, item.ClassDate, item.StartsAt, item.EndsAt, item.Status,
            item.ArrivalTime, item.IsCompleted, item.MarkedAt, item.MarkedById, item.MarkedByName, item.VerifiedAt, item.VerifiedById,
            item.VerifiedByName, item.CreatedById, item.CreatedByName, item.Notes, item.ReopenReason, item.ReopenedAt,
            item.ReopenedById, item.ReopenedByName, item.Revision, item.PayrollId, data.IsPayrollLocked);
    }
}
