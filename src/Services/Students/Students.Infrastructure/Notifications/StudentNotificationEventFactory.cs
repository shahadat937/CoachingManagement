using Coaching.BuildingBlocks.Contracts;
using Coaching.BuildingBlocks.Messaging.Notifications;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Students.Infrastructure.Notifications;

public sealed class StudentNotificationEventFactory : INotificationEventFactory<StudentsDbContext>
{
    public Task<IReadOnlyList<NotificationRaised>> CreateAsync(StudentsDbContext db, CancellationToken ct)
    {
        var events = db.ChangeTracker.Entries<Coaching.Students.Domain.Student>()
            .Where(entry => entry.State == EntityState.Added)
            .Select(entry => new NotificationRaised(
                NotificationEventIdentity.Create("students", "student.created", entry.Entity.Id.ToString()),
                "student.created", entry.Entity.Id, entry.Entity.StudentNo, DateTimeOffset.UtcNow,
                [entry.Entity.Id])).ToArray();
        return Task.FromResult<IReadOnlyList<NotificationRaised>>(events);
    }
}
