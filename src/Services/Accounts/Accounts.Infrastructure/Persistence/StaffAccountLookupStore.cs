using Coaching.Accounts.Application;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Accounts.Infrastructure;

public sealed class StaffAccountLookupStore(AccountsDbContext db) : IStaffAccountLookupStore
{
    public async Task<IReadOnlyList<StaffAccountReference>> SearchAsync(string search, string staffType, CancellationToken ct)
    {
        var pattern = "%" + search.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
        return await db.StaffMembers.AsNoTracking()
            .Where(staff => staff.IsActive && staff.StaffType == staffType
                && (EF.Functions.ILike(staff.StaffNo, pattern, "\\") || EF.Functions.ILike(staff.FullName, pattern, "\\")))
            .OrderBy(staff => staff.FullName).ThenBy(staff => staff.StaffNo).ThenBy(staff => staff.Id)
            .Take(20)
            .Select(staff => new StaffAccountReference(staff.Id, staff.StaffNo, staff.FullName, staff.StaffType, staff.IsActive))
            .ToListAsync(ct);
    }

    public Task<StaffAccountReference?> GetAsync(Guid id, CancellationToken ct) =>
        db.StaffMembers.AsNoTracking().Where(staff => staff.Id == id)
            .Select(staff => new StaffAccountReference(staff.Id, staff.StaffNo, staff.FullName, staff.StaffType, staff.IsActive))
            .SingleOrDefaultAsync(ct);
}
