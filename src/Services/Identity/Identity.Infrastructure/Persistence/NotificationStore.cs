using System.Globalization;
using Coaching.BuildingBlocks.Security;
using Coaching.Identity.Application;
using Coaching.Identity.Domain;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Identity.Infrastructure.Persistence;

public sealed class NotificationStore(IdentityDbContext db, TimeProvider clock) : INotificationStore
{
    internal IQueryable<UserNotification> VisibleQuery(NotificationAudience audience)
    {
        var student = audience.BaseRole == AppRoles.Student;
        var portal = audience.Permissions.Contains("student-portal.view", StringComparer.Ordinal);
        return db.UserNotifications.AsNoTracking().Where(note => note.UserId == audience.UserId)
            .Where(note => note.ScopeStudentId != null
                ? student && portal && note.ScopeStudentId == audience.StudentId
                : note.RequiredPermission == null || !student && audience.Permissions.Contains(note.RequiredPermission));
    }

    public async Task<NotificationPage> ListAsync(NotificationAudience audience, int page, int pageSize, bool unreadOnly, CancellationToken ct)
    {
        NotificationInput.Page(page, pageSize);
        var visible = VisibleQuery(audience);
        var snapshot = await visible.MaxAsync(note => (long?)note.Sequence, ct) ?? 0;
        visible = visible.Where(note => note.Sequence <= snapshot);
        var unreadCount = await visible.CountAsync(note => note.ReadAt == null, ct);
        var filtered = unreadOnly ? visible.Where(note => note.ReadAt == null) : visible;
        var total = await filtered.CountAsync(ct);
        var notes = await filtered.OrderByDescending(note => note.Sequence).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new(notes.Select(NotificationAccess.Item).ToArray(), total, page, pageSize,
            (int)Math.Ceiling(total / (double)pageSize), unreadCount, snapshot.ToString(CultureInfo.InvariantCulture));
    }

    public Task<int> UnreadCountAsync(NotificationAudience audience, CancellationToken ct) =>
        VisibleQuery(audience).CountAsync(note => note.ReadAt == null, ct);

    public async Task<bool> SetReadAsync(NotificationAudience audience, Guid id, bool isRead, CancellationToken ct)
    {
        if (id == Guid.Empty) throw new ArgumentException("Choose a valid notification.", nameof(id));
        var query = VisibleQuery(audience).Where(note => note.Id == id);
        var now = clock.GetUtcNow();
        var matched = isRead
            ? await query.ExecuteUpdateAsync(setters => setters.SetProperty(note => note.ReadAt, note => note.ReadAt ?? now), ct)
            : await query.ExecuteUpdateAsync(setters => setters.SetProperty(note => note.ReadAt, (DateTimeOffset?)null), ct);
        return matched == 1;
    }

    public Task MarkAllReadAsync(NotificationAudience audience, long through, CancellationToken ct)
    {
        if (through < 0) throw new ArgumentException("Use a valid notification snapshot.", nameof(through));
        var now = clock.GetUtcNow();
        return VisibleQuery(audience).Where(note => note.ReadAt == null && note.Sequence <= through)
            .ExecuteUpdateAsync(setters => setters.SetProperty(note => note.ReadAt, now), ct);
    }
}
