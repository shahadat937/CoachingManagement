using System.Globalization;
using Coaching.Accounts.Domain;
using MediatR;

namespace Coaching.Accounts.Application.Features;

public sealed record StaffDto(Guid Id, string StaffNo, string FullName, string StaffType,
    string EmploymentType, string PaymentType, decimal Rate, string? Phone, string? Designation,
    DateOnly JoinedOn, bool IsActive, DateTimeOffset? DeactivatedAt, int Revision, DateTimeOffset CreatedAt);
public sealed record StaffPage(IReadOnlyList<StaffDto> Items, int TotalCount, int Page, int PageSize, int TotalPages);
public sealed record StaffDetail(StaffDto Staff, IReadOnlyList<PayrollDto> Payrolls, int Year);
public sealed record PayrollDto(Guid Id, Guid StaffId, string StaffNo, string StaffName, string StaffType,
    string EmploymentType, string PaymentType, string Month, decimal Rate, int Units, decimal Amount,
    decimal PaidAmount, decimal Balance, string Status, int Revision, DateTimeOffset CreatedAt, string? AdjustmentReason,
    bool IsAttendanceBased = false);
public sealed record PayrollPaymentDto(Guid Id, Guid RequestId, string VoucherNo, decimal Amount,
    DateOnly PaidOn, string Method, string? Reference, string? Notes, DateTimeOffset CreatedAt);
public sealed record PayrollDetail(PayrollDto Payroll, IReadOnlyList<PayrollPaymentDto> Payments);
public sealed record StaffProfileInput(string? StaffNo, string? FullName, string? StaffType,
    string? EmploymentType, string? PaymentType, decimal Rate, string? Phone, string? Designation, DateOnly JoinedOn);

public sealed record ListStaffQuery(string? Search = null, string? StaffType = null, string? EmploymentType = null,
    string? PaymentType = null, bool IsActive = true, int Page = 1, int PageSize = 10) : IRequest<StaffPage>;
public sealed class ListStaffHandler(IStaffStore store) : IRequestHandler<ListStaffQuery, StaffPage>
{
    public async Task<StaffPage> Handle(ListStaffQuery query, CancellationToken ct)
    {
        if (query.Page is < 1 or > 1_000_000) throw new FinanceInputException("page", "Page must be between 1 and 1000000.");
        if (query.PageSize is < 1 or > 100) throw new FinanceInputException("pageSize", "Page size must be between 1 and 100.");
        var filter = new StaffFilter(FinanceInput.OptionalText(query.Search, 100, "search"),
            StaffInput.Choice(query.StaffType, ["Teacher", "OfficeStaff"], "staffType", optional: true),
            StaffInput.Choice(query.EmploymentType, ["FullTime", "PartTime"], "employmentType", optional: true),
            StaffInput.Choice(query.PaymentType, ["FixedSalary", "PerClass"], "paymentType", optional: true),
            query.IsActive, query.Page, query.PageSize);
        var data = await store.ListAsync(filter, ct);
        return new(data.Items.Select(StaffReports.Staff).ToArray(), data.TotalCount, query.Page, query.PageSize,
            (int)Math.Ceiling(data.TotalCount / (double)query.PageSize));
    }
}

public sealed record CreateStaffCommand(StaffProfileInput Profile) : IRequest<StaffDto>;
public sealed class CreateStaffHandler(IStaffStore store, TimeProvider clock) : IRequestHandler<CreateStaffCommand, StaffDto>
{
    public async Task<StaffDto> Handle(CreateStaffCommand command, CancellationToken ct)
    {
        var profile = StaffInput.Profile(command.Profile, FinanceReports.Today(clock));
        var staff = new StaffMember();
        StaffInput.Apply(staff, profile);
        await store.AddStaffAsync(staff, ct);
        await store.SaveChangesAsync(ct);
        return StaffReports.Staff(staff);
    }
}

public sealed record UpdateStaffCommand(Guid Id, int Revision, StaffProfileInput Profile) : IRequest<StaffDto>;
public sealed class UpdateStaffHandler(IStaffStore store, TimeProvider clock, ITeacherAssignmentStore teachingAssignments,
    ITeacherClassStore teacherClasses) : IRequestHandler<UpdateStaffCommand, StaffDto>
{
    public async Task<StaffDto> Handle(UpdateStaffCommand command, CancellationToken ct)
    {
        StaffInput.Id(command.Id, "staffId");
        var profile = StaffInput.Profile(command.Profile, FinanceReports.Today(clock));
        var staff = await store.GetStaffForUpdateAsync(command.Id, ct) ?? throw new FinanceNotFoundException("Staff member was not found.");
        StaffInput.Revision(staff.Revision, command.Revision);
        var joiningDateChanged = profile.JoinedOn != staff.JoinedOn;
        var changingTeacherToOfficeStaff = staff.StaffType == "Teacher" && profile.StaffType != "Teacher";
        if (joiningDateChanged && await store.HasPayrollAsync(staff.Id, ct))
            throw new FinanceConflictException("The joining date cannot be changed after payroll has been prepared.");
        var hasClassHistory = (joiningDateChanged || changingTeacherToOfficeStaff)
            && await teacherClasses.HasHistoryAsync(staff.Id, ct);
        if (joiningDateChanged && hasClassHistory)
            throw new FinanceConflictException("The joining date cannot be changed after teacher class history has been recorded.");
        if (changingTeacherToOfficeStaff && hasClassHistory)
            throw new FinanceConflictException("This teacher has class history. Keep this teacher profile and create a separate office staff profile.");
        if (changingTeacherToOfficeStaff && await teachingAssignments.HasAssignmentsAsync(staff.Id, ct))
            throw new FinanceConflictException("Remove this teacher's teaching assignments before changing to office staff.");
        StaffInput.Apply(staff, profile);
        staff.Revision++;
        await store.SaveChangesAsync(ct);
        return StaffReports.Staff(staff);
    }
}

public sealed record SetStaffActiveCommand(Guid Id, int Revision, bool IsActive) : IRequest<StaffDto>;
public sealed class SetStaffActiveHandler(IStaffStore store, TimeProvider clock) : IRequestHandler<SetStaffActiveCommand, StaffDto>
{
    public async Task<StaffDto> Handle(SetStaffActiveCommand command, CancellationToken ct)
    {
        StaffInput.Id(command.Id, "staffId");
        var staff = await store.GetStaffForUpdateAsync(command.Id, ct) ?? throw new FinanceNotFoundException("Staff member was not found.");
        StaffInput.Revision(staff.Revision, command.Revision);
        if (staff.IsActive != command.IsActive)
        {
            staff.IsActive = command.IsActive;
            staff.DeactivatedAt = command.IsActive ? null : clock.GetUtcNow();
            staff.Revision++;
            await store.SaveChangesAsync(ct);
        }
        return StaffReports.Staff(staff);
    }
}

public sealed record GetStaffDetailQuery(Guid Id, int? Year = null) : IRequest<StaffDetail>;
public sealed class GetStaffDetailHandler(IStaffStore store, TimeProvider clock) : IRequestHandler<GetStaffDetailQuery, StaffDetail>
{
    public async Task<StaffDetail> Handle(GetStaffDetailQuery query, CancellationToken ct)
    {
        StaffInput.Id(query.Id, "staffId");
        var year = query.Year ?? FinanceReports.Today(clock).Year;
        if (year is < 2000 or > 2100) throw new FinanceInputException("year", "Year must be between 2000 and 2100.");
        var staff = await store.GetStaffAsync(query.Id, ct) ?? throw new FinanceNotFoundException("Staff member was not found.");
        return new(StaffReports.Staff(staff), (await store.YearPayrollsAsync(staff.Id, year, ct)).Select(StaffReports.Payroll).ToArray(), year);
    }
}

public sealed record PrepareStaffPayrollCommand(Guid StaffId, Guid RequestId, string? Month, int Units) : IRequest<PayrollDetail>;
public sealed class PrepareStaffPayrollHandler(IStaffStore store, TimeProvider clock, ITeacherClassStore teacherClasses)
    : IRequestHandler<PrepareStaffPayrollCommand, PayrollDetail>
{
    public async Task<PayrollDetail> Handle(PrepareStaffPayrollCommand command, CancellationToken ct)
    {
        StaffInput.Id(command.StaffId, "staffId");
        StaffInput.Id(command.RequestId, "requestId");
        var month = StaffInput.Month(command.Month);
        if (command.Units is < 0 or > 1000) throw new FinanceInputException("units", "Use verified teacher classes or enter between 1 and 1000 completed work sessions.");
        var existing = await store.PayrollByRequestIdAsync(command.RequestId, ct);
        if (existing is not null) return await ReplayAsync(existing, command, month, ct);
        var staff = await store.GetStaffForUpdateAsync(command.StaffId, ct) ?? throw new FinanceNotFoundException("Staff member was not found.");
        // Resolve a matching request that committed while this caller read the profile.
        existing = await store.PayrollByRequestIdAsync(command.RequestId, ct);
        if (existing is not null) return await ReplayAsync(existing, command, month, ct);
        var today = FinanceReports.Today(clock);
        if (month > new DateOnly(today.Year, today.Month, 1)) throw new FinanceInputException("month", "Future payroll months cannot be prepared.");
        if (month < new DateOnly(staff.JoinedOn.Year, staff.JoinedOn.Month, 1)) throw new FinanceInputException("month", "Payroll cannot be prepared before the joining month.");
        if (!staff.IsActive && (staff.DeactivatedAt is null || month > StaffReports.MonthOf(staff.DeactivatedAt.Value)))
            throw new FinanceConflictException("Payroll cannot be prepared after this staff member's inactive month.");
        var existingMonth = await store.PayrollForMonthAsync(staff.Id, month, ct);
        if (existingMonth is not null)
        {
            if (existingMonth.RequestId == command.RequestId) return await ReplayAsync(existingMonth, command, month, ct);
            throw new FinanceConflictException("Payroll has already been prepared for this staff member and month.");
        }
        var attendanceBased = staff.StaffType == "Teacher" && staff.PaymentType == "PerClass";
        var units = command.Units;
        IReadOnlyList<TeacherClassSession> verifiedClasses = [];
        if (attendanceBased)
        {
            if (month >= new DateOnly(today.Year, today.Month, 1))
                throw new FinanceInputException("month", "Verified class payroll can be prepared after the month has ended.");
            var sessions = await teacherClasses.MonthForPayrollAsync(staff.Id, month, ct);
            TeacherPayrollReports.RequireMonthScope(sessions, staff.Id, month);
            if (sessions.Any(TeacherPayrollReports.IsPending))
                throw new FinanceConflictException("Finish attendance and verify completed classes for this month before preparing payroll.");
            verifiedClasses = sessions.Where(TeacherPayrollReports.IsVerified).ToArray();
            if (verifiedClasses.Count == 0)
                throw new FinanceConflictException("There are no verified completed classes for this teacher and month.");
            if (verifiedClasses.Any(session => session.PayrollId is not null))
                throw new FinanceConflictException("A verified class is already included in another payroll. Reload and check the month.");
            units = verifiedClasses.Count;
        }
        var amount = StaffInput.PayrollAmount(staff.PaymentType, staff.Rate, units);
        var payroll = new StaffPayroll
        {
            StaffId = staff.Id, RequestId = command.RequestId, StaffNo = staff.StaffNo, StaffName = staff.FullName,
            StaffType = staff.StaffType, EmploymentType = staff.EmploymentType, PaymentType = staff.PaymentType,
            Month = month, Rate = staff.Rate, Units = units, OriginalUnits = command.Units, Amount = amount,
            IsAttendanceBased = attendanceBased,
        };
        foreach (var session in verifiedClasses)
        {
            session.PayrollId = payroll.Id;
            session.Revision++;
        }
        await store.AddPayrollAsync(payroll, ct);
        // Preparing and editing a contract must agree on the same profile revision.
        staff.Revision++;
        try { await store.SaveChangesAsync(ct); }
        catch (FinanceConflictException)
        {
            store.ClearChanges();
            var concurrent = await store.PayrollByRequestIdAsync(command.RequestId, ct);
            if (concurrent is null) throw;
            return await ReplayAsync(concurrent, command, month, ct);
        }
        return await StaffReports.ReadPayrollAsync(store, payroll.Id, ct);
    }

    private async Task<PayrollDetail> ReplayAsync(StaffPayroll existing, PrepareStaffPayrollCommand command, DateOnly month, CancellationToken ct)
    {
        if (existing.StaffId != command.StaffId || existing.Month != month || existing.OriginalUnits != command.Units)
            throw new FinanceConflictException("This payroll request ID was already used for a different payroll.");
        return await StaffReports.ReadPayrollAsync(store, existing.Id, ct);
    }
}

public sealed record GetStaffPayrollQuery(Guid Id) : IRequest<PayrollDetail>;
public sealed class GetStaffPayrollHandler(IStaffStore store) : IRequestHandler<GetStaffPayrollQuery, PayrollDetail>
{
    public Task<PayrollDetail> Handle(GetStaffPayrollQuery query, CancellationToken ct)
    {
        StaffInput.Id(query.Id, "payrollId");
        return StaffReports.ReadPayrollAsync(store, query.Id, ct);
    }
}

public sealed record UpdateStaffPayrollCommand(Guid Id, int Revision, decimal Rate, int Units, string? Reason) : IRequest<PayrollDetail>;
public sealed class UpdateStaffPayrollHandler(IStaffStore store) : IRequestHandler<UpdateStaffPayrollCommand, PayrollDetail>
{
    public async Task<PayrollDetail> Handle(UpdateStaffPayrollCommand command, CancellationToken ct)
    {
        StaffInput.Id(command.Id, "payrollId");
        var reason = FinanceInput.RequiredText(command.Reason, 2, 500, "reason");
        var payroll = await store.GetPayrollForUpdateAsync(command.Id, ct) ?? throw new FinanceNotFoundException("Payroll was not found.");
        StaffInput.Revision(payroll.Revision, command.Revision);
        if (payroll.PaidAmount > 0) throw new FinanceConflictException("Payroll cannot be corrected after a payment has been recorded.");
        if (payroll.IsAttendanceBased && command.Units != payroll.Units)
            throw new FinanceConflictException("Verified class counts are locked to the teacher class register and cannot be changed in payroll.");
        var amount = StaffInput.PayrollAmount(payroll.PaymentType, command.Rate, command.Units);
        payroll.Rate = command.Rate;
        payroll.Units = command.Units;
        payroll.Amount = amount;
        payroll.AdjustmentReason = reason;
        payroll.Revision++;
        await store.SaveChangesAsync(ct);
        return await StaffReports.ReadPayrollAsync(store, payroll.Id, ct);
    }
}

public sealed record RecordStaffPayrollPaymentCommand(Guid PayrollId, Guid RequestId, decimal Amount,
    DateOnly PaidOn, string? Method, string? Reference = null, string? Notes = null) : IRequest<PayrollDetail>;
public sealed class RecordStaffPayrollPaymentHandler(IStaffStore store, TimeProvider clock)
    : IRequestHandler<RecordStaffPayrollPaymentCommand, PayrollDetail>
{
    public async Task<PayrollDetail> Handle(RecordStaffPayrollPaymentCommand command, CancellationToken ct)
    {
        StaffInput.Id(command.PayrollId, "payrollId");
        StaffInput.Id(command.RequestId, "requestId");
        FinanceInput.Money(command.Amount, "amount");
        FinanceInput.Date(command.PaidOn, "paidOn");
        if (command.PaidOn > FinanceReports.Today(clock)) throw new FinanceInputException("paidOn", "Payment date cannot be in the future.");
        var method = FinanceInput.Method(command.Method);
        var reference = FinanceInput.OptionalText(command.Reference, 100, "reference");
        var notes = FinanceInput.OptionalText(command.Notes, 500, "notes");
        var existing = await store.PaymentByRequestIdAsync(command.RequestId, ct);
        if (existing is not null) return await ReplayAsync(existing, command, method, reference, notes, ct);
        var payroll = await store.GetPayrollForUpdateAsync(command.PayrollId, ct) ?? throw new FinanceNotFoundException("Payroll was not found.");
        existing = await store.PaymentByRequestIdAsync(command.RequestId, ct);
        if (existing is not null) return await ReplayAsync(existing, command, method, reference, notes, ct);
        if (command.Amount > payroll.Amount - payroll.PaidAmount)
            throw new FinanceConflictException("Payment exceeds the outstanding payroll balance. Reload and check the balance.");
        var payment = new StaffPayrollPayment
        {
            PayrollId = payroll.Id, RequestId = command.RequestId, Amount = command.Amount,
            PaidOn = command.PaidOn, Method = method, Reference = reference, Notes = notes,
        };
        payment.VoucherNo = $"SAL-{FinanceReports.Today(clock):yyyyMMdd}-{payment.Id:N}";
        await store.AddPaymentAsync(payment, ct);
        payroll.PaidAmount += payment.Amount;
        payroll.Revision++;
        try { await store.SaveChangesAsync(ct); }
        catch (FinanceConflictException)
        {
            store.ClearChanges();
            var concurrent = await store.PaymentByRequestIdAsync(command.RequestId, ct);
            if (concurrent is null) throw;
            return await ReplayAsync(concurrent, command, method, reference, notes, ct);
        }
        return await StaffReports.ReadPayrollAsync(store, payroll.Id, ct);
    }

    private async Task<PayrollDetail> ReplayAsync(StaffPayrollPayment existing, RecordStaffPayrollPaymentCommand command,
        string method, string? reference, string? notes, CancellationToken ct)
    {
        if (existing.PayrollId != command.PayrollId || existing.Amount != command.Amount || existing.PaidOn != command.PaidOn
            || existing.Method != method || existing.Reference != reference || existing.Notes != notes)
            throw new FinanceConflictException("This payment request ID was already used for a different payroll payment.");
        return await StaffReports.ReadPayrollAsync(store, existing.PayrollId, ct);
    }
}

public static class StaffReports
{
    private static readonly TimeZoneInfo BusinessZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Dhaka");
    public static DateOnly MonthOf(DateTimeOffset value)
    {
        var local = TimeZoneInfo.ConvertTime(value, BusinessZone);
        return new(local.Year, local.Month, 1);
    }
    public static StaffDto Staff(StaffMember staff) => new(staff.Id, staff.StaffNo, staff.FullName,
        staff.StaffType, staff.EmploymentType, staff.PaymentType, staff.Rate, staff.Phone, staff.Designation,
        staff.JoinedOn, staff.IsActive, staff.DeactivatedAt, staff.Revision, staff.CreatedAt);
    public static PayrollDto Payroll(StaffPayroll payroll) => new(payroll.Id, payroll.StaffId, payroll.StaffNo,
        payroll.StaffName, payroll.StaffType, payroll.EmploymentType, payroll.PaymentType,
        payroll.Month.ToString("yyyy-MM", CultureInfo.InvariantCulture), payroll.Rate, payroll.Units,
        payroll.Amount, payroll.PaidAmount, Math.Max(0, payroll.Amount - payroll.PaidAmount),
        payroll.PaidAmount >= payroll.Amount ? "Paid" : payroll.PaidAmount > 0 ? "Partial" : "Unpaid",
        payroll.Revision, payroll.CreatedAt, payroll.AdjustmentReason, payroll.IsAttendanceBased);
    public static async Task<PayrollDetail> ReadPayrollAsync(IStaffStore store, Guid id, CancellationToken ct)
    {
        var detail = await store.ReadPayrollDetailAsync(id, ct) ?? throw new FinanceNotFoundException("Payroll was not found.");
        return new(Payroll(detail.Payroll), detail.Payments.OrderByDescending(payment => payment.PaidOn)
            .ThenByDescending(payment => payment.CreatedAt).ThenBy(payment => payment.Id)
            .Select(payment => new PayrollPaymentDto(payment.Id, payment.RequestId, payment.VoucherNo,
                payment.Amount, payment.PaidOn, payment.Method, payment.Reference, payment.Notes, payment.CreatedAt)).ToArray());
    }
}

internal static class StaffInput
{
    public static void Id(Guid id, string field)
    {
        if (id == Guid.Empty) throw new FinanceInputException(field, "Select a valid record.");
    }
    public static void Revision(int actual, int expected)
    {
        if (expected < 0 || actual != expected) throw new FinanceConflictException("This record was changed by another request. Reload and try again.");
    }
    public static string? Choice(string? input, string[] choices, string field, bool optional = false)
    {
        var value = input?.Trim();
        if (optional && string.IsNullOrEmpty(value)) return null;
        return choices.FirstOrDefault(choice => choice.Equals(value, StringComparison.OrdinalIgnoreCase))
            ?? throw new FinanceInputException(field, $"Select a valid {field}.");
    }
    public static StaffProfileInput Profile(StaffProfileInput input, DateOnly today)
    {
        if (input is null) throw new FinanceInputException("staff", "Staff details are required.");
        FinanceInput.Money(input.Rate, "rate");
        FinanceInput.Date(input.JoinedOn, "joinedOn");
        if (input.JoinedOn > today) throw new FinanceInputException("joinedOn", "Joining date cannot be in the future.");
        return new(FinanceInput.RequiredText(input.StaffNo, 1, 32, "staffNo").ToUpperInvariant(),
            FinanceInput.RequiredText(input.FullName, 2, 256, "fullName"),
            Choice(input.StaffType, ["Teacher", "OfficeStaff"], "staffType"),
            Choice(input.EmploymentType, ["FullTime", "PartTime"], "employmentType"),
            Choice(input.PaymentType, ["FixedSalary", "PerClass"], "paymentType"), input.Rate,
            FinanceInput.OptionalText(input.Phone, 32, "phone"), FinanceInput.OptionalText(input.Designation, 100, "designation"), input.JoinedOn);
    }
    public static void Apply(StaffMember staff, StaffProfileInput profile)
    {
        staff.StaffNo = profile.StaffNo!; staff.FullName = profile.FullName!; staff.StaffType = profile.StaffType!;
        staff.EmploymentType = profile.EmploymentType!; staff.PaymentType = profile.PaymentType!;
        staff.Rate = profile.Rate; staff.Phone = profile.Phone; staff.Designation = profile.Designation; staff.JoinedOn = profile.JoinedOn;
    }
    public static DateOnly Month(string? value)
    {
        if (value is null || value.Length != 7 || !DateOnly.TryParseExact(value + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var month) || month.Year is < 2000 or > 2100)
            throw new FinanceInputException("month", "Choose a payroll month between 2000 and 2100.");
        return month;
    }
    public static decimal PayrollAmount(string paymentType, decimal rate, int units)
    {
        FinanceInput.Money(rate, "rate");
        if (units is < 1 or > 1000 || (paymentType == "FixedSalary" && units != 1))
            throw new FinanceInputException("units", "Use one unit for a fixed salary, or between 1 and 1000 completed classes or work sessions.");
        var amount = rate * units;
        FinanceInput.Money(amount, "amount");
        return amount;
    }
}
