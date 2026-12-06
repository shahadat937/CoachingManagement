using System.Text.Json;
using Coaching.Exams.Domain;
using Coaching.Exams.Infrastructure;
using Coaching.Exams.Infrastructure.Notifications;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coaching.Exams.Tests;

public sealed class NotificationEventTests
{
    [Fact]
    public void Publication_targets_only_the_affected_learners_and_never_contains_their_marks()
    {
        var student = Guid.NewGuid();
        var exam = new Exam { Title = "Monthly assessment", IsPublished = true, Revision = 4, TotalMarks = 100, PassMarks = 40 };
        var notification = ExamNotificationEventFactory.Publication(exam, [student, student]);
        Assert.Equal(new[] { student }, notification.StudentIds); Assert.Equal("exam.published", notification.Kind);
        Assert.Equal(exam.Id, notification.EntityId); Assert.Equal(exam.Title, notification.Reference);
        var json = JsonSerializer.Serialize(notification);
        Assert.DoesNotContain("Marks", json); Assert.DoesNotContain("Score", json);
        Assert.Equal(notification.EventId, ExamNotificationEventFactory.Publication(exam, [student]).EventId);
        exam.IsPublished = false; exam.Revision++;
        var reopened = ExamNotificationEventFactory.Publication(exam, [student]);
        Assert.Equal("exam.reopened", reopened.Kind); Assert.NotEqual(notification.EventId, reopened.EventId);
    }

    [Fact]
    public async Task Ordinary_exam_edits_and_readonly_queries_do_not_generate_publication_alerts()
    {
        using var db = new ExamsDbContext(new DbContextOptionsBuilder<ExamsDbContext>()
            .UseNpgsql("Host=localhost;Database=translation_only;Username=test;Password=test").Options);
        var exam = new Exam { Title = "Original title", ClassName = "Class 1", SubjectName = "Math", IsPublished = false };
        db.Exams.Attach(exam); exam.Title = "Corrected title"; db.ChangeTracker.DetectChanges();
        Assert.Empty(await new ExamNotificationEventFactory().CreateAsync(db, CancellationToken.None));
    }
}
