using Coaching.Identity.Application;
using Coaching.Identity.Application.Features;
using Coaching.Identity.Domain;
using Coaching.BuildingBlocks.Security;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Coaching.Identity.Infrastructure.Persistence;

public sealed class UserAccessStore(IdentityDbContext db) : IUserAccessStore
{
    public Task<UserAdministrationState> AdministrationForUpdateAsync(CancellationToken ct) =>
        db.UserAdministrationStates.SingleAsync(state => state.Id == UserAdministrationState.SingletonId, ct);
    public Task<AppUser?> UserForUpdateAsync(Guid id, CancellationToken ct) => db.AppUsers.SingleOrDefaultAsync(user => user.Id == id, ct);
    public Task<int> ActiveAdministratorCountAsync(CancellationToken ct) => db.AppUsers.CountAsync(user => user.IsActive && user.Role == AppRoles.Admin, ct);

    public async Task SaveAsync(Guid? revokeUserId, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await db.SaveChangesAsync(ct);
            if (revokeUserId is { } id)
                await db.RefreshTokens.Where(token => token.UserId == id && token.RevokedAt == null && token.ExpiresAt > now)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(token => token.RevokedAt, now), ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        { throw new UserConflictException("User access changed during this operation. Reload and try again."); }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: "23505" })
        { throw new UserConflictException("This email or linked profile already belongs to a user account."); }
    }
}
