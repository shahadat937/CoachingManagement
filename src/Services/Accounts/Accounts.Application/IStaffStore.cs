using Coaching.Accounts.Domain;

namespace Coaching.Accounts.Application;

public interface IStaffStore
{
    Task<StaffPageData> ListAsync(StaffFilter filter, CancellationToken ct = default);
    Task<StaffMember?> GetStaffAsync(Guid id, CancellationToken ct = default);
    Task<StaffMember?> GetStaffForUpdateAsync(Guid id, CancellationToken ct = default);
    Task<bool> HasPayrollAsync(Guid staffId, CancellationToken ct = default);
    Task<IReadOnlyList<StaffPayroll>> YearPayrollsAsync(Guid staffId, int year, CancellationToken ct = default);
    Task<StaffPayroll?> GetPayrollForUpdateAsync(Guid id, CancellationToken ct = default);
    Task<StaffPayroll?> PayrollByRequestIdAsync(Guid requestId, CancellationToken ct = default);
    Task<StaffPayroll?> PayrollForMonthAsync(Guid staffId, DateOnly month, CancellationToken ct = default);
    Task<StaffPayrollDetailData?> ReadPayrollDetailAsync(Guid payrollId, CancellationToken ct = default);
    Task<StaffPayrollPayment?> PaymentByRequestIdAsync(Guid requestId, CancellationToken ct = default);
    Task AddStaffAsync(StaffMember staff, CancellationToken ct = default);
    Task AddPayrollAsync(StaffPayroll payroll, CancellationToken ct = default);
    Task AddPaymentAsync(StaffPayrollPayment payment, CancellationToken ct = default);
    Task<int> SaveChangesAsync(CancellationToken ct = default);
    void ClearChanges();
}

public sealed record StaffFilter(string? Search, string? StaffType, string? EmploymentType,
    string? PaymentType, bool IsActive, int Page, int PageSize);
public sealed record StaffPageData(IReadOnlyList<StaffMember> Items, int TotalCount);
public sealed record StaffPayrollDetailData(StaffPayroll Payroll, IReadOnlyList<StaffPayrollPayment> Payments);
