using Coaching.Identity.Domain;

namespace Coaching.Identity.Application;

public interface IUserAccessStore
{
    Task<UserAdministrationState> AdministrationForUpdateAsync(CancellationToken ct);
    Task<AppUser?> UserForUpdateAsync(Guid id, CancellationToken ct);
    Task<int> ActiveAdministratorCountAsync(CancellationToken ct);
    Task SaveAsync(Guid? revokeUserId, DateTimeOffset now, CancellationToken ct);
}

public sealed record AccountProfile(Guid Id, string Number, string FullName, string Kind, bool IsActive);
public interface IAccountProfileDirectory
{
    Task<IReadOnlyList<AccountProfile>> SearchAsync(string role, string search, CancellationToken ct);
    Task<AccountProfile?> GetAsync(string role, Guid id, CancellationToken ct);
}
