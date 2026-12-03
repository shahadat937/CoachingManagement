using Coaching.Accounts.Application;
using Coaching.Accounts.Application.Features;
using Coaching.Accounts.Domain;
using Coaching.Accounts.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coaching.Accounts.Tests;

public class StaffWorkflowTests
{
    private static readonly DateOnly Today = new(2026, 12, 2);
    private static readonly TimeProvider Clock = new FixedClock(new DateTimeOffset(2026, 12, 1, 19, 0, 0, TimeSpan.Zero));
    private static StaffProfileInput Profile(string staffType = "Teacher", string employment = "FullTime", string payment = "FixedSalary", decimal rate = 15000.50m) =>
        new(" t-001 ", "  Amina   Rahman ", staffType, employment, payment, rate, " 01700000000 ", " Instructor ", new(2026, 1, 15));
    private static StaffMember Member(string payment = "FixedSalary", decimal rate = 15000.50m) => new()
    {
        StaffNo = "T-001", FullName = "Amina Rahman", StaffType = "Teacher", EmploymentType = "PartTime",
        PaymentType = payment, Rate = rate, JoinedOn = new(2026, 1, 15),
    };
    private static StaffPayroll Payroll(StaffMember staff, int units = 1) => new()
    {
        StaffId = staff.Id, RequestId = Guid.NewGuid(), StaffNo = staff.StaffNo, StaffName = staff.FullName,
        StaffType = staff.StaffType, EmploymentType = staff.EmploymentType, PaymentType = staff.PaymentType,
        Month = new(2026, 12, 1), Rate = staff.Rate, Units = units, OriginalUnits = units, Amount = staff.Rate * units,
    };

    [Theory]
    [InlineData("Teacher", "FullTime", "FixedSalary")]
    [InlineData("Teacher", "FullTime", "PerClass")]
    [InlineData("Teacher", "PartTime", "FixedSalary")]
    [InlineData("Teacher", "PartTime", "PerClass")]
    [InlineData("OfficeStaff", "FullTime", "FixedSalary")]
    [InlineData("OfficeStaff", "FullTime", "PerClass")]
    [InlineData("OfficeStaff", "PartTime", "FixedSalary")]
    [InlineData("OfficeStaff", "PartTime", "PerClass")]
    public async Task Employment_type_and_pay_type_are_independent_for_both_kinds_of_staff(string kind, string employment, string payment)
    {
        var store = new FakeStore();
        var result = await new CreateStaffHandler(store, Clock).Handle(new(Profile(kind, employment, payment)), default);
        Assert.Equal(kind, result.StaffType);
        Assert.Equal(employment, result.EmploymentType);
        Assert.Equal(payment, result.PaymentType);
        Assert.Equal("T-001", result.StaffNo);
        Assert.Equal("Amina Rahman", result.FullName);
        Assert.Equal("01700000000", result.Phone);
        Assert.True(result.IsActive);
        Assert.Null(result.DeactivatedAt);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(0.001)]
    [InlineData(10000000.01)]
    public async Task Invalid_contract_rate_cannot_create_a_profile(decimal rate)
    {
        var store = new FakeStore();
        await Assert.ThrowsAsync<FinanceInputException>(() => new CreateStaffHandler(store, Clock).Handle(new(Profile(rate: rate)), default));
        Assert.Empty(store.Staff);
        Assert.Equal(0, store.Saves);
    }

    [Theory]
    [InlineData("Volunteer", "FullTime", "FixedSalary")]
    [InlineData("Teacher", "Seasonal", "FixedSalary")]
    [InlineData("Teacher", "PartTime", "Hourly")]
    public async Task Unknown_contract_categories_are_rejected(string kind, string employment, string payment)
    {
        await Assert.ThrowsAsync<FinanceInputException>(() => new CreateStaffHandler(new FakeStore(), Clock)
            .Handle(new(Profile(kind, employment, payment)), default));
    }

    [Fact]
    public async Task Dhaka_today_allows_a_joining_date_already_reached_locally_and_rejects_tomorrow()
    {
        var store = new FakeStore();
        var handler = new CreateStaffHandler(store, Clock);
        var result = await handler.Handle(new(Profile() with { JoinedOn = Today }), default);
        Assert.Equal(Today, result.JoinedOn);
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(new(Profile() with { JoinedOn = Today.AddDays(1) }), default));
    }

    [Fact]
    public async Task Profile_update_requires_expected_revision_and_does_not_mutate_on_stale_edit()
    {
        var staff = Member(); staff.Revision = 2;
        var store = new FakeStore(staff);
        await Assert.ThrowsAsync<FinanceConflictException>(() => new UpdateStaffHandler(store, Clock, store, new TeacherPayrollClassStore()).Handle(new(staff.Id, 1, Profile() with { Rate = 30000 }), default));
        Assert.Equal(15000.50m, staff.Rate);
        Assert.Equal(0, store.Saves);
        var updated = await new UpdateStaffHandler(store, Clock, store, new TeacherPayrollClassStore()).Handle(new(staff.Id, 2, Profile() with { Rate = 30000 }), default);
        Assert.Equal(30000, updated.Rate);
        Assert.Equal(3, updated.Revision);
    }

    [Fact]
    public async Task Joining_date_cannot_be_moved_after_payroll_history_exists()
    {
        var staff = Member(); var store = new FakeStore(staff); store.Payrolls.Add(Payroll(staff));
        await Assert.ThrowsAsync<FinanceConflictException>(() => new UpdateStaffHandler(store, Clock, store, new TeacherPayrollClassStore())
            .Handle(new(staff.Id, 0, Profile() with { JoinedOn = new(2026, 2, 1) }), default));
        Assert.Equal(new DateOnly(2026, 1, 15), staff.JoinedOn);
    }

    [Theory]
    [InlineData("Scheduled", "2026-01-01")]
    [InlineData("Cancelled", "2026-02-01")]
    [InlineData("Present", "2026-02-01")]
    public async Task Any_teacher_class_history_preserves_the_joining_date_even_before_payroll(string status, string requestedDate)
    {
        var staff = Member("PerClass"); var store = new FakeStore(staff);
        var classes = new TeacherPayrollClassStore(new TeacherClassSession { TeacherId = staff.Id, Status = status });

        await Assert.ThrowsAsync<FinanceConflictException>(() => new UpdateStaffHandler(store, Clock, store, classes)
            .Handle(new(staff.Id, 0, Profile(payment: "PerClass") with { JoinedOn = DateOnly.Parse(requestedDate) }), default));

        Assert.Equal(new DateOnly(2026, 1, 15), staff.JoinedOn);
        Assert.Empty(store.Payrolls);
        Assert.Equal(0, staff.Revision);
        Assert.Equal(0, store.Saves);
    }

    [Theory]
    [InlineData("Scheduled")]
    [InlineData("Absent")]
    [InlineData("Cancelled")]
    [InlineData("Present")]
    public async Task Teacher_class_history_prevents_conversion_to_manual_office_payroll_even_without_assignments(string status)
    {
        var staff = Member("PerClass"); var store = new FakeStore(staff);
        var classes = new TeacherPayrollClassStore(new TeacherClassSession { TeacherId = staff.Id, Status = status });

        var error = await Assert.ThrowsAsync<FinanceConflictException>(() => new UpdateStaffHandler(store, Clock, store, classes)
            .Handle(new(staff.Id, 0, Profile(staffType: "OfficeStaff", payment: "PerClass")), default));

        Assert.Contains("separate office staff profile", error.Message);
        Assert.Empty(staff.TeachingAssignments);
        Assert.Equal("Teacher", staff.StaffType);
        Assert.Equal(0, staff.Revision);
        Assert.Equal(0, store.Saves);
    }

    [Fact]
    public async Task Teacher_class_history_allows_other_profile_and_rate_corrections()
    {
        var staff = Member("PerClass"); var store = new FakeStore(staff);
        var classes = new TeacherPayrollClassStore(new TeacherClassSession { TeacherId = staff.Id });

        var updated = await new UpdateStaffHandler(store, Clock, store, classes)
            .Handle(new(staff.Id, 0, Profile(payment: "PerClass", rate: 750) with { Phone = "01800000000" }), default);

        Assert.Equal(750, updated.Rate);
        Assert.Equal("01800000000", updated.Phone);
        Assert.Equal("Teacher", updated.StaffType);
        Assert.Equal(1, store.Saves);
    }

    [Fact]
    public async Task Another_teachers_class_history_does_not_block_joining_date_or_role_changes()
    {
        var staff = Member(); var store = new FakeStore(staff);
        var classes = new TeacherPayrollClassStore(new TeacherClassSession { TeacherId = Guid.NewGuid() });

        var updated = await new UpdateStaffHandler(store, Clock, store, classes)
            .Handle(new(staff.Id, 0, Profile(staffType: "OfficeStaff") with { JoinedOn = new(2026, 2, 1) }), default);

        Assert.Equal("OfficeStaff", updated.StaffType);
        Assert.Equal(new DateOnly(2026, 2, 1), updated.JoinedOn);
        Assert.Equal(1, store.Saves);
    }

    [Fact]
    public async Task Office_per_session_payroll_uses_manual_units_and_preserves_contract_snapshot_after_profile_edit()
    {
        var staff = Member("PerClass", 750.25m); staff.StaffType = "OfficeStaff"; var store = new FakeStore(staff);
        var result = await new PrepareStaffPayrollHandler(store, Clock, new TeacherPayrollClassStore()).Handle(new(staff.Id, Guid.NewGuid(), "2026-12", 12), default);
        Assert.Equal(9003m, result.Payroll.Amount);
        Assert.Equal(12, result.Payroll.Units);
        Assert.Equal(1, staff.Revision);
        staff.FullName = "Renamed Person"; staff.Rate = 900; staff.PaymentType = "FixedSalary"; staff.EmploymentType = "FullTime";
        var history = await new GetStaffPayrollHandler(store).Handle(new(result.Payroll.Id), default);
        Assert.Equal("Amina Rahman", history.Payroll.StaffName);
        Assert.Equal("PerClass", history.Payroll.PaymentType);
        Assert.Equal("PartTime", history.Payroll.EmploymentType);
        Assert.Equal(750.25m, history.Payroll.Rate);
        Assert.Equal(9003m, history.Payroll.Amount);
    }

    [Fact]
    public async Task Fixed_salary_requires_exactly_one_unit_and_uses_full_monthly_rate()
    {
        var staff = Member(); var store = new FakeStore(staff);
        await Assert.ThrowsAsync<FinanceInputException>(() => new PrepareStaffPayrollHandler(store, Clock, new TeacherPayrollClassStore()).Handle(new(staff.Id, Guid.NewGuid(), "2026-12", 2), default));
        var result = await new PrepareStaffPayrollHandler(store, Clock, new TeacherPayrollClassStore()).Handle(new(staff.Id, Guid.NewGuid(), "2026-12", 1), default);
        Assert.Equal(15000.50m, result.Payroll.Amount);
        Assert.Equal("2026-12", result.Payroll.Month);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2026-1")]
    [InlineData("2026-13")]
    [InlineData("2026-12-01")]
    [InlineData("1999-12")]
    [InlineData("2027-01")]
    [InlineData("2025-12")]
    public async Task Invalid_future_or_pre_joining_months_have_no_payroll_side_effects(string? month)
    {
        var staff = Member(); var store = new FakeStore(staff);
        await Assert.ThrowsAsync<FinanceInputException>(() => new PrepareStaffPayrollHandler(store, Clock, new TeacherPayrollClassStore()).Handle(new(staff.Id, Guid.NewGuid(), month, 1), default));
        Assert.Empty(store.Payrolls);
        Assert.Equal(0, staff.Revision);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1001)]
    public async Task Office_per_session_count_is_bounded(int units)
    {
        var staff = Member("PerClass", 500); staff.StaffType = "OfficeStaff"; var store = new FakeStore(staff);
        await Assert.ThrowsAsync<FinanceInputException>(() => new PrepareStaffPayrollHandler(store, Clock, new TeacherPayrollClassStore()).Handle(new(staff.Id, Guid.NewGuid(), "2026-12", units), default));
        Assert.Empty(store.Payrolls);
    }

    [Fact]
    public async Task Excessive_rate_times_units_is_rejected_before_inserting_payroll()
    {
        var staff = Member("PerClass", 10000000); staff.StaffType = "OfficeStaff"; var store = new FakeStore(staff);
        await Assert.ThrowsAsync<FinanceInputException>(() => new PrepareStaffPayrollHandler(store, Clock, new TeacherPayrollClassStore()).Handle(new(staff.Id, Guid.NewGuid(), "2026-12", 2), default));
        Assert.Empty(store.Payrolls);
    }

    [Fact]
    public async Task Replaying_prepare_is_idempotent_and_a_different_request_for_same_month_conflicts()
    {
        var staff = Member("PerClass", 500); staff.StaffType = "OfficeStaff"; var store = new FakeStore(staff); var handler = new PrepareStaffPayrollHandler(store, Clock, new TeacherPayrollClassStore());
        var request = new PrepareStaffPayrollCommand(staff.Id, Guid.NewGuid(), "2026-12", 12);
        var first = await handler.Handle(request, default);
        var retry = await handler.Handle(request, default);
        Assert.Equal(first.Payroll.Id, retry.Payroll.Id);
        Assert.Single(store.Payrolls);
        Assert.Equal(1, store.Saves);
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(request with { RequestId = Guid.NewGuid() }, default));
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(request with { Units = 10 }, default));
    }

    [Fact]
    public async Task Original_prepare_retry_still_succeeds_after_unpaid_correction_or_profile_change()
    {
        var staff = Member("PerClass", 500); staff.StaffType = "OfficeStaff"; var store = new FakeStore(staff); var handler = new PrepareStaffPayrollHandler(store, Clock, new TeacherPayrollClassStore());
        var request = new PrepareStaffPayrollCommand(staff.Id, Guid.NewGuid(), "2026-12", 12);
        var first = await handler.Handle(request, default);
        await new UpdateStaffPayrollHandler(store).Handle(new(first.Payroll.Id, 0, 600, 10, "Corrected completed classes"), default);
        staff.IsActive = false; staff.DeactivatedAt = null; staff.PaymentType = "FixedSalary";
        var retry = await handler.Handle(request, default);
        Assert.Equal(10, retry.Payroll.Units);
        Assert.Equal(600, retry.Payroll.Rate);
        Assert.Equal("PerClass", retry.Payroll.PaymentType);
        Assert.Equal("Corrected completed classes", retry.Payroll.AdjustmentReason);
        Assert.Equal(12, Assert.Single(store.Payrolls).OriginalUnits);
    }

    [Fact]
    public async Task Prepare_retry_resolves_concurrent_commit_during_profile_read()
    {
        var staff = Member(); var store = new FakeStore(staff); var request = new PrepareStaffPayrollCommand(staff.Id, Guid.NewGuid(), "2026-12", 1);
        var concurrent = Payroll(staff); concurrent.RequestId = request.RequestId;
        store.OnStaffRead = () => store.Payrolls.Add(concurrent);
        var result = await new PrepareStaffPayrollHandler(store, Clock, new TeacherPayrollClassStore()).Handle(request, default);
        Assert.Equal(concurrent.Id, result.Payroll.Id);
        Assert.Equal(0, store.Saves);
    }

    [Fact]
    public async Task Prepare_retry_resolves_concurrent_commit_visible_only_to_month_lookup()
    {
        var staff = Member(); var store = new FakeStore(staff); var request = new PrepareStaffPayrollCommand(staff.Id, Guid.NewGuid(), "2026-12", 1);
        var concurrent = Payroll(staff); concurrent.RequestId = request.RequestId;
        store.OnMonthRead = () => store.Payrolls.Add(concurrent);
        var result = await new PrepareStaffPayrollHandler(store, Clock, new TeacherPayrollClassStore()).Handle(request, default);
        Assert.Equal(concurrent.Id, result.Payroll.Id);
        Assert.Equal(0, store.Saves);
    }

    [Fact]
    public async Task Inactive_staff_can_finish_owed_month_but_cannot_prepare_a_later_month()
    {
        var staff = Member(); staff.IsActive = false; staff.DeactivatedAt = new DateTimeOffset(2026, 10, 15, 0, 0, 0, TimeSpan.Zero);
        var store = new FakeStore(staff); var handler = new PrepareStaffPayrollHandler(store, Clock, new TeacherPayrollClassStore());
        var owed = await handler.Handle(new(staff.Id, Guid.NewGuid(), "2026-10", 1), default);
        Assert.Equal("2026-10", owed.Payroll.Month);
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(new(staff.Id, Guid.NewGuid(), "2026-11", 1), default));
        var paid = await new RecordStaffPayrollPaymentHandler(store, Clock).Handle(new(owed.Payroll.Id, Guid.NewGuid(), 15000.50m, Today, "Bank"), default);
        Assert.Equal("Paid", paid.Payroll.Status);
    }

    [Fact]
    public async Task Deactivate_and_reactivate_preserve_payroll_and_require_current_revision()
    {
        var staff = Member(); var store = new FakeStore(staff); var payroll = Payroll(staff); store.Payrolls.Add(payroll);
        var handler = new SetStaffActiveHandler(store, Clock);
        var inactive = await handler.Handle(new(staff.Id, 0, false), default);
        Assert.False(inactive.IsActive); Assert.NotNull(inactive.DeactivatedAt);
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(new(staff.Id, 0, true), default));
        var active = await handler.Handle(new(staff.Id, 1, true), default);
        Assert.True(active.IsActive); Assert.Null(active.DeactivatedAt);
        var history = await new GetStaffDetailHandler(store, Clock).Handle(new(staff.Id, 2026), default);
        Assert.Equal(payroll.Id, Assert.Single(history.Payrolls).Id);
    }

    [Fact]
    public async Task Partial_and_final_payments_create_vouchers_and_settle_payroll()
    {
        var staff = Member("PerClass", 250.25m); var store = new FakeStore(staff); var payroll = Payroll(staff, 4); store.Payrolls.Add(payroll);
        var handler = new RecordStaffPayrollPaymentHandler(store, Clock);
        var first = await handler.Handle(new(payroll.Id, Guid.NewGuid(), 300.25m, Today, " bkash ", " TX-001 ", " Staff payment "), default);
        Assert.Equal(700.75m, first.Payroll.Balance); Assert.Equal("Partial", first.Payroll.Status);
        Assert.Equal("bKash", Assert.Single(first.Payments).Method);
        Assert.Equal("TX-001", first.Payments[0].Reference);
        Assert.StartsWith("SAL-20261202-", first.Payments[0].VoucherNo);
        var final = await handler.Handle(new(payroll.Id, Guid.NewGuid(), 700.75m, Today, "Cash"), default);
        Assert.Equal("Paid", final.Payroll.Status); Assert.Equal(0, final.Payroll.Balance); Assert.Equal(2, final.Payments.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(0.001)]
    [InlineData(10000000.01)]
    public async Task Invalid_payments_never_mutate_payroll_or_insert_voucher(decimal amount)
    {
        var staff = Member(); var store = new FakeStore(staff); var payroll = Payroll(staff); store.Payrolls.Add(payroll);
        await Assert.ThrowsAsync<FinanceInputException>(() => new RecordStaffPayrollPaymentHandler(store, Clock)
            .Handle(new(payroll.Id, Guid.NewGuid(), amount, Today, "Cash"), default));
        Assert.Empty(store.Payments); Assert.Equal(0, payroll.PaidAmount); Assert.Equal(0, store.Saves);
    }

    [Fact]
    public async Task Overpayment_and_future_payment_are_rejected_without_changing_saved_totals()
    {
        var staff = Member(); var store = new FakeStore(staff); var payroll = Payroll(staff); payroll.PaidAmount = 100; store.Payrolls.Add(payroll);
        var handler = new RecordStaffPayrollPaymentHandler(store, Clock);
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(new(payroll.Id, Guid.NewGuid(), 15000, Today, "Cash"), default));
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(new(payroll.Id, Guid.NewGuid(), 1, Today.AddDays(1), "Cash"), default));
        Assert.Equal(100, payroll.PaidAmount); Assert.Empty(store.Payments);
    }

    [Fact]
    public async Task Payment_retry_returns_original_voucher_and_rejects_different_payload_reuse()
    {
        var staff = Member(); var store = new FakeStore(staff); var payroll = Payroll(staff); store.Payrolls.Add(payroll);
        var handler = new RecordStaffPayrollPaymentHandler(store, Clock);
        var request = new RecordStaffPayrollPaymentCommand(payroll.Id, Guid.NewGuid(), 500.25m, Today, "Cash");
        var first = await handler.Handle(request, default);
        var second = await handler.Handle(request, default);
        Assert.Equal(first.Payments[0].Id, Assert.Single(second.Payments).Id);
        Assert.Equal(500.25m, second.Payroll.PaidAmount); Assert.Equal(1, store.Saves);
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(request with { Amount = 600 }, default));
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(request with { PayrollId = Guid.NewGuid() }, default));
    }

    [Fact]
    public async Task Payment_retry_resolves_commit_that_occurs_while_loading_the_balance()
    {
        var staff = Member(); var store = new FakeStore(staff); var payroll = Payroll(staff); store.Payrolls.Add(payroll);
        var request = new RecordStaffPayrollPaymentCommand(payroll.Id, Guid.NewGuid(), payroll.Amount, Today, "Cash");
        store.OnPayrollRead = () =>
        {
            payroll.PaidAmount = payroll.Amount;
            store.Payments.Add(new() { PayrollId = payroll.Id, RequestId = request.RequestId, Amount = payroll.Amount, PaidOn = Today, Method = "Cash", VoucherNo = "SAL-CONCURRENT" });
        };
        var result = await new RecordStaffPayrollPaymentHandler(store, Clock).Handle(request, default);
        Assert.Equal("Paid", result.Payroll.Status); Assert.Single(result.Payments); Assert.Equal(0, store.Saves);
    }

    [Fact]
    public async Task Unpaid_payroll_correction_requires_reason_and_expected_revision_then_locks_after_payment()
    {
        var staff = Member("PerClass", 500); var store = new FakeStore(staff); var payroll = Payroll(staff, 12); store.Payrolls.Add(payroll);
        var handler = new UpdateStaffPayrollHandler(store);
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(new(payroll.Id, 0, 600, 10, " "), default));
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(new(payroll.Id, 1, 600, 10, "Correction"), default));
        var corrected = await handler.Handle(new(payroll.Id, 0, 600.25m, 10, " Corrected completed count "), default);
        Assert.Equal(6002.50m, corrected.Payroll.Amount); Assert.Equal("Corrected completed count", corrected.Payroll.AdjustmentReason);
        await new RecordStaffPayrollPaymentHandler(store, Clock).Handle(new(payroll.Id, Guid.NewGuid(), 1, Today, "Cash"), default);
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(new(payroll.Id, payroll.Revision, 400, 10, "Correction"), default));
        Assert.Equal(6002.50m, payroll.Amount);
    }

    [Fact]
    public async Task Correction_uses_snapshotted_fixed_salary_type_instead_of_current_contract()
    {
        var staff = Member(); var store = new FakeStore(staff); var payroll = Payroll(staff); store.Payrolls.Add(payroll); staff.PaymentType = "PerClass";
        await Assert.ThrowsAsync<FinanceInputException>(() => new UpdateStaffPayrollHandler(store).Handle(new(payroll.Id, 0, 500, 10, "Changed classes"), default));
        Assert.Equal(15000.50m, payroll.Amount);
    }

    [Fact]
    public async Task Staff_filters_are_validated_before_store_access_and_preserve_literal_search()
    {
        var store = new FakeStore();
        var handler = new ListStaffHandler(store);
        await handler.Handle(new(" %_! ", "teacher", "parttime", "perclass", false, 2, 25), default);
        Assert.Equal(new StaffFilter("%_!", "Teacher", "PartTime", "PerClass", false, 2, 25), store.LastFilter);
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(new(Page: 0), default));
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(new(PaymentType: "Hourly"), default));
    }

    [Fact]
    public void Ef_model_has_unique_month_request_and_voucher_constraints_and_optimistic_revisions()
    {
        using var db = new AccountsDbContext(new DbContextOptionsBuilder<AccountsDbContext>()
            .UseNpgsql("Host=localhost;Database=translation_only;Username=test;Password=test").Options);
        var payroll = db.Model.FindEntityType(typeof(StaffPayroll))!;
        Assert.True(payroll.FindProperty(nameof(StaffPayroll.Revision))!.IsConcurrencyToken);
        Assert.True(db.Model.FindEntityType(typeof(StaffMember))!.FindProperty(nameof(StaffMember.Revision))!.IsConcurrencyToken);
        Assert.Contains(payroll.GetIndexes(), index => index.IsUnique && index.Properties.Select(property => property.Name).SequenceEqual(["StaffId", "Month"]));
        Assert.Contains(payroll.GetIndexes(), index => index.IsUnique && index.Properties.Count == 1 && index.Properties[0].Name == "RequestId");
        var payment = db.Model.FindEntityType(typeof(StaffPayrollPayment))!;
        Assert.Contains(payment.GetIndexes(), index => index.IsUnique && index.Properties.Count == 1 && index.Properties[0].Name == "RequestId");
        Assert.All(payment.GetForeignKeys(), foreignKey => Assert.Equal(DeleteBehavior.Restrict, foreignKey.DeleteBehavior));
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    internal sealed class FakeStore(params StaffMember[] staff) : IStaffStore, ITeacherAssignmentStore
    {
        public List<StaffMember> Staff { get; } = [..staff];
        public List<StaffPayroll> Payrolls { get; } = [];
        public List<StaffPayrollPayment> Payments { get; } = [];
        public StaffFilter? LastFilter { get; private set; }
        public int Saves { get; private set; }
        public int AssignmentReplacements { get; private set; }
        public Task<bool> HasAssignmentsAsync(Guid staffId, CancellationToken ct = default) =>
            Task.FromResult(Staff.Single(member => member.Id == staffId).TeachingAssignments.Count != 0);
        public Task<TeacherAssignmentData?> ReadAsync(Guid staffId, CancellationToken ct = default)
        {
            var member = Staff.SingleOrDefault(item => item.Id == staffId);
            return Task.FromResult(member is null ? null : new TeacherAssignmentData(member, member.TeachingAssignments));
        }
        public Task ReplaceAsync(Guid staffId, IReadOnlyList<TeacherClassAssignment> assignments, CancellationToken ct = default)
        {
            AssignmentReplacements++;
            Staff.Single(member => member.Id == staffId).TeachingAssignments = [..assignments];
            return Task.CompletedTask;
        }
        public Action? OnStaffRead { get; set; }
        public Action? OnPayrollRead { get; set; }
        public Action? OnMonthRead { get; set; }
        public Task<StaffPageData> ListAsync(StaffFilter filter, CancellationToken ct = default)
        {
            LastFilter = filter;
            return Task.FromResult(new StaffPageData(Staff.Where(member => member.IsActive == filter.IsActive).ToArray(), Staff.Count));
        }
        public Task<StaffMember?> GetStaffAsync(Guid id, CancellationToken ct = default) => Task.FromResult(Staff.SingleOrDefault(member => member.Id == id));
        public Task<StaffMember?> GetStaffForUpdateAsync(Guid id, CancellationToken ct = default)
        {
            var action = OnStaffRead; OnStaffRead = null; action?.Invoke();
            return GetStaffAsync(id, ct);
        }
        public Task<bool> HasPayrollAsync(Guid staffId, CancellationToken ct = default) => Task.FromResult(Payrolls.Any(payroll => payroll.StaffId == staffId));
        public Task<IReadOnlyList<StaffPayroll>> YearPayrollsAsync(Guid staffId, int year, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<StaffPayroll>>(Payrolls.Where(payroll => payroll.StaffId == staffId && payroll.Month.Year == year).ToArray());
        public Task<StaffPayroll?> GetPayrollForUpdateAsync(Guid id, CancellationToken ct = default)
        {
            var action = OnPayrollRead; OnPayrollRead = null; action?.Invoke();
            return Task.FromResult(Payrolls.SingleOrDefault(payroll => payroll.Id == id));
        }
        public Task<StaffPayroll?> PayrollByRequestIdAsync(Guid requestId, CancellationToken ct = default) => Task.FromResult(Payrolls.SingleOrDefault(payroll => payroll.RequestId == requestId));
        public Task<StaffPayroll?> PayrollForMonthAsync(Guid staffId, DateOnly month, CancellationToken ct = default)
        {
            var action = OnMonthRead; OnMonthRead = null; action?.Invoke();
            return Task.FromResult(Payrolls.SingleOrDefault(payroll => payroll.StaffId == staffId && payroll.Month == month));
        }
        public Task<StaffPayrollDetailData?> ReadPayrollDetailAsync(Guid payrollId, CancellationToken ct = default)
        {
            var payroll = Payrolls.SingleOrDefault(payroll => payroll.Id == payrollId);
            return Task.FromResult(payroll is null ? null : new StaffPayrollDetailData(payroll, Payments.Where(payment => payment.PayrollId == payrollId).ToArray()));
        }
        public Task<StaffPayrollPayment?> PaymentByRequestIdAsync(Guid requestId, CancellationToken ct = default) => Task.FromResult(Payments.SingleOrDefault(payment => payment.RequestId == requestId));
        public Task AddStaffAsync(StaffMember staffMember, CancellationToken ct = default) { Staff.Add(staffMember); return Task.CompletedTask; }
        public Task AddPayrollAsync(StaffPayroll payroll, CancellationToken ct = default) { Payrolls.Add(payroll); return Task.CompletedTask; }
        public Task AddPaymentAsync(StaffPayrollPayment payment, CancellationToken ct = default) { Payments.Add(payment); return Task.CompletedTask; }
        public Task<int> SaveChangesAsync(CancellationToken ct = default) { Saves++; return Task.FromResult(1); }
        public void ClearChanges() { }
    }
}
