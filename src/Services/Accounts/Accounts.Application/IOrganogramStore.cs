using Coaching.Accounts.Application.Features;
using Coaching.Accounts.Domain;

namespace Coaching.Accounts.Application;

public interface IOrganogramStore
{
    Task<OrgChartDto> ReadAsync(bool canManage, CancellationToken ct);
    Task<OrgChartChange?> ChangeByRequestAsync(Guid requestId, CancellationToken ct);
    Task<OrgChartState> StateForUpdateAsync(CancellationToken ct);
    Task<IReadOnlyList<OrgPosition>> PositionsForUpdateAsync(CancellationToken ct);
    Task<IReadOnlyList<OrgStaffReference>> StaffAsync(CancellationToken ct);
    Task AddPositionAsync(OrgPosition position, CancellationToken ct);
    Task AddChangeAsync(OrgChartChange change, CancellationToken ct);
    Task SaveAsync(CancellationToken ct);
    void ClearChanges();
}
