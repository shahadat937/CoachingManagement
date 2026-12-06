using System.Security.Cryptography;
using System.Text;
using Coaching.BuildingBlocks.Contracts;
using Coaching.BuildingBlocks.Security;
using Coaching.Identity.Domain;

namespace Coaching.Identity.Application;

public static class NotificationRecipients
{
    private sealed record KindDefinition(string Permission, string TargetType, bool StudentAudience = false, bool PersonalAccount = false);
    private static readonly IReadOnlyDictionary<string, KindDefinition> Kinds = new Dictionary<string, KindDefinition>(StringComparer.Ordinal)
    {
        ["student.created"] = new("students.view", "student", true),
        ["invoice.created"] = new("fee-collections.view", "invoice", true),
        ["payment.received"] = new("fee-collections.view", "invoice", true),
        ["exam.published"] = new("exams.view", "exam", true),
        ["exam.reopened"] = new("exams.view", "exam", true),
        ["account.created"] = new("user-accounts.view", "user", PersonalAccount: true),
        ["account.access-changed"] = new("user-accounts.view", "user", PersonalAccount: true),
        ["role.updated"] = new("access-control.view", "access-control"),
        ["expense.created"] = new("expenses.view", "expense"),
        ["expense.voided"] = new("expenses.view", "expense"),
        ["payroll.paid"] = new("payroll.view", "employee"),
    };

    public static IReadOnlyList<UserNotification> Create(NotificationRaised message, IEnumerable<AppUser> users, IEnumerable<AccessRole> roles)
    {
        if (message.EventId == Guid.Empty || message.Kind is null || !Kinds.TryGetValue(message.Kind, out var kind)
            || message.EntityId == Guid.Empty && message.Kind != "role.updated" || message.Reference?.Length > 256
            || message.StudentIds?.Count > 10000 || message.StudentIds?.Any(id => id == Guid.Empty) == true
            || message.TargetUserId == Guid.Empty || message.OccurredAt == default) return [];
        var roleMap = roles.Where(role => role.IsActive).ToDictionary(role => role.Name, StringComparer.OrdinalIgnoreCase);
        var students = message.StudentIds?.ToHashSet() ?? [];
        var recipients = new List<UserNotification>();
        foreach (var user in users.Where(user => user.IsActive && user.CreatedAt <= message.OccurredAt))
        {
            if (!roleMap.TryGetValue(user.Role, out var role) || role.BaseRole != user.BaseRole) continue;
            var permissions = role.Name == AppRoles.Admin ? PermissionCatalog.AllPermissions : role.Permissions;
            var personal = kind.PersonalAccount && message.TargetUserId == user.Id;
            var ownStudent = kind.StudentAudience && user.BaseRole == AppRoles.Student && user.StudentId is { } studentId
                && students.Contains(studentId) && permissions.Contains("student-portal.view", StringComparer.Ordinal);
            var manager = user.BaseRole != AppRoles.Student && permissions.Contains(kind.Permission, StringComparer.Ordinal);
            if (!personal && !ownStudent && !manager) continue;
            recipients.Add(new UserNotification
            {
                Id = Id(message.EventId, user.Id), EventId = message.EventId, UserId = user.Id, Kind = message.Kind,
                Reference = personal ? null : message.Reference?.Trim(), CreatedAt = message.OccurredAt.ToUniversalTime(),
                RequiredPermission = personal ? null : ownStudent ? "student-portal.view" : kind.Permission,
                ScopeStudentId = ownStudent ? user.StudentId : null,
                TargetType = personal ? null : ownStudent ? "portal" : kind.TargetType,
                TargetId = personal || ownStudent || message.Kind == "role.updated" ? null : message.EntityId,
            });
        }
        return recipients;
    }

    public static Guid Id(Guid eventId, Guid userId) => new(SHA256.HashData(
        Encoding.UTF8.GetBytes(eventId.ToString("N") + ":" + userId.ToString("N"))).AsSpan(0, 16));
}
