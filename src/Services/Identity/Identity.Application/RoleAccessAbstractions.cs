using Coaching.Identity.Domain;

namespace Coaching.Identity.Application;

public interface IRoleAccessStore
{
    Task<IReadOnlyList<AccessRole>> ListAsync(CancellationToken ct = default);
    Task<AccessRole?> FindAsync(string name, bool forUpdate = false, CancellationToken ct = default);
    Task AddAsync(AccessRole role, CancellationToken ct = default);
    Task SaveAsync(string? deactivateRole, DateTimeOffset now, CancellationToken ct = default);
}
