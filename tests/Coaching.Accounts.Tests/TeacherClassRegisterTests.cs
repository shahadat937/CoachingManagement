using Coaching.Accounts.Application;
using Coaching.Accounts.Application.Features;
using Coaching.Accounts.Domain;
using Coaching.Accounts.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coaching.Accounts.Tests;

public sealed class TeacherClassRegisterTests
{
    private static readonly Guid Batch = Guid.Parse("8e6c9ce4-028e-4254-b792-eb9d345cc799");
    private static readonly Guid OtherBatch = Guid.Parse("462b2371-1f3b-4d99-aae8-d6024c3a1250");
    private static readonly Guid Subject = Guid.Parse("c2021c8c-291a-4264-b755-12dbfa62d8ad");
    private static readonly Guid Coordinator = Guid.Parse("2246da35-427c-47b1-9828-04de42b4e206");
    private static readonly TeacherClassActor Manager = new(Guid.Parse("204c1973-dc45-44f6-b5d6-fb5408439657"), "Management verifier", true);
    private static readonly TeacherClassActor ScopedActor = new(Coordinator, "Batch coordinator", false);
    private static readonly TimeProvider Clock = new FixedClock(new DateTimeOffset(2026, 12, 3, 8, 0, 0, TimeSpan.Zero));
    private static readonly DateOnly Day = new(2026, 11, 20);

    private sealed class Fixture
    {
        public StaffMember Teacher { get; } = new()
        {
            StaffNo = "DEMO-TCH-0001", FullName = "Demo Teacher", StaffType = "Teacher", EmploymentType = "PartTime",
            PaymentType = "PerClass", Rate = 500.25m, JoinedOn = new(2026, 11, 1),
        };
        public StaffWorkflowTests.FakeStore Staff { get; }
        public RegisterStore Classes { get; }
        public Directory Academic { get; } = new();
        public Fixture()
        {
            var assignment = new TeacherClassAssignment { StaffId = Teacher.Id, ClassLevel = 9, ClassName = "Old snapshot" };
            assignment.Batches.Add(new TeacherBatchAssignment { ClassAssignmentId = assignment.Id, BatchId = Batch, BatchName = "Old batch" });
            Teacher.TeachingAssignments.Add(assignment);
            Staff = new(Teacher); Classes = new(Staff);
        }
        public CreateTeacherClassCommand Command(TeacherClassActor? actor = null) => new(Guid.NewGuid(), Teacher.Id, 9, Batch, Subject,
            Day, new(9, 0), new(10, 0), " Planned lesson ", actor ?? Manager);
        public CreateTeacherClassHandler Create() => new(Classes, Staff, Staff, Academic, Clock);
        public MarkTeacherClassHandler Mark() => new(Classes, Staff, Academic, Clock);
        public ConfirmTeacherClassHandler Confirm() => new(Classes, Staff, Academic, Clock);
        public ReopenTeacherClassHandler Reopen() => new(Classes, Staff, Academic, Clock);
        public TeacherClassSession Session(string status = "Scheduled")
        {
            var row = new TeacherClassSession
            {
                TeacherId = Teacher.Id, TeacherNo = Teacher.StaffNo, TeacherName = Teacher.FullName,
                ClassLevel = 9, ClassName = "Secondary nine", BatchId = Batch, BatchName = "Morning",
                SubjectId = Subject, SubjectName = "Mathematics", ClassDate = Day, StartsAt = new(9, 0), EndsAt = new(10, 0),
                Status = status, RequestId = Guid.NewGuid(), CreatedById = Manager.UserId, CreatedByName = Manager.Name,
            };
            Classes.Rows.Add(row); return row;
        }
        public void LockMonth() => Staff.Payrolls.Add(new StaffPayroll
        {
            StaffId = Teacher.Id, Month = new(Day.Year, Day.Month, 1), IsAttendanceBased = true,
        });
    }

    [Fact]
    public async Task Schedule_snapshots_canonical_academics_and_teacher_and_records_creator_without_salary()
    {
        var f = new Fixture(); var row = await f.Create().Handle(f.Command(ScopedActor), default);
        Assert.Equal("Secondary nine", row.ClassName); Assert.Equal("Morning", row.BatchName);
        Assert.Equal("Mathematics", row.SubjectName); Assert.Equal(f.Teacher.Id, row.TeacherId);
        Assert.Equal(ScopedActor.UserId, row.CreatedById); Assert.Equal(ScopedActor.Name, row.CreatedByName);
        Assert.Equal("Planned lesson", row.Notes); Assert.Equal("Scheduled", row.Status);
        Assert.False(row.IsCompleted); Assert.Equal(1, f.Teacher.Revision); Assert.Equal(1, f.Staff.Saves);
        Assert.DoesNotContain(row.GetType().GetProperties(), property => property.Name is "Rate" or "Phone" or "PaidAmount");
    }

    [Fact]
    public async Task Schedule_requires_explicit_batch_assignment_even_when_class_level_is_assigned()
    {
        var f = new Fixture(); f.Teacher.TeachingAssignments[0].Batches.Clear();
        await Assert.ThrowsAsync<FinanceInputException>(() => f.Create().Handle(f.Command(), default));
        Assert.Empty(f.Classes.Rows); Assert.Equal(0, f.Teacher.Revision);
    }

    [Fact]
    public async Task Wrong_class_subject_or_batch_cannot_create_part_of_a_schedule()
    {
        foreach (var bad in new[] { "subject", "batch", "class" })
        {
            var f = new Fixture(); var command = f.Command();
            command = bad switch { "subject" => command with { SubjectId = Guid.NewGuid() }, "batch" => command with { BatchId = OtherBatch }, _ => command with { ClassLevel = 99 } };
            await Assert.ThrowsAsync<FinanceInputException>(() => f.Create().Handle(command, default));
            Assert.Empty(f.Classes.Rows); Assert.Equal(0, f.Staff.Saves);
        }
    }

    [Fact]
    public async Task Coordinator_can_see_only_their_batch_options_and_explicit_assignment_links()
    {
        var f = new Fixture();
        var options = await new GetTeacherRegisterOptionsHandler(f.Academic).Handle(new(ScopedActor), default);
        Assert.Equal(Batch, Assert.Single(options.Batches).Id); Assert.Equal(9, Assert.Single(options.Classes).ClassLevel);
        Assert.Equal(Subject, Assert.Single(options.Subjects).Id);
        var assignments = await new GetTeacherRegisterAssignmentsHandler(f.Staff, f.Academic).Handle(new(f.Teacher.Id, ScopedActor), default);
        Assert.Equal(Batch, Assert.Single(Assert.Single(assignments.Assignments).Batches).Id);
        Assert.Equal(2, assignments.GetType().GetProperties().Length);
    }

    [Fact]
    public async Task Teacher_who_is_not_batch_coordinator_cannot_create_read_or_mark_its_classes()
    {
        var f = new Fixture(); var unauthorized = new TeacherClassActor(Guid.NewGuid(), "Another teacher", false);
        await Assert.ThrowsAsync<TeacherClassForbiddenException>(() => f.Create().Handle(f.Command(unauthorized), default));
        var session = f.Session();
        await Assert.ThrowsAsync<TeacherClassForbiddenException>(() => new GetTeacherClassHandler(f.Classes, f.Academic).Handle(new(session.Id, unauthorized), default));
        await Assert.ThrowsAsync<TeacherClassForbiddenException>(() => f.Mark().Handle(new(session.Id, 0, "Present", null, null, unauthorized), default));
        Assert.Equal("Scheduled", session.Status); Assert.Equal(0, f.Staff.Saves);
    }

    [Fact]
    public async Task List_filters_coordinator_batches_and_preserves_all_matching_summary_counts()
    {
        var f = new Fixture(); f.Session();
        f.Classes.PageOverride = new([], 27, 3, 10, 4, 5, 5, 11, 7);
        var result = await new ListTeacherClassesHandler(f.Classes, f.Academic, Clock)
            .Handle(new("2026-11", null, null, null, 2, 10, ScopedActor), default);
        Assert.Equal(Batch, Assert.Single(f.Classes.LastAllowed!));
        Assert.Equal(27, result.TotalCount); Assert.Equal(27, result.Summary.TotalClasses);
        Assert.Equal(11, result.Summary.VerifiedCompletedCount); Assert.Equal(7, result.Summary.PayrollLockedCount);
        Assert.Equal(3, result.TotalPages);
    }

    [Fact]
    public async Task Listing_an_uncoordinated_batch_is_forbidden_instead_of_bypassing_scope()
    {
        var f = new Fixture();
        await Assert.ThrowsAsync<TeacherClassForbiddenException>(() => new ListTeacherClassesHandler(f.Classes, f.Academic, Clock)
            .Handle(new("2026-11", null, OtherBatch, null, 1, 10, ScopedActor), default));
        Assert.Null(f.Classes.LastAllowed);
    }

    [Fact]
    public async Task Teacher_directory_returns_only_minimal_public_identity_fields()
    {
        var f = new Fixture(); var result = await new SearchTeacherRegisterTeachersHandler(f.Classes).Handle(new(" DEMO ", ScopedActor), default);
        var reference = Assert.Single(result);
        Assert.Equal(f.Teacher.Id, reference.Id);
        Assert.Equal(["FullName", "Id", "StaffNo"], reference.GetType().GetProperties().Select(property => property.Name).Order().ToArray());
        Assert.Equal("DEMO", f.Classes.LastSearch);
    }

    [Theory]
    [InlineData("inactive")]
    [InlineData("office")]
    [InlineData("before-joining")]
    [InlineData("too-far-future")]
    [InlineData("end-before-start")]
    [InlineData("sub-minute")]
    public async Task Invalid_schedule_inputs_do_not_mutate_the_teacher_or_register(string scenario)
    {
        var f = new Fixture(); var command = f.Command();
        switch (scenario)
        {
            case "inactive": f.Teacher.IsActive = false; break;
            case "office": f.Teacher.StaffType = "OfficeStaff"; break;
            case "before-joining": command = command with { ClassDate = new(2026, 10, 31) }; break;
            case "too-far-future": command = command with { ClassDate = new(2028, 1, 1) }; break;
            case "end-before-start": command = command with { EndsAt = new(8, 0) }; break;
            case "sub-minute": command = command with { StartsAt = new TimeOnly(9, 0).Add(TimeSpan.FromMilliseconds(1)) }; break;
        }
        await Assert.ThrowsAsync<FinanceInputException>(() => f.Create().Handle(command, default));
        Assert.Empty(f.Classes.Rows); Assert.Equal(0, f.Teacher.Revision);
    }

    [Fact]
    public async Task Overlapping_classes_are_rejected_but_cancelled_slots_can_be_rebooked()
    {
        var f = new Fixture(); var previous = f.Session();
        await Assert.ThrowsAsync<FinanceConflictException>(() => f.Create().Handle(f.Command(), default));
        previous.Status = "Cancelled";
        var added = await f.Create().Handle(f.Command(), default);
        Assert.NotEqual(previous.Id, added.Id); Assert.Equal(2, f.Classes.Rows.Count);
        await Assert.ThrowsAsync<FinanceConflictException>(() => f.Mark().Handle(new(previous.Id, 0, "Scheduled", null, null, Manager), default));
        Assert.Equal("Cancelled", previous.Status);
    }

    [Fact]
    public async Task Identical_creation_replay_still_matches_original_notes_after_attendance_is_updated()
    {
        var f = new Fixture(); var command = f.Command(); var first = await f.Create().Handle(command, default);
        await f.Mark().Handle(new(first.Id, first.Revision, "Present", new(9, 0), "Updated attendance note", Manager), default);
        var retry = await f.Create().Handle(command, default);
        Assert.Equal(first.Id, retry.Id); Assert.Equal("Present", retry.Status); Assert.Equal(2, f.Staff.Saves);
        await Assert.ThrowsAsync<FinanceConflictException>(() => f.Create().Handle(command with { EndsAt = new(10, 30) }, default));
        Assert.Single(f.Classes.Rows);
    }

    [Fact]
    public async Task Creation_replay_recovers_a_request_committed_between_request_lookup_and_profile_read()
    {
        var f = new Fixture(); var command = f.Command(); var existing = f.Session(); f.Classes.Rows.Clear();
        existing.RequestId = command.RequestId; existing.OriginalNotes = "Planned lesson";
        f.Staff.OnStaffRead = () => f.Classes.Rows.Add(existing);
        var row = await f.Create().Handle(command, default);
        Assert.Equal(existing.Id, row.Id); Assert.Equal(0, f.Staff.Saves);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Creation_replays_a_matching_request_committed_during_overlap_or_month_validation(bool payrollLocksMonth)
    {
        var f = new Fixture(); var command = f.Command(ScopedActor); var existing = f.Session(); f.Classes.Rows.Clear();
        existing.RequestId = command.RequestId; existing.OriginalNotes = "Planned lesson";
        void CommitConcurrentRequest()
        {
            f.Classes.OnOverlapRead = null; f.Classes.OnMonthLockRead = null;
            f.Classes.Rows.Add(existing);
            if (payrollLocksMonth) f.LockMonth();
        }
        if (payrollLocksMonth) f.Classes.OnMonthLockRead = CommitConcurrentRequest;
        else f.Classes.OnOverlapRead = CommitConcurrentRequest;

        var row = await f.Create().Handle(command, default);

        Assert.Equal(existing.Id, row.Id); Assert.Equal(payrollLocksMonth, row.IsPayrollLocked);
        Assert.Single(f.Classes.Rows); Assert.Equal(0, f.Staff.Saves); Assert.Equal(0, f.Teacher.Revision);
    }

    [Fact]
    public async Task Concurrent_overlap_replay_still_rejects_a_changed_request_payload()
    {
        var f = new Fixture(); var command = f.Command(); var existing = f.Session(); f.Classes.Rows.Clear();
        existing.RequestId = command.RequestId; existing.OriginalNotes = "Different original request";
        f.Classes.OnOverlapRead = () => { f.Classes.OnOverlapRead = null; f.Classes.Rows.Add(existing); };

        var conflict = await Assert.ThrowsAsync<FinanceConflictException>(() => f.Create().Handle(command, default));

        Assert.Contains("request ID", conflict.Message); Assert.Single(f.Classes.Rows); Assert.Equal(0, f.Staff.Saves);
    }

    [Fact]
    public async Task Concurrent_locked_month_replay_still_checks_the_saved_batch_scope()
    {
        var f = new Fixture(); var command = f.Command(ScopedActor); var existing = f.Session(); f.Classes.Rows.Clear();
        existing.RequestId = command.RequestId; existing.OriginalNotes = "Planned lesson"; existing.BatchId = OtherBatch;
        f.Classes.OnMonthLockRead = () => { f.Classes.OnMonthLockRead = null; f.Classes.Rows.Add(existing); f.LockMonth(); };

        await Assert.ThrowsAsync<TeacherClassForbiddenException>(() => f.Create().Handle(command, default));

        Assert.Single(f.Classes.Rows); Assert.Equal(0, f.Staff.Saves); Assert.Equal(0, f.Teacher.Revision);
    }

    [Fact]
    public async Task Attendance_and_confirmation_capture_actual_actor_and_completion_requires_present_or_late()
    {
        var f = new Fixture(); var session = f.Session();
        await Assert.ThrowsAsync<FinanceInputException>(() => f.Confirm().Handle(new(session.Id, 0, Manager), default));
        var marked = await f.Mark().Handle(new(session.Id, 0, "Late", new(9, 15), "Traffic delay", ScopedActor), default);
        Assert.Equal(ScopedActor.UserId, marked.MarkedById); Assert.Equal("Late", marked.Status);
        var completed = await f.Confirm().Handle(new(session.Id, marked.Revision, Manager), default);
        Assert.True(completed.IsCompleted); Assert.Equal(Manager.UserId, completed.VerifiedById);
        Assert.Equal(Clock.GetUtcNow(), completed.VerifiedAt); Assert.Equal(2, f.Teacher.Revision);
        await Assert.ThrowsAsync<FinanceConflictException>(() => f.Mark().Handle(new(session.Id, completed.Revision, "Absent", null, null, Manager), default));
    }

    [Theory]
    [InlineData("Present")]
    [InlineData("Late")]
    [InlineData("Absent")]
    public async Task Future_date_cannot_be_marked_attended_or_absent(string status)
    {
        var f = new Fixture(); var row = f.Session(); row.ClassDate = new(2026, 12, 4);
        await Assert.ThrowsAsync<FinanceInputException>(() => f.Mark().Handle(new(row.Id, 0, status, null, null, Manager), default));
        Assert.Equal("Scheduled", row.Status); Assert.Equal(0, f.Staff.Saves);
        var cancelled = await f.Mark().Handle(new(row.Id, 0, "Cancelled", null, "Holiday", Manager), default);
        Assert.Equal("Cancelled", cancelled.Status);
    }

    [Fact]
    public async Task Absence_and_confirmation_wait_until_the_class_has_ended_in_Dhaka()
    {
        var f = new Fixture(); var row = f.Session("Present"); row.ClassDate = new(2026, 12, 3); row.StartsAt = new(14, 0); row.EndsAt = new(15, 0);
        await Assert.ThrowsAsync<FinanceInputException>(() => f.Mark().Handle(new(row.Id, 0, "Absent", null, null, Manager), default));
        await Assert.ThrowsAsync<FinanceInputException>(() => f.Confirm().Handle(new(row.Id, 0, Manager), default));
        Assert.False(row.IsCompleted); Assert.Equal(0, f.Staff.Saves);
    }

    [Fact]
    public async Task Arrival_time_must_belong_to_present_or_late_and_cannot_follow_class_end()
    {
        var f = new Fixture(); var row = f.Session();
        await Assert.ThrowsAsync<FinanceInputException>(() => f.Mark().Handle(new(row.Id, 0, "Absent", new(9, 0), null, Manager), default));
        await Assert.ThrowsAsync<FinanceInputException>(() => f.Mark().Handle(new(row.Id, 0, "Late", new(11, 0), null, Manager), default));
        Assert.Equal("Scheduled", row.Status);
    }

    [Fact]
    public async Task Reopening_preserves_audit_reason_and_excludes_class_from_verified_completion()
    {
        var f = new Fixture(); var row = f.Session("Present");
        var confirmed = await f.Confirm().Handle(new(row.Id, 0, Manager), default);
        var reopened = await f.Reopen().Handle(new(row.Id, confirmed.Revision, "Correction needed", ScopedActor), default);
        Assert.False(reopened.IsCompleted); Assert.Null(reopened.VerifiedAt); Assert.Null(reopened.VerifiedById);
        Assert.Equal("Correction needed", reopened.ReopenReason); Assert.Equal(ScopedActor.UserId, reopened.ReopenedById);
    }

    [Fact]
    public async Task Inactive_teachers_history_can_still_be_marked_and_confirmed()
    {
        var f = new Fixture(); var row = f.Session(); f.Teacher.IsActive = false;
        var marked = await f.Mark().Handle(new(row.Id, 0, "Present", null, null, Manager), default);
        Assert.True((await f.Confirm().Handle(new(row.Id, marked.Revision, Manager), default)).IsCompleted);
    }

    [Theory]
    [InlineData("mark")]
    [InlineData("confirm")]
    [InlineData("reopen")]
    [InlineData("create")]
    public async Task Prepared_attendance_payroll_locks_the_whole_month_including_unclaimed_classes(string action)
    {
        var f = new Fixture(); var row = f.Session("Present"); row.IsCompleted = true; row.VerifiedAt = Clock.GetUtcNow(); row.VerifiedById = Manager.UserId;
        f.LockMonth();
        Task run = action switch
        {
            "mark" => f.Mark().Handle(new(row.Id, 0, "Absent", null, null, Manager), default),
            "confirm" => f.Confirm().Handle(new(row.Id, 0, Manager), default),
            "reopen" => f.Reopen().Handle(new(row.Id, 0, "Correct", Manager), default),
            _ => f.Create().Handle(f.Command() with { StartsAt = new(11, 0), EndsAt = new(12, 0) }, default),
        };
        await Assert.ThrowsAsync<FinanceConflictException>(() => run);
        Assert.Equal(0, f.Staff.Saves); Assert.Equal(0, f.Teacher.Revision);
        Assert.True((await new GetTeacherClassHandler(f.Classes, f.Academic).Handle(new(row.Id, Manager), default)).IsPayrollLocked);
    }

    [Fact]
    public async Task Mutation_reads_staff_revision_before_month_lock_to_see_a_concurrently_prepared_payroll()
    {
        var f = new Fixture(); var row = f.Session(); f.Staff.OnStaffRead = f.LockMonth;
        await Assert.ThrowsAsync<FinanceConflictException>(() => f.Mark().Handle(new(row.Id, 0, "Present", null, null, Manager), default));
        Assert.Equal("Scheduled", row.Status); Assert.Equal(0, f.Staff.Saves);
    }

    [Fact]
    public async Task Managers_can_mark_existing_classes_during_Academic_outage_but_coordinators_cannot_bypass_scope()
    {
        var f = new Fixture(); var row = f.Session(); f.Academic.Failure = new FinanceDependencyException("Offline");
        var marked = await f.Mark().Handle(new(row.Id, 0, "Present", null, null, Manager), default);
        await Assert.ThrowsAsync<FinanceDependencyException>(() => f.Mark().Handle(new(row.Id, marked.Revision, "Late", null, null, ScopedActor), default));
        Assert.Equal("Present", row.Status);
    }

    [Fact]
    public async Task Stale_revision_cannot_change_attendance()
    {
        var f = new Fixture(); var row = f.Session(); row.Revision = 4;
        await Assert.ThrowsAsync<FinanceConflictException>(() => f.Mark().Handle(new(row.Id, 3, "Present", null, null, Manager), default));
        Assert.Equal("Scheduled", row.Status); Assert.Equal(0, f.Staff.Saves);
    }

    [Fact]
    public void Model_keeps_payroll_and_staff_links_restricted_and_request_ids_unique()
    {
        using var db = new AccountsDbContext(new DbContextOptionsBuilder<AccountsDbContext>()
            .UseNpgsql("Host=localhost;Database=model_only;Username=test;Password=test").Options);
        var model = db.Model.FindEntityType(typeof(TeacherClassSession))!;
        Assert.True(model.FindProperty(nameof(TeacherClassSession.Revision))!.IsConcurrencyToken);
        Assert.Contains(model.GetIndexes(), index => index.IsUnique && index.Properties.Count == 1 && index.Properties[0].Name == "RequestId");
        Assert.All(model.GetForeignKeys(), key => Assert.Equal(DeleteBehavior.Restrict, key.DeleteBehavior));
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider { public override DateTimeOffset GetUtcNow() => now; }
    private sealed class Directory : ITeacherClassAcademicDirectory
    {
        public Exception? Failure { get; set; }
        public TeacherRegisterOptions Options { get; set; } = new([new(9, "Secondary nine"), new(14, "Nursery")],
            [new(Batch, 9, "Morning", Coordinator), new(OtherBatch, 14, "Nursery morning", Guid.NewGuid())],
            [new(Subject, 9, "Mathematics"), new(Guid.NewGuid(), 14, "Rhymes")]);
        public Task<TeacherRegisterOptions> GetOptionsAsync(CancellationToken ct) =>
            Failure is null ? Task.FromResult(Options) : Task.FromException<TeacherRegisterOptions>(Failure);
    }
    internal sealed class RegisterStore(StaffWorkflowTests.FakeStore staff) : ITeacherClassStore
    {
        public Task<bool> HasHistoryAsync(Guid teacherId, CancellationToken ct) => Task.FromResult(Rows.Any(item => item.TeacherId == teacherId));
        public List<TeacherClassSession> Rows { get; } = [];
        public TeacherClassPageData? PageOverride { get; set; }
        public IReadOnlyList<Guid>? LastAllowed { get; private set; }
        public string? LastSearch { get; private set; }
        public Action? OnOverlapRead { get; set; }
        public Action? OnMonthLockRead { get; set; }
        public Task<TeacherClassPageData> ListAsync(TeacherClassFilter filter, IReadOnlyList<Guid>? allowedBatchIds, CancellationToken ct)
        {
            LastAllowed = allowedBatchIds;
            return Task.FromResult(PageOverride ?? new TeacherClassPageData([], 0, 0, 0, 0, 0, 0, 0, 0));
        }
        public Task<IReadOnlyList<TeacherClassReference>> TeachersAsync(string? search, CancellationToken ct)
        {
            LastSearch = search;
            return Task.FromResult<IReadOnlyList<TeacherClassReference>>(staff.Staff.Select(item => new TeacherClassReference(item.Id, item.StaffNo, item.FullName)).ToArray());
        }
        public async Task<TeacherClassRead?> GetAsync(Guid id, CancellationToken ct)
        {
            var item = Rows.SingleOrDefault(row => row.Id == id);
            return item is null ? null : new(item, await IsMonthLockedAsync(item.TeacherId, new(item.ClassDate.Year, item.ClassDate.Month, 1), ct));
        }
        public Task<TeacherClassSession?> GetForUpdateAsync(Guid id, CancellationToken ct) => Task.FromResult(Rows.SingleOrDefault(item => item.Id == id));
        public Task<TeacherClassSession?> ByRequestIdAsync(Guid requestId, CancellationToken ct) => Task.FromResult(Rows.SingleOrDefault(item => item.RequestId == requestId));
        public Task<bool> OverlapsAsync(Guid teacherId, DateOnly date, TimeOnly startsAt, TimeOnly endsAt, Guid? exceptId, CancellationToken ct)
        {
            OnOverlapRead?.Invoke();
            return Task.FromResult(Rows.Any(item => item.TeacherId == teacherId && item.ClassDate == date && item.Status != "Cancelled"
                && item.StartsAt < endsAt && item.EndsAt > startsAt && item.Id != exceptId));
        }
        public Task<bool> IsMonthLockedAsync(Guid teacherId, DateOnly month, CancellationToken ct)
        {
            OnMonthLockRead?.Invoke();
            return Task.FromResult(staff.Payrolls.Any(item => item.StaffId == teacherId && item.Month == month && item.IsAttendanceBased));
        }
        public Task<IReadOnlyList<TeacherClassSession>> MonthForPayrollAsync(Guid teacherId, DateOnly month, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<TeacherClassSession>>(Rows.Where(item => item.TeacherId == teacherId && item.ClassDate.Year == month.Year && item.ClassDate.Month == month.Month).ToArray());
        public Task AddAsync(TeacherClassSession session, CancellationToken ct) { Rows.Add(session); return Task.CompletedTask; }
    }
}
