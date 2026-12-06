using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Coaching.Accounts.Domain;
using MediatR;

namespace Coaching.Accounts.Application.Features;

public sealed record OrgPositionDto(Guid Id, string Title, string? Department, Guid? ParentId, Guid? StaffId,
    int SortOrder, bool IsActive, string? Notes);
public sealed record OrgStaffReference(Guid Id, string StaffNo, string FullName, string StaffType,
    string? Designation, bool IsActive);
public sealed record OrgChartDto(int Revision, IReadOnlyList<OrgPositionDto> Positions,
    IReadOnlyList<OrgStaffReference> Staff, DateTimeOffset? LastUpdatedAt, string? LastUpdatedByName, bool CanManage);
public sealed record OrgPositionInput(Guid Id, string? Title, string? Department, Guid? ParentId, Guid? StaffId,
    int SortOrder, bool IsActive, string? Notes);
public sealed record OrgChartActor(Guid Id, string Name, bool CanCreate = true, bool CanEdit = true, bool CanChangeStatus = true);
public sealed class OrganogramAccessException : Exception;

public sealed record GetOrganogramQuery(bool CanManage) : IRequest<OrgChartDto>;
public sealed class GetOrganogramHandler(IOrganogramStore store) : IRequestHandler<GetOrganogramQuery, OrgChartDto>
{
    public Task<OrgChartDto> Handle(GetOrganogramQuery query, CancellationToken ct) => store.ReadAsync(query.CanManage, ct);
}

public sealed record SaveOrganogramCommand(Guid RequestId, int Revision, IReadOnlyList<OrgPositionInput>? Positions,
    OrgChartActor Actor) : IRequest<OrgChartDto>;
public sealed class SaveOrganogramHandler(IOrganogramStore store, TimeProvider clock) : IRequestHandler<SaveOrganogramCommand, OrgChartDto>
{
    public async Task<OrgChartDto> Handle(SaveOrganogramCommand command, CancellationToken ct)
    {
        if (command.Actor is null || command.Actor.Id == Guid.Empty || string.IsNullOrWhiteSpace(command.Actor.Name)
            || command.Actor.Name.Length > 256) throw new UnauthorizedAccessException();
        if (command.RequestId == Guid.Empty) throw new FinanceInputException("requestId", "Use a valid save request.");
        var input = OrganogramRules.Normalize(command.Positions);
        var hash = OrganogramRules.Hash(command.Revision, input);
        var existingRequest = await store.ChangeByRequestAsync(command.RequestId, ct);
        if (existingRequest is not null) return await ReplayAsync(existingRequest, hash, ct);
        // Read the global revision before all chart-dependent validation. Every
        // writer updates this token in the same transaction as the positions.
        var state = await store.StateForUpdateAsync(ct);
        existingRequest = await store.ChangeByRequestAsync(command.RequestId, ct);
        if (existingRequest is not null) return await ReplayAsync(existingRequest, hash, ct);
        try
        {
            if (command.Revision < 0 || command.Revision != state.Revision || state.Revision == int.MaxValue)
                throw new FinanceConflictException("The organization chart changed. Reload it before saving again.");
            var positions = await store.PositionsForUpdateAsync(ct);
            OrganogramRules.ValidateAccess(input, positions, command.Actor);
            var incomingIds = input.Select(item => item.Id).ToHashSet();
            if (positions.Any(item => !incomingIds.Contains(item.Id)))
                throw new FinanceConflictException("Keep existing positions in the chart. Archive a position instead of removing it.");
            OrganogramRules.ValidateGraph(input);
            var staff = (await store.StaffAsync(ct)).ToDictionary(item => item.Id);
            var saved = positions.ToDictionary(item => item.Id);
            foreach (var item in input)
            {
                saved.TryGetValue(item.Id, out var original);
                if (item.StaffId is { } staffId)
                {
                    if (!staff.TryGetValue(staffId, out var member))
                        throw new FinanceInputException("staffId", "Choose an existing staff member.");
                    if (!member.IsActive && original?.StaffId != staffId)
                        throw new FinanceInputException("staffId", "Choose an active staff member for a new assignment.");
                }
            }
            foreach (var item in input)
            {
                saved.TryGetValue(item.Id, out var original);
                var target = original ?? new OrgPosition(item.Id);
                target.Title = item.Title!; target.Department = item.Department; target.ParentId = item.ParentId;
                target.StaffId = item.StaffId; target.SortOrder = item.SortOrder; target.IsActive = item.IsActive; target.Notes = item.Notes;
                if (original is null) await store.AddPositionAsync(target, ct);
            }
            state.Revision++; state.UpdatedAt = clock.GetUtcNow(); state.UpdatedById = command.Actor.Id;
            state.UpdatedByName = command.Actor.Name;
            await store.AddChangeAsync(new OrgChartChange { RequestId = command.RequestId, Revision = state.Revision,
                PayloadHash = hash, CreatedById = command.Actor.Id, CreatedByName = command.Actor.Name }, ct);
            await store.SaveAsync(ct);
        }
        catch (FinanceConflictException)
        {
            store.ClearChanges(); existingRequest = await store.ChangeByRequestAsync(command.RequestId, ct);
            if (existingRequest is null) throw;
            return await ReplayAsync(existingRequest, hash, ct);
        }
        return await store.ReadAsync(true, ct);
    }

    private Task<OrgChartDto> ReplayAsync(OrgChartChange saved, string hash, CancellationToken ct)
    {
        if (saved.PayloadHash != hash) throw new FinanceConflictException("This save request was already used for a different organization chart.");
        return store.ReadAsync(true, ct);
    }
}

public static class OrganogramRules
{
    public static void ValidateAccess(IReadOnlyList<OrgPositionInput> incoming, IReadOnlyList<OrgPosition> saved, OrgChartActor actor)
    {
        var originals = saved.ToDictionary(position => position.Id);
        foreach (var item in incoming)
        {
            if (!originals.TryGetValue(item.Id, out var original))
            {
                if (!actor.CanCreate || (!item.IsActive && !actor.CanChangeStatus)) throw new OrganogramAccessException();
                continue;
            }
            if (original.IsActive != item.IsActive && !actor.CanChangeStatus) throw new OrganogramAccessException();
            var changed = original.Title != item.Title || original.Department != item.Department
                || original.ParentId != item.ParentId || original.StaffId != item.StaffId
                || original.SortOrder != item.SortOrder || original.Notes != item.Notes;
            if (changed && !actor.CanEdit) throw new OrganogramAccessException();
        }
    }

    public static IReadOnlyList<OrgPositionInput> Normalize(IReadOnlyList<OrgPositionInput>? positions)
    {
        if (positions is null || positions.Count > 500 || positions.Any(item => item is null))
            throw new FinanceInputException("positions", "Provide at most 500 organization positions.");
        var result = positions.Select(item => item with
        {
            Title = FinanceInput.RequiredText(item.Title, 2, 120, "title"),
            Department = FinanceInput.OptionalText(item.Department, 100, "department"),
            Notes = FinanceInput.OptionalText(item.Notes, 500, "notes"),
        }).OrderBy(item => item.Id).ToArray();
        if (result.Any(item => item.Id == Guid.Empty || item.ParentId == Guid.Empty || item.StaffId == Guid.Empty
            || item.SortOrder is < 0 or > 10000) || result.Select(item => item.Id).Distinct().Count() != result.Length)
            throw new FinanceInputException("positions", "Use unique position IDs, valid reporting and staff selections, and order numbers from 0 to 10000.");
        return result;
    }

    public static void ValidateGraph(IReadOnlyList<OrgPositionInput> positions)
    {
        var byId = positions.ToDictionary(item => item.Id);
        foreach (var item in positions)
        {
            if (item.ParentId is { } parentId)
            {
                if (!byId.TryGetValue(parentId, out var parent))
                    throw new FinanceInputException("parentId", "Choose a reporting position from this organization chart.");
                if (item.IsActive && !parent.IsActive)
                    throw new FinanceInputException("parentId", "Move or archive active child positions before archiving their reporting position.");
            }
            var path = new HashSet<Guid>(); var cursor = item;
            while (true)
            {
                if (!path.Add(cursor.Id)) throw new FinanceInputException("parentId", "Reporting relationships cannot form a cycle or report to themselves.");
                if (path.Count > 12) throw new FinanceInputException("parentId", "The organization chart can have at most 12 reporting levels.");
                if (cursor.ParentId is not { } next) break;
                if (!byId.TryGetValue(next, out var ancestor)) throw new FinanceInputException("parentId", "Choose a reporting position from this organization chart.");
                cursor = ancestor;
            }
        }
    }

    public static string Hash(int revision, IReadOnlyList<OrgPositionInput> positions) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { revision, positions })))).ToLowerInvariant();
    public static OrgPositionDto Position(OrgPosition item) => new(item.Id, item.Title, item.Department,
        item.ParentId, item.StaffId, item.SortOrder, item.IsActive, item.Notes);
}
