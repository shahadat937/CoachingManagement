using System.Data;
using Coaching.Accounts.Application;
using Coaching.Accounts.Application.Features;
using Coaching.Accounts.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Coaching.Accounts.Infrastructure;

public sealed class OrganogramStore(AccountsDbContext db) : IOrganogramStore
{
    public async Task<OrgChartDto> ReadAsync(bool canManage, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var state = await db.OrgChartStates.AsNoTracking().SingleAsync(item => item.Id == OrgChartState.SingletonId, ct);
        var positions = await db.OrgPositions.AsNoTracking().OrderBy(item => item.SortOrder)
            .ThenBy(item => item.Title).ThenBy(item => item.Id).ToListAsync(ct);
        var assigned = positions.Where(item => item.StaffId.HasValue).Select(item => item.StaffId!.Value).Distinct().ToArray();
        var staff = await db.StaffMembers.AsNoTracking().Where(item => item.IsActive || assigned.Contains(item.Id))
            .OrderBy(item => item.FullName).ThenBy(item => item.StaffNo)
            .Select(item => new OrgStaffReference(item.Id, item.StaffNo, item.FullName, item.StaffType, item.Designation, item.IsActive)).ToListAsync(ct);
        await transaction.CommitAsync(ct);
        return new(state.Revision, positions.Select(OrganogramRules.Position).ToArray(), staff,
            state.UpdatedAt, state.UpdatedByName, canManage);
    }

    public Task<OrgChartChange?> ChangeByRequestAsync(Guid requestId, CancellationToken ct) =>
        db.OrgChartChanges.AsNoTracking().SingleOrDefaultAsync(item => item.RequestId == requestId, ct);
    public Task<OrgChartState> StateForUpdateAsync(CancellationToken ct) =>
        db.OrgChartStates.SingleAsync(item => item.Id == OrgChartState.SingletonId, ct);
    public async Task<IReadOnlyList<OrgPosition>> PositionsForUpdateAsync(CancellationToken ct) => await db.OrgPositions.ToListAsync(ct);
    public async Task<IReadOnlyList<OrgStaffReference>> StaffAsync(CancellationToken ct) =>
        await db.StaffMembers.AsNoTracking().Select(item => new OrgStaffReference(item.Id, item.StaffNo,
            item.FullName, item.StaffType, item.Designation, item.IsActive)).ToListAsync(ct);
    public async Task AddPositionAsync(OrgPosition position, CancellationToken ct) => await db.OrgPositions.AddAsync(position, ct);
    public async Task AddChangeAsync(OrgChartChange change, CancellationToken ct) => await db.OrgChartChanges.AddAsync(change, ct);
    public void ClearChanges() => db.ChangeTracker.Clear();
    public async Task SaveAsync(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new FinanceConflictException("The organization chart changed. Reload it before saving again."); }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: "23505" })
        { throw new FinanceConflictException("This organization chart save already exists. Reload before trying again."); }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: "23503" or "23514" })
        { throw new FinanceConflictException("The organization chart conflicts with a changed staff or reporting record. Reload and check the positions."); }
    }
}
