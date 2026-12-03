using Coaching.Accounts.Application;
using Coaching.Accounts.Application.Features;
using Coaching.Accounts.Domain;
using Coaching.Accounts.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coaching.Accounts.Tests;

public sealed class TeacherAssignmentTests
{
    private static readonly Guid Morning = Guid.Parse("602ac131-8a2b-4a97-8cb3-e5ea64f4c714");
    private static readonly Guid Evening = Guid.Parse("9aa85b29-f5ec-430f-88a2-84dc8f6ec8d2");
    private static readonly Guid Nursery = Guid.Parse("489f5f21-3830-408f-bdef-eb0dd97057f6");
    private static TeachingOptions Options => new(
        [new(9, "Class Nine"), new(14, "Nursery")],
        [new(Morning, 9, "Morning"), new(Evening, 9, "Evening"), new(Nursery, 14, "Nursery A")]);

    private static StaffMember Teacher() => new()
    {
        StaffNo = "T-001", FullName = "Amina Rahman", StaffType = "Teacher", EmploymentType = "PartTime",
        PaymentType = "PerClass", Rate = 500.25m, JoinedOn = new(2026, 1, 1),
    };

    [Fact]
    public async Task One_teacher_can_have_multiple_levels_and_multiple_batches_per_level_with_canonical_names()
    {
        var teacher = Teacher(); var store = new StaffWorkflowTests.FakeStore(teacher); var directory = new Directory();
        var result = await Handler(store, directory).Handle(new(teacher.Id, 0,
            [new(9, [Morning, Evening]), new(14, [Nursery])]), default);

        Assert.Equal(2, result.Assignments.Count);
        Assert.Equal("Class Nine", result.Assignments[0].ClassName);
        Assert.Equal(["Evening", "Morning"], result.Assignments[0].Batches.Select(batch => batch.Name));
        Assert.Equal("Nursery", result.Assignments[1].ClassName);
        Assert.Equal("Nursery A", Assert.Single(result.Assignments[1].Batches).Name);
        Assert.Equal(1, result.Staff.Revision);
        Assert.Equal(1, directory.Reads);
        Assert.Equal(1, store.AssignmentReplacements);
        Assert.Equal(1, store.Saves);
    }

    [Fact]
    public async Task Class_only_selection_does_not_silently_assign_every_batch()
    {
        var teacher = Teacher(); var store = new StaffWorkflowTests.FakeStore(teacher);
        var result = await Handler(store).Handle(new(teacher.Id, 0, [new(14, [])]), default);
        Assert.Equal("Nursery", Assert.Single(result.Assignments).ClassName);
        Assert.Empty(result.Assignments[0].Batches);
    }

    [Fact]
    public async Task Empty_submission_clears_current_assignments_even_if_academic_is_unavailable()
    {
        var teacher = Teacher(); teacher.TeachingAssignments.Add(new() { StaffId = teacher.Id, ClassLevel = 9, ClassName = "Nine" });
        var store = new StaffWorkflowTests.FakeStore(teacher);
        var directory = new Directory { Failure = new FinanceDependencyException("offline") };
        var result = await Handler(store, directory).Handle(new(teacher.Id, 0, []), default);
        Assert.Empty(result.Assignments);
        Assert.Equal(0, directory.Reads);
        Assert.Equal(1, result.Staff.Revision);
    }

    public static IEnumerable<object[]> InvalidSelections()
    {
        yield return [null!];
        yield return [new TeacherAssignmentInput[] { null! }];
        yield return [new TeacherAssignmentInput[] { new(9, null) }];
        yield return [new TeacherAssignmentInput[] { new(0, []) }];
        yield return [new TeacherAssignmentInput[] { new(9, []), new(9, []) }];
        yield return [new TeacherAssignmentInput[] { new(9, [Morning, Morning]) }];
        yield return [new TeacherAssignmentInput[] { new(9, [Guid.Empty]) }];
        yield return [Enumerable.Range(1, 101).Select(level => new TeacherAssignmentInput(level, [])).ToArray()];
        yield return [new TeacherAssignmentInput[] { new(9, Enumerable.Range(0, 501).Select(_ => Guid.NewGuid()).ToArray()) }];
    }

    [Theory]
    [MemberData(nameof(InvalidSelections))]
    public async Task Invalid_shapes_and_duplicates_are_rejected_before_any_assignment_or_profile_mutation(IReadOnlyList<TeacherAssignmentInput>? selection)
    {
        var teacher = Teacher(); var store = new StaffWorkflowTests.FakeStore(teacher); var directory = new Directory();
        await Assert.ThrowsAsync<FinanceInputException>(() => Handler(store, directory).Handle(new(teacher.Id, 0, selection), default));
        Assert.Equal(0, store.AssignmentReplacements);
        Assert.Equal(0, store.Saves);
        Assert.Equal(0, teacher.Revision);
        Assert.Equal(0, directory.Reads);
    }

    [Theory]
    [InlineData("unknownClass")]
    [InlineData("wrongClassBatch")]
    [InlineData("unknownBatch")]
    public async Task Entire_submission_is_verified_before_replacing_any_existing_selection(string problem)
    {
        var teacher = Teacher();
        teacher.TeachingAssignments.Add(new() { StaffId = teacher.Id, ClassLevel = 14, ClassName = "Nursery" });
        var store = new StaffWorkflowTests.FakeStore(teacher);
        var bad = problem switch
        {
            "unknownClass" => new TeacherAssignmentInput(88, []),
            "wrongClassBatch" => new TeacherAssignmentInput(14, [Morning]),
            _ => new TeacherAssignmentInput(14, [Guid.NewGuid()]),
        };
        await Assert.ThrowsAsync<FinanceInputException>(() => Handler(store).Handle(new(teacher.Id, 0, [new(9, [Evening]), bad]), default));
        Assert.Equal(14, Assert.Single(teacher.TeachingAssignments).ClassLevel);
        Assert.Equal(0, store.AssignmentReplacements);
        Assert.Equal(0, store.Saves);
        Assert.Equal(0, teacher.Revision);
    }

    [Fact]
    public async Task Office_staff_cannot_receive_or_read_teacher_assignments()
    {
        var office = Teacher(); office.StaffType = "OfficeStaff";
        var store = new StaffWorkflowTests.FakeStore(office);
        await Assert.ThrowsAsync<FinanceInputException>(() => Handler(store).Handle(new(office.Id, 0, [new(9, [])]), default));
        await Assert.ThrowsAsync<FinanceInputException>(() => new GetTeacherAssignmentsHandler(store).Handle(new(office.Id), default));
        Assert.Equal(0, store.Saves);
    }

    [Fact]
    public async Task Inactive_teacher_assignments_remain_readable_but_cannot_be_changed()
    {
        var teacher = Teacher(); teacher.IsActive = false;
        teacher.TeachingAssignments.Add(new() { StaffId = teacher.Id, ClassLevel = 14, ClassName = "Nursery" });
        var store = new StaffWorkflowTests.FakeStore(teacher);
        var result = await new GetTeacherAssignmentsHandler(store).Handle(new(teacher.Id), default);
        Assert.Single(result.Assignments);
        await Assert.ThrowsAsync<FinanceConflictException>(() => Handler(store).Handle(new(teacher.Id, 0, []), default));
        Assert.Equal(0, store.Saves);
    }

    [Fact]
    public async Task Stale_revision_cannot_overwrite_newer_profile_or_assignment_changes()
    {
        var teacher = Teacher(); teacher.Revision = 2;
        var store = new StaffWorkflowTests.FakeStore(teacher); var directory = new Directory();
        await Assert.ThrowsAsync<FinanceConflictException>(() => Handler(store, directory).Handle(new(teacher.Id, 1, [new(9, [])]), default));
        Assert.Equal(0, directory.Reads);
        Assert.Equal(0, store.AssignmentReplacements);
        Assert.Equal(2, teacher.Revision);
    }

    [Fact]
    public async Task Academic_failure_cannot_remove_existing_assignments()
    {
        var teacher = Teacher(); teacher.TeachingAssignments.Add(new() { StaffId = teacher.Id, ClassLevel = 14, ClassName = "Nursery" });
        var store = new StaffWorkflowTests.FakeStore(teacher);
        await Assert.ThrowsAsync<FinanceDependencyException>(() => Handler(store, new Directory { Failure = new FinanceDependencyException("offline") })
            .Handle(new(teacher.Id, 0, [new(9, [])]), default));
        Assert.Equal(14, Assert.Single(teacher.TeachingAssignments).ClassLevel);
        Assert.Equal(0, store.AssignmentReplacements);
        Assert.Equal(0, teacher.Revision);
    }

    [Fact]
    public async Task Malformed_canonical_options_are_dependency_errors_before_mutation()
    {
        var teacher = Teacher(); var store = new StaffWorkflowTests.FakeStore(teacher);
        var directory = new Directory { Options = new([new(9, "Nine"), new(9, "Duplicate")], []) };
        await Assert.ThrowsAsync<FinanceDependencyException>(() => Handler(store, directory).Handle(new(teacher.Id, 0, [new(9, [])]), default));
        Assert.Equal(0, store.AssignmentReplacements);
        Assert.Equal(0, teacher.Revision);
    }

    [Fact]
    public async Task Changing_teacher_to_office_staff_requires_removing_teaching_assignments_first()
    {
        var teacher = Teacher(); teacher.TeachingAssignments.Add(new() { StaffId = teacher.Id, ClassLevel = 9, ClassName = "Nine" });
        var store = new StaffWorkflowTests.FakeStore(teacher);
        var profile = new StaffProfileInput(teacher.StaffNo, teacher.FullName, "OfficeStaff", teacher.EmploymentType, teacher.PaymentType,
            teacher.Rate, null, null, teacher.JoinedOn);
        var clock = new FixedClock();
        await Assert.ThrowsAsync<FinanceConflictException>(() => new UpdateStaffHandler(store, clock, store, new TeacherPayrollClassStore()).Handle(new(teacher.Id, 0, profile), default));
        Assert.Equal("Teacher", teacher.StaffType);
        await Handler(store).Handle(new(teacher.Id, 0, []), default);
        var updated = await new UpdateStaffHandler(store, clock, store, new TeacherPayrollClassStore()).Handle(new(teacher.Id, 1, profile), default);
        Assert.Equal("OfficeStaff", updated.StaffType);
    }

    [Fact]
    public async Task Teaching_assignments_do_not_rewrite_salary_or_payment_history()
    {
        var teacher = Teacher(); var store = new StaffWorkflowTests.FakeStore(teacher);
        var payroll = new StaffPayroll { StaffId = teacher.Id, StaffName = "Historical name", Rate = 400, Units = 4, Amount = 1600, PaidAmount = 500 };
        store.Payrolls.Add(payroll);
        await Handler(store).Handle(new(teacher.Id, 0, [new(9, [Morning, Evening])]), default);
        Assert.Equal("Historical name", payroll.StaffName);
        Assert.Equal(400, payroll.Rate);
        Assert.Equal(500, payroll.PaidAmount);
    }

    [Fact]
    public void Normalized_schema_enforces_unique_links_and_only_cascades_batch_join_removal()
    {
        using var db = new AccountsDbContext(new DbContextOptionsBuilder<AccountsDbContext>()
            .UseNpgsql("Host=localhost;Database=metadata_only;Username=test;Password=test").Options);
        var classes = db.Model.FindEntityType(typeof(TeacherClassAssignment))!;
        Assert.Contains(classes.GetIndexes(), item => item.IsUnique && item.Properties.Select(property => property.Name).SequenceEqual(["StaffId", "ClassLevel"]));
        Assert.Equal(DeleteBehavior.Restrict, Assert.Single(classes.GetForeignKeys()).DeleteBehavior);
        var batches = db.Model.FindEntityType(typeof(TeacherBatchAssignment))!;
        Assert.Contains(batches.GetIndexes(), item => item.IsUnique && item.Properties.Select(property => property.Name).SequenceEqual(["ClassAssignmentId", "BatchId"]));
        Assert.Equal(DeleteBehavior.Cascade, Assert.Single(batches.GetForeignKeys()).DeleteBehavior);
    }

    private static SaveTeacherAssignmentsHandler Handler(StaffWorkflowTests.FakeStore store, Directory? directory = null) => new(store, store, directory ?? new());
    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 2, 8, 0, 0, TimeSpan.Zero);
    }
    private sealed class Directory : ITeacherAcademicDirectory
    {
        public TeachingOptions Options { get; init; } = TeacherAssignmentTests.Options;
        public Exception? Failure { get; init; }
        public int Reads { get; private set; }
        public Task<TeachingOptions> GetOptionsAsync(CancellationToken ct)
        {
            Reads++;
            return Failure is null ? Task.FromResult(Options) : Task.FromException<TeachingOptions>(Failure);
        }
    }
}
