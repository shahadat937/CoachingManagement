using System.Text.Json;
using Coaching.BuildingBlocks.Contracts;
using Coaching.Identity.Application;
using Coaching.Identity.Domain;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Identity.Infrastructure.Persistence;

public sealed class AuditLogStore(IdentityDbContext db) : IAuditLogStore
{
    public async Task<AuditLogPage> ListAsync(AuditLogQuery input, CancellationToken ct)
    {
        var filter = AuditLogInput.Validate(input);
        var query = Filter(db.AuditLogs.AsNoTracking(), filter);
        var count = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(row => row.OccurredAt).ThenByDescending(row => row.Id)
            .Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize)
            .Select(row => new AuditLogItem(row.Id, row.Service, row.Module, row.EntityType, row.RecordId,
                row.Reference, row.Action, row.OccurredAt, row.ActorId, row.ActorName, row.ActorRole, row.CorrelationId)).ToArrayAsync(ct);
        return new(rows, count, filter.Page, filter.PageSize, (int)Math.Ceiling(count / (double)filter.PageSize));
    }

    internal static IQueryable<AuditLog> Filter(IQueryable<AuditLog> query, AuditLogQuery filter)
    {
        if (filter.From is { } from)
        {
            var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(6)).ToUniversalTime();
            query = query.Where(row => row.OccurredAt >= start);
        }
        if (filter.To is { } to)
        {
            var end = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(6)).ToUniversalTime();
            query = query.Where(row => row.OccurredAt < end);
        }
        if (filter.Module is { } module) query = query.Where(row => row.Module == module);
        if (filter.Action is { } action) query = query.Where(row => row.Action == action);
        if (filter.ActorId is { } actor) query = query.Where(row => row.ActorId == actor);
        if (filter.Search is { } search)
        {
            var pattern = "%" + search.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(row => EF.Functions.ILike(row.RecordId, pattern, "\\")
                || row.Reference != null && EF.Functions.ILike(row.Reference, pattern, "\\")
                || EF.Functions.ILike(row.ActorName, pattern, "\\")
                || EF.Functions.ILike(row.EntityType, pattern, "\\"));
        }
        return query;
    }

    public async Task<AuditLogDetail?> FindAsync(Guid id, CancellationToken ct)
    {
        var row = await db.AuditLogs.AsNoTracking().SingleOrDefaultAsync(row => row.Id == id, ct);
        return row is null ? null : new(row.Id, row.Service, row.Module, row.EntityType, row.RecordId,
            row.Reference, row.Action, row.OccurredAt, row.ActorId, row.ActorName, row.ActorRole,
            row.CorrelationId, JsonSerializer.Deserialize<AuditFieldChange[]>(row.ChangesJson) ?? []);
    }
}
