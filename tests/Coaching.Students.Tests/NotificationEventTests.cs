using System.Text.Json;
using Coaching.BuildingBlocks.Contracts;
using Coaching.BuildingBlocks.Messaging.Notifications;
using Coaching.Students.Domain;
using Coaching.Students.Infrastructure;
using Coaching.Students.Infrastructure.Notifications;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coaching.Students.Tests;

public sealed class NotificationEventTests
{
    [Fact]
    public async Task New_student_events_have_a_stable_identity_and_no_contact_device_or_photo_data()
    {
        using var db = Context();
        var student = new Student { StudentNo = "ST-ALERT", FullName = "Private student name", ClassLevel = 1,
            GuardianPhone = "private-phone", DeviceUserId = "private-device" };
        db.Students.Add(student);
        var factory = new StudentNotificationEventFactory();
        var first = Assert.Single(await factory.CreateAsync(db, CancellationToken.None));
        var retry = Assert.Single(await factory.CreateAsync(db, CancellationToken.None));
        Assert.Equal(first.EventId, retry.EventId); Assert.Equal("student.created", first.Kind);
        Assert.Equal(student.Id, first.EntityId); Assert.Equal(student.StudentNo, first.Reference);
        var payload = JsonSerializer.Serialize(first);
        Assert.DoesNotContain("private-phone", payload); Assert.DoesNotContain("private-device", payload);
        Assert.DoesNotContain(student.FullName, payload);
    }

    [Fact]
    public async Task Snapshot_reconciliation_and_student_edits_do_not_look_like_new_enrolments()
    {
        using var db = Context();
        var student = new Student { StudentNo = "ST-SAVED", FullName = "Existing learner", GuardianPhone = "phone" };
        db.Students.Attach(student); student.FullName = "Updated learner"; db.ChangeTracker.DetectChanges();
        Assert.Empty(await new StudentNotificationEventFactory().CreateAsync(db, CancellationToken.None));
    }

    [Fact]
    public void Notification_outbox_uses_the_same_database_model_as_the_student_write()
    {
        using var db = Context();
        var table = db.Model.FindEntityType(typeof(NotificationOutboxMessage));
        Assert.NotNull(table); Assert.Equal("NotificationOutbox", table!.GetTableName());
        Assert.Equal(nameof(NotificationOutboxMessage.Id), Assert.Single(table.FindPrimaryKey()!.Properties).Name);
        Assert.NotEqual(NotificationEventIdentity.Create("students", "student.created", "one"),
            NotificationEventIdentity.Create("students", "student.created", "two"));
    }

    private static StudentsDbContext Context() => new(new DbContextOptionsBuilder<StudentsDbContext>()
        .UseNpgsql("Host=localhost;Database=translation_only;Username=test;Password=test").Options);
}
