using Coaching.Accounts.Application.Features;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Accounts.Infrastructure;

public sealed class WorkspaceSearchStore(AccountsDbContext db) : IWorkspaceSearchStore
{
    public async Task<IReadOnlyList<DirectorySearchMatch>> EmployeesAsync(string search, int limit, CancellationToken ct) =>
        await EmployeesQuery(search, limit).ToListAsync(ct);
    public async Task<IReadOnlyList<DirectorySearchMatch>> InvoicesAsync(string search, int limit, CancellationToken ct) =>
        await InvoicesQuery(search, limit).ToListAsync(ct);

    internal IQueryable<DirectorySearchMatch> EmployeesQuery(string search, int limit)
    {
        var pattern = "%" + WorkspaceSearchInput.Literal(search) + "%";
        var exact = search.ToUpperInvariant();
        return db.StaffMembers.AsNoTracking()
            .Where(staff => staff.IsActive && (EF.Functions.ILike(staff.StaffNo, pattern, "!") || EF.Functions.ILike(staff.FullName, pattern, "!")))
            .OrderByDescending(staff => staff.StaffNo.ToUpper() == exact)
            .ThenBy(staff => staff.FullName).ThenBy(staff => staff.StaffNo).ThenBy(staff => staff.Id)
            .Take(limit).Select(staff => new DirectorySearchMatch(staff.Id.ToString(), "employee", staff.FullName, staff.StaffNo, null));
    }

    internal IQueryable<DirectorySearchMatch> InvoicesQuery(string search, int limit)
    {
        var pattern = "%" + WorkspaceSearchInput.Literal(search) + "%";
        var exact = search.ToUpperInvariant();
        return db.FeeInvoices.AsNoTracking()
            .Where(invoice => EF.Functions.ILike(invoice.InvoiceNo, pattern, "!") || EF.Functions.ILike(invoice.StudentNo, pattern, "!")
                || EF.Functions.ILike(invoice.StudentName, pattern, "!") || EF.Functions.ILike(invoice.Title, pattern, "!"))
            .OrderByDescending(invoice => invoice.InvoiceNo.ToUpper() == exact).ThenByDescending(invoice => invoice.StudentNo.ToUpper() == exact)
            .ThenByDescending(invoice => invoice.CreatedAt).ThenBy(invoice => invoice.Id)
            .Take(limit).Select(invoice => new DirectorySearchMatch(invoice.Id.ToString(), "invoice", invoice.InvoiceNo,
                (invoice.StudentNo + " · " + invoice.StudentName + " · " + invoice.Title).Substring(0,
                    Math.Min(512, (invoice.StudentNo + " · " + invoice.StudentName + " · " + invoice.Title).Length)), null));
    }
}

