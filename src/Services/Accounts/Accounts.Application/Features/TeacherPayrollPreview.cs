using Coaching.Accounts.Domain;
using MediatR;

namespace Coaching.Accounts.Application.Features;

public sealed record TeacherPayrollPreview(Guid TeacherId, string Month, int VerifiedClasses,
    int PendingClasses, int TotalClasses, bool IsPastMonth, bool HasPayroll,
    bool IsAttendanceBasedPayroll, bool CanPrepare);

public sealed record GetTeacherPayrollPreviewQuery(Guid TeacherId, string? Month) : IRequest<TeacherPayrollPreview>;

public sealed class GetTeacherPayrollPreviewHandler(IStaffStore store, ITeacherClassStore teacherClasses, TimeProvider clock)
    : IRequestHandler<GetTeacherPayrollPreviewQuery, TeacherPayrollPreview>
{
    public async Task<TeacherPayrollPreview> Handle(GetTeacherPayrollPreviewQuery query, CancellationToken ct)
    {
        StaffInput.Id(query.TeacherId, "teacherId");
        var month = StaffInput.Month(query.Month);
        var staff = await store.GetStaffAsync(query.TeacherId, ct)
            ?? throw new FinanceNotFoundException("Staff member was not found.");
        var payroll = await store.PayrollForMonthAsync(staff.Id, month, ct);
        var today = FinanceReports.Today(clock);
        var isPastMonth = month < new DateOnly(today.Year, today.Month, 1);
        var sessions = staff.StaffType == "Teacher"
            ? await teacherClasses.MonthForPayrollAsync(staff.Id, month, ct) : [];
        TeacherPayrollReports.RequireMonthScope(sessions, staff.Id, month);
        var verified = sessions.Count(TeacherPayrollReports.IsVerified);
        var pending = sessions.Count(TeacherPayrollReports.IsPending);
        var withinEmployment = month >= new DateOnly(staff.JoinedOn.Year, staff.JoinedOn.Month, 1)
            && (staff.IsActive || (staff.DeactivatedAt is { } inactiveAt && month <= StaffReports.MonthOf(inactiveAt)));
        var canPrepare = staff.StaffType == "Teacher" && staff.PaymentType == "PerClass"
            && isPastMonth && withinEmployment && payroll is null && pending == 0
            && verified is > 0 and <= 1000 && staff.Rate * verified <= 10_000_000
            && sessions.Where(TeacherPayrollReports.IsVerified).All(session => session.PayrollId is null);
        return new(staff.Id, month.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture), verified,
            pending, sessions.Count, isPastMonth, payroll is not null, payroll?.IsAttendanceBased ?? false, canPrepare);
    }
}

internal static class TeacherPayrollReports
{
    public static bool IsVerified(TeacherClassSession session) => session.IsCompleted
        && (session.Status is "Present" or "Late") && session.VerifiedAt is not null
        && session.VerifiedById is { } verifier && verifier != Guid.Empty;
    public static bool IsPending(TeacherClassSession session) => !IsVerified(session) && session.Status is not ("Absent" or "Cancelled");

    public static void RequireMonthScope(IReadOnlyList<TeacherClassSession> sessions, Guid teacherId, DateOnly month)
    {
        if (sessions.Any(session => session.TeacherId != teacherId || session.ClassDate < month || session.ClassDate >= month.AddMonths(1))
            || sessions.Select(session => session.Id).Distinct().Count() != sessions.Count)
            throw new FinanceDependencyException("The teacher class register could not be verified for this payroll month.");
    }
}
