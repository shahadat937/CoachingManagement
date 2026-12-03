using Coaching.Accounts.Application.Features;
using Coaching.Accounts.Domain;
using Xunit;

namespace Coaching.Accounts.Tests;

public sealed class TeacherPayrollSourceTests
{
    private static readonly TimeProvider Clock = new PayrollClock(new DateTimeOffset(2026, 12, 2, 3, 0, 0, TimeSpan.Zero));
    private static readonly DateOnly November = new(2026, 11, 1);
    private static StaffMember Teacher(decimal rate = 500.25m) => new()
    {
        StaffNo = "T-VERIFIED", FullName = "Verified Teacher", StaffType = "Teacher", EmploymentType = "PartTime",
        PaymentType = "PerClass", Rate = rate, JoinedOn = new(2026, 1, 1),
    };
    private static TeacherClassSession Session(StaffMember staff, string status = "Present", bool completed = true,
        DateOnly? date = null) => new()
    {
        TeacherId = staff.Id, TeacherNo = staff.StaffNo, TeacherName = staff.FullName,
        ClassDate = date ?? November.AddDays(5), Status = status, IsCompleted = completed,
        StartsAt = new(9, 0), EndsAt = new(10, 0), ClassLevel = 9, ClassName = "Class 9",
        BatchId = Guid.NewGuid(), BatchName = "Morning", SubjectId = Guid.NewGuid(), SubjectName = "Math",
        VerifiedAt = completed ? new DateTimeOffset(2026, 11, 6, 5, 0, 0, TimeSpan.Zero) : null,
        VerifiedById = completed ? Guid.NewGuid() : null, VerifiedByName = completed ? "Coordinator" : null,
    };
    private static PrepareStaffPayrollCommand Prepare(StaffMember staff, int units = 0, string month = "2026-11") =>
        new(staff.Id, Guid.NewGuid(), month, units);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(999)]
    public async Task Teacher_pay_is_derived_from_verified_classes_even_when_client_units_are_forged(int submittedUnits)
    {
        var staff = Teacher();
        var first = Session(staff); var late = Session(staff, "Late");
        var absent = Session(staff, "Absent", false); var cancelled = Session(staff, "Cancelled", false);
        var register = new TeacherPayrollClassStore(first, late, absent, cancelled);
        var store = new StaffWorkflowTests.FakeStore(staff);

        var result = await new PrepareStaffPayrollHandler(store, Clock, register).Handle(Prepare(staff, submittedUnits), default);

        Assert.True(result.Payroll.IsAttendanceBased);
        Assert.Equal(2, result.Payroll.Units);
        Assert.Equal(1000.50m, result.Payroll.Amount);
        Assert.Equal(submittedUnits, Assert.Single(store.Payrolls).OriginalUnits);
        Assert.Equal(result.Payroll.Id, first.PayrollId);
        Assert.Equal(result.Payroll.Id, late.PayrollId);
        Assert.Equal(1, first.Revision); Assert.Equal(1, late.Revision);
        Assert.Null(absent.PayrollId); Assert.Null(cancelled.PayrollId);
        Assert.Equal(1, store.Saves); Assert.Equal(1, staff.Revision);
        Assert.Equal("Coordinator", first.VerifiedByName);
    }

    [Theory]
    [InlineData("Scheduled")]
    [InlineData("Present")]
    [InlineData("Late")]
    public async Task Unmarked_or_unverified_sessions_block_monthly_payroll_without_claiming_any_class(string pendingStatus)
    {
        var staff = Teacher(); var verified = Session(staff); var pending = Session(staff, pendingStatus, false);
        var register = new TeacherPayrollClassStore(verified, pending);
        var store = new StaffWorkflowTests.FakeStore(staff);
        await Assert.ThrowsAsync<FinanceConflictException>(() =>
            new PrepareStaffPayrollHandler(store, Clock, register).Handle(Prepare(staff), default));
        Assert.Empty(store.Payrolls); Assert.Equal(0, store.Saves); Assert.Equal(0, staff.Revision);
        Assert.Null(verified.PayrollId); Assert.Equal(0, verified.Revision);
    }

    [Theory]
    [InlineData("2026-12")]
    [InlineData("2027-01")]
    public async Task Teacher_verified_payroll_requires_a_completed_calendar_month(string month)
    {
        var staff = Teacher(); var store = new StaffWorkflowTests.FakeStore(staff);
        var register = new TeacherPayrollClassStore(Session(staff, date: new DateOnly(2026, 12, 1)));
        await Assert.ThrowsAsync<FinanceInputException>(() =>
            new PrepareStaffPayrollHandler(store, Clock, register).Handle(Prepare(staff, month: month), default));
        Assert.Equal(0, register.MonthReads); Assert.Empty(store.Payrolls); Assert.Equal(0, staff.Revision);
    }

    [Fact]
    public async Task Absent_and_cancelled_classes_cannot_generate_payroll_without_verified_teaching()
    {
        var staff = Teacher(); var store = new StaffWorkflowTests.FakeStore(staff);
        var register = new TeacherPayrollClassStore(Session(staff, "Absent", false), Session(staff, "Cancelled", false));
        await Assert.ThrowsAsync<FinanceConflictException>(() =>
            new PrepareStaffPayrollHandler(store, Clock, register).Handle(Prepare(staff), default));
        Assert.Empty(store.Payrolls); Assert.Equal(0, store.Saves);
    }

    [Fact]
    public async Task Completion_without_verifier_audit_is_not_payable()
    {
        var staff = Teacher(); var session = Session(staff); session.VerifiedAt = null; session.VerifiedById = null;
        var store = new StaffWorkflowTests.FakeStore(staff);
        await Assert.ThrowsAsync<FinanceConflictException>(() =>
            new PrepareStaffPayrollHandler(store, Clock, new TeacherPayrollClassStore(session)).Handle(Prepare(staff), default));
        Assert.Null(session.PayrollId); Assert.Empty(store.Payrolls);
    }

    [Fact]
    public async Task Previously_claimed_class_cannot_be_paid_again_if_monthly_payroll_data_is_inconsistent()
    {
        var staff = Teacher(); var session = Session(staff); var previousId = Guid.NewGuid(); session.PayrollId = previousId;
        var store = new StaffWorkflowTests.FakeStore(staff);
        await Assert.ThrowsAsync<FinanceConflictException>(() =>
            new PrepareStaffPayrollHandler(store, Clock, new TeacherPayrollClassStore(session)).Handle(Prepare(staff), default));
        Assert.Equal(previousId, session.PayrollId); Assert.Empty(store.Payrolls);
    }

    [Fact]
    public async Task Classes_of_another_teacher_or_month_are_excluded_from_the_calculation()
    {
        var staff = Teacher(); var other = Teacher();
        var own = Session(staff); var otherTeacher = Session(other); var nextMonth = Session(staff, date: new(2026, 12, 1));
        var register = new TeacherPayrollClassStore(own, otherTeacher, nextMonth);
        var result = await new PrepareStaffPayrollHandler(new StaffWorkflowTests.FakeStore(staff), Clock, register)
            .Handle(Prepare(staff), default);
        Assert.Equal(1, result.Payroll.Units); Assert.Equal(500.25m, result.Payroll.Amount);
        Assert.Null(otherTeacher.PayrollId); Assert.Null(nextMonth.PayrollId);
    }

    [Fact]
    public async Task Mis_scoped_register_rows_are_rejected_instead_of_claimed_for_another_teacher()
    {
        var staff = Teacher(); var other = Session(Teacher());
        var register = new TeacherPayrollClassStore(other) { ReturnUnscopedRows = true };
        var store = new StaffWorkflowTests.FakeStore(staff);
        await Assert.ThrowsAsync<FinanceDependencyException>(() =>
            new PrepareStaffPayrollHandler(store, Clock, register).Handle(Prepare(staff), default));
        Assert.Null(other.PayrollId); Assert.Empty(store.Payrolls);
    }

    [Fact]
    public async Task Excessive_derived_count_or_amount_is_rejected_before_any_claim()
    {
        var staff = Teacher(10_000_000);
        var sessions = new[] { Session(staff), Session(staff) };
        var store = new StaffWorkflowTests.FakeStore(staff);
        await Assert.ThrowsAsync<FinanceInputException>(() =>
            new PrepareStaffPayrollHandler(store, Clock, new TeacherPayrollClassStore(sessions)).Handle(Prepare(staff), default));
        Assert.All(sessions, session => Assert.Null(session.PayrollId)); Assert.Empty(store.Payrolls);
        staff.Rate = 1;
        var tooMany = Enumerable.Range(0, 1001).Select(_ => Session(staff)).ToArray();
        await Assert.ThrowsAsync<FinanceInputException>(() =>
            new PrepareStaffPayrollHandler(store, Clock, new TeacherPayrollClassStore(tooMany)).Handle(Prepare(staff), default));
        Assert.All(tooMany, session => Assert.Null(session.PayrollId)); Assert.Empty(store.Payrolls);
    }

    [Fact]
    public async Task Idempotent_retry_returns_saved_snapshot_without_recounting_or_reclaiming_classes()
    {
        var staff = Teacher(); var session = Session(staff); var register = new TeacherPayrollClassStore(session);
        var store = new StaffWorkflowTests.FakeStore(staff); var handler = new PrepareStaffPayrollHandler(store, Clock, register);
        var request = Prepare(staff);
        var first = await handler.Handle(request, default);
        staff.Rate = 750; staff.StaffType = "OfficeStaff"; staff.IsActive = false;
        register.OnMonthRead = () => throw new InvalidOperationException("Replays must not recount");
        var retry = await handler.Handle(request, default);
        Assert.Equal(first.Payroll.Id, retry.Payroll.Id); Assert.Equal(500.25m, retry.Payroll.Amount);
        Assert.True(retry.Payroll.IsAttendanceBased); Assert.Equal(1, register.MonthReads);
        Assert.Equal(1, session.Revision); Assert.Equal(1, store.Saves);
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(request with { Units = 1 }, default));
    }

    [Fact]
    public async Task Attendance_based_count_is_locked_but_unpaid_rate_can_be_corrected_with_a_reason()
    {
        var staff = Teacher(); var session = Session(staff); var store = new StaffWorkflowTests.FakeStore(staff);
        var payroll = await new PrepareStaffPayrollHandler(store, Clock, new TeacherPayrollClassStore(session)).Handle(Prepare(staff), default);
        var correct = new UpdateStaffPayrollHandler(store);
        await Assert.ThrowsAsync<FinanceConflictException>(() => correct.Handle(new(payroll.Payroll.Id, 0, 600, 2, "Changed count"), default));
        var adjusted = await correct.Handle(new(payroll.Payroll.Id, 0, 600.25m, 1, "Correct agreed class rate"), default);
        Assert.Equal(600.25m, adjusted.Payroll.Amount); Assert.True(adjusted.Payroll.IsAttendanceBased);
        Assert.Equal(1, adjusted.Payroll.Units); Assert.Equal(payroll.Payroll.Id, session.PayrollId);
        await new RecordStaffPayrollPaymentHandler(store, Clock).Handle(new(payroll.Payroll.Id, Guid.NewGuid(), 1,
            new DateOnly(2026, 12, 2), "Cash"), default);
        await Assert.ThrowsAsync<FinanceConflictException>(() => correct.Handle(new(payroll.Payroll.Id, 2, 700, 1, "Changed rate"), default));
    }

    [Fact]
    public async Task Existing_manual_teacher_payroll_replays_and_corrects_without_being_converted_to_attendance_source()
    {
        var staff = Teacher(); var originalRequest = Guid.NewGuid();
        var legacy = new StaffPayroll { StaffId = staff.Id, RequestId = originalRequest, StaffType = "Teacher", PaymentType = "PerClass",
            Month = new(2026, 12, 1), Rate = 500, Units = 12, OriginalUnits = 12, Amount = 6000, PaidAmount = 0 };
        var store = new StaffWorkflowTests.FakeStore(staff); store.Payrolls.Add(legacy);
        var register = new TeacherPayrollClassStore();
        var result = await new PrepareStaffPayrollHandler(store, Clock, register).Handle(new(staff.Id, originalRequest, "2026-12", 12), default);
        Assert.False(result.Payroll.IsAttendanceBased); Assert.Equal(6000, result.Payroll.Amount); Assert.Equal(0, register.MonthReads);
        var corrected = await new UpdateStaffPayrollHandler(store).Handle(new(legacy.Id, 0, 550, 10, "Correct historical manual count"), default);
        Assert.Equal(5500, corrected.Payroll.Amount); Assert.False(corrected.Payroll.IsAttendanceBased); Assert.Equal(10, corrected.Payroll.Units);
    }

    [Theory]
    [InlineData("Teacher", "FixedSalary", 1)]
    [InlineData("OfficeStaff", "FixedSalary", 1)]
    [InlineData("OfficeStaff", "PerClass", 7)]
    public async Task Fixed_salaries_and_office_work_sessions_keep_their_manual_contract_rules(string kind, string type, int units)
    {
        var staff = Teacher(); staff.StaffType = kind; staff.PaymentType = type;
        var register = new TeacherPayrollClassStore { OnMonthRead = () => throw new InvalidOperationException("Manual payroll must not read classes") };
        var result = await new PrepareStaffPayrollHandler(new StaffWorkflowTests.FakeStore(staff), Clock, register)
            .Handle(Prepare(staff, units, "2026-12"), default);
        Assert.False(result.Payroll.IsAttendanceBased); Assert.Equal(units * 500.25m, result.Payroll.Amount);
        Assert.Equal(0, register.MonthReads);
    }

    [Fact]
    public async Task Preview_shows_unfinished_and_verified_classes_without_changing_payroll_or_claiming_rows()
    {
        var staff = Teacher(); var verified = Session(staff); var late = Session(staff, "Late");
        var register = new TeacherPayrollClassStore(verified, late, Session(staff, "Scheduled", false),
            Session(staff, "Present", false), Session(staff, "Absent", false), Session(staff, "Cancelled", false));
        var store = new StaffWorkflowTests.FakeStore(staff);
        var preview = await new GetTeacherPayrollPreviewHandler(store, register, Clock).Handle(new(staff.Id, "2026-11"), default);
        Assert.Equal(6, preview.TotalClasses); Assert.Equal(2, preview.VerifiedClasses); Assert.Equal(2, preview.PendingClasses);
        Assert.True(preview.IsPastMonth); Assert.False(preview.CanPrepare); Assert.False(preview.HasPayroll);
        Assert.Equal(0, store.Saves); Assert.All(register.Sessions, session => Assert.Null(session.PayrollId));
    }

    [Fact]
    public async Task Preview_becomes_ready_only_after_past_month_is_fully_reviewed_and_remains_locked_after_preparing()
    {
        var staff = Teacher(); var register = new TeacherPayrollClassStore(Session(staff));
        var store = new StaffWorkflowTests.FakeStore(staff); var preview = new GetTeacherPayrollPreviewHandler(store, register, Clock);
        Assert.True((await preview.Handle(new(staff.Id, "2026-11"), default)).CanPrepare);
        Assert.False((await preview.Handle(new(staff.Id, "2026-12"), default)).CanPrepare);
        await new PrepareStaffPayrollHandler(store, Clock, register).Handle(Prepare(staff), default);
        var prepared = await preview.Handle(new(staff.Id, "2026-11"), default);
        Assert.True(prepared.HasPayroll); Assert.True(prepared.IsAttendanceBasedPayroll); Assert.False(prepared.CanPrepare);
    }

    [Fact]
    public async Task Preview_for_legacy_payroll_reports_its_original_source_without_retrofitting_claims()
    {
        var staff = Teacher(); var legacy = new StaffPayroll { StaffId = staff.Id, RequestId = Guid.NewGuid(), Month = November,
            PaymentType = "PerClass", StaffType = "Teacher", Rate = 500, Units = 1, OriginalUnits = 1, Amount = 500 };
        var store = new StaffWorkflowTests.FakeStore(staff); store.Payrolls.Add(legacy);
        var session = Session(staff);
        var result = await new GetTeacherPayrollPreviewHandler(store, new TeacherPayrollClassStore(session), Clock).Handle(new(staff.Id, "2026-11"), default);
        Assert.True(result.HasPayroll); Assert.False(result.IsAttendanceBasedPayroll); Assert.False(result.CanPrepare); Assert.Null(session.PayrollId);
    }

    [Fact]
    public async Task Inactive_teacher_can_finish_verified_payroll_for_their_last_month_but_not_later()
    {
        var staff = Teacher(); staff.IsActive = false; staff.DeactivatedAt = new(2026, 11, 20, 8, 0, 0, TimeSpan.Zero);
        var register = new TeacherPayrollClassStore(Session(staff)); var store = new StaffWorkflowTests.FakeStore(staff);
        Assert.True((await new GetTeacherPayrollPreviewHandler(store, register, Clock).Handle(new(staff.Id, "2026-11"), default)).CanPrepare);
        var result = await new PrepareStaffPayrollHandler(store, Clock, register).Handle(Prepare(staff), default);
        Assert.Equal(500.25m, result.Payroll.Amount);
        await Assert.ThrowsAsync<FinanceConflictException>(() => new PrepareStaffPayrollHandler(store, Clock, register)
            .Handle(Prepare(staff, month: "2026-12"), default));
    }

    private sealed class PayrollClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
