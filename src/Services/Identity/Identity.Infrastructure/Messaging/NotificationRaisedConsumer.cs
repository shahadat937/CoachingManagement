using System.Text;
using Coaching.BuildingBlocks.Contracts;
using Coaching.Identity.Application;
using Coaching.Identity.Domain;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Identity.Infrastructure.Messaging;

public sealed class NotificationRaisedConsumer(IdentityDbContext db) : IConsumer<NotificationRaised>
{
    public async Task Consume(ConsumeContext<NotificationRaised> context)
    {
        var message = context.Message;
        var ct = context.CancellationToken;
        var occurredAt = message.OccurredAt.ToUniversalTime();
        var users = await db.AppUsers.AsNoTracking().Where(user => user.IsActive && user.CreatedAt <= occurredAt).ToListAsync(ct);
        var roles = await db.AccessRoles.AsNoTracking().Where(role => role.IsActive).ToListAsync(ct);
        var rows = NotificationRecipients.Create(message, users, roles);
        if (rows.Count == 0) return;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Sequence numbers must follow commit order: otherwise a previously uncommitted
        // insert could arrive below an already-issued "mark all read" snapshot cursor.
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(18735001);", ct);
        foreach (var batch in rows.Chunk(500))
        {
            var command = BuildInsert(batch);
            await db.Database.ExecuteSqlRawAsync(command.Sql, command.Parameters, ct);
        }
        await transaction.CommitAsync(ct);
    }

    internal static NotificationInsert BuildInsert(IReadOnlyList<UserNotification> rows)
    {
        if (rows.Count is < 1 or > 500) throw new ArgumentException("Provide between 1 and 500 notification rows.", nameof(rows));
        var sql = new StringBuilder("INSERT INTO \"UserNotifications\" (\"Id\",\"EventId\",\"UserId\",\"Kind\",\"Reference\",\"CreatedAt\",\"RequiredPermission\",\"ScopeStudentId\",\"TargetType\",\"TargetId\") VALUES ");
        var parameters = new List<object>();
        for (var index = 0; index < rows.Count; index++)
        {
            if (index > 0) sql.Append(',');
            sql.Append('(');
            var row = rows[index];
            object?[] values = [row.Id, row.EventId, row.UserId, row.Kind, row.Reference,
                row.CreatedAt, row.RequiredPermission, row.ScopeStudentId, row.TargetType, row.TargetId];
            for (var column = 0; column < values.Length; column++)
            {
                if (column > 0) sql.Append(',');
                if (values[column] is { } value)
                {
                    sql.Append('{').Append(parameters.Count).Append('}'); parameters.Add(value);
                }
                else sql.Append("NULL"); // SQL's constant needs no provider-specific DBNull type mapping.
            }
            sql.Append(')');
        }
        sql.Append(" ON CONFLICT (\"EventId\",\"UserId\") DO NOTHING;");
        return new(sql.ToString(), parameters.ToArray());
    }
}

internal sealed record NotificationInsert(string Sql, object[] Parameters);
