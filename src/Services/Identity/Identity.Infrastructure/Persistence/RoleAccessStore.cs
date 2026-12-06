using Coaching.Identity.Application;
using Coaching.Identity.Application.Features;
using Coaching.Identity.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Coaching.Identity.Infrastructure.Persistence;

public sealed class RoleAccessStore(IdentityDbContext db) : IRoleAccessStore
{
    public async Task<IReadOnlyList<AccessRole>> ListAsync(CancellationToken ct = default) =>
        await db.AccessRoles.AsNoTracking().OrderByDescending(role => role.IsSystem).ThenBy(role => role.Name).ToListAsync(ct);

    public Task<AccessRole?> FindAsync(string name, bool forUpdate = false, CancellationToken ct = default)
    {
        var normalized = name.ToLowerInvariant();
        var query = forUpdate ? db.AccessRoles : db.AccessRoles.AsNoTracking();
        return query.SingleOrDefaultAsync(role => role.Name.ToLower() == normalized, ct);
    }

    public Task AddAsync(AccessRole role, CancellationToken ct = default) => db.AccessRoles.AddAsync(role, ct).AsTask();

    public async Task SaveAsync(string? deactivateRole, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            if (deactivateRole is not null && await db.AppUsers.AnyAsync(user => user.Role == deactivateRole
                    && (user.SecurityVersion == int.MaxValue || user.Revision == int.MaxValue), ct))
                throw new UserConflictException("An affected account cannot advance its access revision.");
            await db.SaveChangesAsync(ct);
            if (deactivateRole is not null)
            {
                var userIds = db.AppUsers.Where(user => user.Role == deactivateRole).Select(user => user.Id);
                await db.RefreshTokens.Where(token => userIds.Contains(token.UserId) && token.RevokedAt == null && token.ExpiresAt > now)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(token => token.RevokedAt, now), ct);
                await db.AppUsers.Where(user => user.Role == deactivateRole).ExecuteUpdateAsync(setters => setters
                    .SetProperty(user => user.SecurityVersion, user => user.SecurityVersion + 1)
                    .SetProperty(user => user.Revision, user => user.Revision + 1), ct);
            }
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        { throw new UserConflictException("Role access changed during this operation. Reload and try again."); }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: "23505" })
        { throw new UserConflictException("A role with this name already exists."); }
    }
}
