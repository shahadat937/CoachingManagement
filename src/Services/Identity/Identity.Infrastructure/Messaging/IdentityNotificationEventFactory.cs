using Coaching.BuildingBlocks.Contracts;
using Coaching.BuildingBlocks.Messaging.Notifications;
using Coaching.Identity.Domain;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Identity.Infrastructure.Messaging;

public sealed class IdentityNotificationEventFactory(TimeProvider clock) : INotificationEventFactory<IdentityDbContext>
{
    public Task<IReadOnlyList<NotificationRaised>> CreateAsync(IdentityDbContext db, CancellationToken ct)
    {
        db.ChangeTracker.DetectChanges();
        var events = new List<NotificationRaised>();
        var now = clock.GetUtcNow();
        foreach (var entry in db.ChangeTracker.Entries<AppUser>())
        {
            var user = entry.Entity;
            var kind = entry.State == EntityState.Added ? "account.created"
                : entry.State == EntityState.Modified && entry.Property(nameof(AppUser.SecurityVersion)).IsModified ? "account.access-changed" : null;
            if (kind is null) continue;
            var key = user.Id.ToString("N") + (kind == "account.created" ? "" : ":" + user.SecurityVersion);
            events.Add(new(NotificationEventIdentity.Create("identity", kind, key), kind, user.Id,
                user.FullName.Length <= 256 ? user.FullName : user.FullName[..256], now, TargetUserId: user.Id));
        }
        foreach (var entry in db.ChangeTracker.Entries<AccessRole>())
        {
            if (entry.State != EntityState.Modified && !(entry.State == EntityState.Added && !entry.Entity.IsSystem)) continue;
            var role = entry.Entity;
            events.Add(new(NotificationEventIdentity.Create("identity", "role.updated", role.Name + ":" + role.Revision),
                "role.updated", Guid.Empty, role.Name, now));
        }
        return Task.FromResult<IReadOnlyList<NotificationRaised>>(events);
    }
}
