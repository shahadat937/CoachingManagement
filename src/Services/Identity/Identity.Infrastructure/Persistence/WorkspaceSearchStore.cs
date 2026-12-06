using Coaching.Identity.Application.Features;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Identity.Infrastructure.Persistence;

public sealed class WorkspaceSearchStore(IdentityDbContext db) : IWorkspaceSearchStore
{
    public async Task<IReadOnlyList<DirectorySearchMatch>> UsersAsync(string search, int limit, CancellationToken ct) =>
        await UsersQuery(search, limit).ToListAsync(ct);
    internal IQueryable<DirectorySearchMatch> UsersQuery(string search, int limit)
    {
        var pattern = "%" + WorkspaceSearchInput.Literal(search) + "%";
        var exact = search.ToUpperInvariant();
        return db.AppUsers.AsNoTracking()
            .Where(user => user.IsActive && (EF.Functions.ILike(user.FullName, pattern, "!") || EF.Functions.ILike(user.Email, pattern, "!")))
            .OrderByDescending(user => user.Email.ToUpper() == exact).ThenBy(user => user.FullName).ThenBy(user => user.Id)
            .Take(limit).Select(user => new DirectorySearchMatch(user.Id.ToString(), "user", user.FullName, user.Role, null));
    }
}

