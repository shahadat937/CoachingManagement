using Coaching.BuildingBlocks.Contracts;
using Coaching.BuildingBlocks.Messaging.Notifications;
using Coaching.Exams.Domain;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Exams.Infrastructure.Notifications;

public sealed class ExamNotificationEventFactory : INotificationEventFactory<ExamsDbContext>
{
    public async Task<IReadOnlyList<NotificationRaised>> CreateAsync(ExamsDbContext db, CancellationToken ct)
    {
        var events = new List<NotificationRaised>();
        foreach (var entry in db.ChangeTracker.Entries<Exam>().Where(entry => entry.State == EntityState.Modified))
        {
            var publication = entry.Property(exam => exam.IsPublished);
            if (!publication.IsModified || publication.OriginalValue == publication.CurrentValue) continue;
            var exam = entry.Entity;
            var students = await db.ExamResults.AsNoTracking().Where(result => result.ExamId == exam.Id)
                .Select(result => result.StudentId).Distinct().ToArrayAsync(ct);
            events.Add(Publication(exam, students));
        }
        return events;
    }

    internal static NotificationRaised Publication(Exam exam, IReadOnlyList<Guid> students)
    {
        var kind = exam.IsPublished ? "exam.published" : "exam.reopened";
        return new NotificationRaised(NotificationEventIdentity.Create("exams", kind, exam.Id + ":" + exam.Revision),
            kind, exam.Id, exam.Title, DateTimeOffset.UtcNow, students.Distinct().ToArray());
    }
}
