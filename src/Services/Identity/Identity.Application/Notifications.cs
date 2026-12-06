using System.Globalization;
using System.Security.Claims;
using Coaching.BuildingBlocks.Security;
using Coaching.Identity.Domain;

namespace Coaching.Identity.Application;

public sealed record NotificationAudience(Guid UserId, string BaseRole, Guid? StudentId, string[] Permissions)
{
    public static NotificationAudience From(ClaimsPrincipal principal)
    {
        if (!Guid.TryParse(principal.FindFirst("sub")?.Value, out var userId) || userId == Guid.Empty)
            throw new UnauthorizedAccessException();
        var baseRole = principal.BaseRole() ?? throw new UnauthorizedAccessException();
        var studentId = Guid.TryParse(principal.FindFirst(JwtClaimTypes.StudentId)?.Value, out var id) && id != Guid.Empty ? id : (Guid?)null;
        return new(userId, baseRole, studentId, principal.FindAll(JwtClaimTypes.Permission)
            .Select(claim => claim.Value).Where(PermissionCatalog.IsKnown).Distinct(StringComparer.Ordinal).ToArray());
    }
}

public sealed record NotificationItem(Guid Id, string Kind, string? Reference, DateTimeOffset CreatedAt,
    bool IsRead, DateTimeOffset? ReadAt, string? TargetType, Guid? TargetId);
public sealed record NotificationPage(IReadOnlyList<NotificationItem> Items, int TotalCount, int Page, int PageSize,
    int TotalPages, int UnreadCount, string Snapshot);

public interface INotificationStore
{
    Task<NotificationPage> ListAsync(NotificationAudience audience, int page, int pageSize, bool unreadOnly, CancellationToken ct);
    Task<int> UnreadCountAsync(NotificationAudience audience, CancellationToken ct);
    Task<bool> SetReadAsync(NotificationAudience audience, Guid id, bool isRead, CancellationToken ct);
    Task MarkAllReadAsync(NotificationAudience audience, long through, CancellationToken ct);
}

public static class NotificationInput
{
    public static void Page(int page, int pageSize)
    {
        if (page is < 1 or > 1_000_000) throw new ArgumentException("Page must be between 1 and 1000000.", nameof(page));
        if (pageSize is < 1 or > 50) throw new ArgumentException("Page size must be between 1 and 50.", nameof(pageSize));
    }

    public static long Snapshot(string? value) => value is not null
        && long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var sequence) && sequence >= 0
            ? sequence : throw new ArgumentException("Use a valid notification snapshot.", nameof(value));
}

public static class NotificationAccess
{
    public static bool Visible(UserNotification notification, NotificationAudience audience) =>
        notification.UserId == audience.UserId && (notification.ScopeStudentId is { } owner
            ? audience.BaseRole == AppRoles.Student && owner == audience.StudentId && audience.Permissions.Contains("student-portal.view", StringComparer.Ordinal)
            : notification.RequiredPermission is null || audience.BaseRole != AppRoles.Student
                && audience.Permissions.Contains(notification.RequiredPermission, StringComparer.Ordinal));

    public static NotificationItem Item(UserNotification note) => new(note.Id, note.Kind, note.Reference, note.CreatedAt,
        note.ReadAt is not null, note.ReadAt, note.TargetType, note.TargetId);
}
