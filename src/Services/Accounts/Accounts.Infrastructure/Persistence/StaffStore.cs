using Coaching.Accounts.Application;
using Coaching.Accounts.Application.Features;
using Coaching.Accounts.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Coaching.Accounts.Infrastructure;

public sealed class StaffStore(AccountsDbContext db) : IStaffStore
{
    public async Task<StaffPageData> ListAsync(StaffFilter filter, CancellationToken ct = default)
    {
        var query = db.StaffMembers.AsNoTracking().Where(staff => staff.IsActive == filter.IsActive);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = "%" + filter.Search.Replace("!", "!!").Replace("%", "!%").Replace("_", "!_") + "%";
            query = query.Where(staff => EF.Functions.ILike(staff.StaffNo, pattern, "!")
                || EF.Functions.ILike(staff.FullName, pattern, "!")
                || (staff.Phone != null && EF.Functions.ILike(staff.Phone, pattern, "!"))
                || (staff.Designation != null && EF.Functions.ILike(staff.Designation, pattern, "!")));
        }
        if (filter.StaffType is not null) query = query.Where(staff => staff.StaffType == filter.StaffType);
        if (filter.EmploymentType is not null) query = query.Where(staff => staff.EmploymentType == filter.EmploymentType);
        if (filter.PaymentType is not null) query = query.Where(staff => staff.PaymentType == filter.PaymentType);
        var count = await query.CountAsync(ct);
        var items = await query.OrderBy(staff => staff.FullName).ThenBy(staff => staff.StaffNo).ThenBy(staff => staff.Id)
            .Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize).ToListAsync(ct);
        return new(items, count);
    }

    public Task<StaffMember?> GetStaffAsync(Guid id, CancellationToken ct = default) =>
        db.StaffMembers.AsNoTracking().SingleOrDefaultAsync(staff => staff.Id == id, ct);
    public Task<StaffMember?> GetStaffForUpdateAsync(Guid id, CancellationToken ct = default) =>
        db.StaffMembers.SingleOrDefaultAsync(staff => staff.Id == id, ct);
    public Task<bool> HasPayrollAsync(Guid staffId, CancellationToken ct = default) => db.StaffPayrolls.AnyAsync(payroll => payroll.StaffId == staffId, ct);
    public async Task<IReadOnlyList<StaffPayroll>> YearPayrollsAsync(Guid staffId, int year, CancellationToken ct = default) =>
        await db.StaffPayrolls.AsNoTracking().Where(payroll => payroll.StaffId == staffId && payroll.Month >= new DateOnly(year, 1, 1)
            && payroll.Month <= new DateOnly(year, 12, 1)).OrderByDescending(payroll => payroll.Month).ThenBy(payroll => payroll.Id).ToListAsync(ct);
    public Task<StaffPayroll?> GetPayrollForUpdateAsync(Guid id, CancellationToken ct = default) =>
        db.StaffPayrolls.SingleOrDefaultAsync(payroll => payroll.Id == id, ct);
    public Task<StaffPayroll?> PayrollByRequestIdAsync(Guid requestId, CancellationToken ct = default) =>
        db.StaffPayrolls.AsNoTracking().SingleOrDefaultAsync(payroll => payroll.RequestId == requestId, ct);
    public Task<StaffPayroll?> PayrollForMonthAsync(Guid staffId, DateOnly month, CancellationToken ct = default) =>
        db.StaffPayrolls.AsNoTracking().SingleOrDefaultAsync(payroll => payroll.StaffId == staffId && payroll.Month == month, ct);
    public async Task<StaffPayrollDetailData?> ReadPayrollDetailAsync(Guid payrollId, CancellationToken ct = default)
    {
        var data = await db.StaffPayrolls.AsNoTracking().Where(payroll => payroll.Id == payrollId)
            .Select(payroll => new
            {
                Payroll = payroll,
                Payments = db.StaffPayrollPayments.Where(payment => payment.PayrollId == payroll.Id)
                    .OrderByDescending(payment => payment.PaidOn).ThenByDescending(payment => payment.CreatedAt).ThenBy(payment => payment.Id).ToList(),
            }).AsSingleQuery().SingleOrDefaultAsync(ct);
        return data is null ? null : new(data.Payroll, data.Payments);
    }
    public Task<StaffPayrollPayment?> PaymentByRequestIdAsync(Guid requestId, CancellationToken ct = default) =>
        db.StaffPayrollPayments.AsNoTracking().SingleOrDefaultAsync(payment => payment.RequestId == requestId, ct);
    public async Task AddStaffAsync(StaffMember staff, CancellationToken ct = default) => await db.StaffMembers.AddAsync(staff, ct);
    public async Task AddPayrollAsync(StaffPayroll payroll, CancellationToken ct = default) => await db.StaffPayrolls.AddAsync(payroll, ct);
    public async Task AddPaymentAsync(StaffPayrollPayment payment, CancellationToken ct = default) => await db.StaffPayrollPayments.AddAsync(payment, ct);
    public void ClearChanges() => db.ChangeTracker.Clear();
    public async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        try { return await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            throw new FinanceConflictException("This staff or payroll record was changed by another request. Reload and try again.");
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: "23505" })
        {
            throw new FinanceConflictException("This staff number, monthly payroll or payment request already exists. Reload and check before trying again.");
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: "23514" })
        {
            throw new FinanceConflictException("This change would create invalid payroll values. Reload and check the amount and units.");
        }
    }
}
