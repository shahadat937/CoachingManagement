using System.Security.Claims;
using System.Text.Json;
using Coaching.BuildingBlocks.Auditing;
using Coaching.BuildingBlocks.Contracts;
using Coaching.BuildingBlocks.Messaging.Auditing;
using Coaching.Students.Domain;
using Coaching.Students.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coaching.Students.Tests;

public sealed class AuditCaptureTests
{
    private static readonly AuditActor Actor = new(Guid.NewGuid(), "Audit manager", "Admin", "audit-test");

    [Fact]
    public void Created_student_captures_actor_record_and_redacted_contacts_without_serializing_secrets()
    {
        using var db = Context();
        var student = Student(); db.Students.Add(student);
        var audit = Capture(db, student)!;
        Assert.Equal("Create", audit.Action); Assert.Equal("students", audit.Module);
        Assert.Equal(student.Id.ToString(), audit.RecordId); Assert.Equal(student.StudentNo, audit.Reference);
        Assert.Equal(Actor.Id, audit.ActorId); Assert.Equal(Actor.CorrelationId, audit.CorrelationId);
        Assert.Equal(student.FullName, Assert.Single(audit.Changes, field => field.Field == "FullName").After);
        var phone = Assert.Single(audit.Changes, field => field.Field == "GuardianPhone");
        Assert.True(phone.Redacted); Assert.Null(phone.Before); Assert.Equal(AuditValuePolicy.RedactedValue, phone.After);
        var json = JsonSerializer.Serialize(audit);
        Assert.DoesNotContain(student.GuardianPhone, json); Assert.DoesNotContain(student.DeviceUserId!, json);
    }

    [Fact]
    public void Student_address_changes_are_redacted_before_audit_delivery()
    {
        using var db = Context();
        var student = Student();
        student.PresentAddress = "private-present-address";
        student.PermanentAddress = "private-permanent-address";
        db.Students.Add(student);

        var audit = Capture(db, student)!;
        foreach (var name in new[] { nameof(student.PresentAddress), nameof(student.PermanentAddress) })
        {
            var change = Assert.Single(audit.Changes, field => field.Field == name);
            Assert.True(change.Redacted);
            Assert.Equal(AuditValuePolicy.RedactedValue, change.After);
        }
        var json = JsonSerializer.Serialize(audit);
        Assert.DoesNotContain(student.PresentAddress, json);
        Assert.DoesNotContain(student.PermanentAddress, json);
    }

    [Fact]
    public void Edit_tracks_only_real_before_after_differences_and_ignores_noop_marked_properties()
    {
        using var db = Context();
        var student = Student(); db.Attach(student); student.FullName = "Updated learner";
        db.ChangeTracker.DetectChanges();
        db.Entry(student).Property(value => value.GuardianPhone).IsModified = true;
        var audit = Capture(db, student)!;
        Assert.Equal("Update", audit.Action);
        var field = Assert.Single(audit.Changes);
        Assert.Equal("FullName", field.Field); Assert.Equal("Original learner", field.Before); Assert.Equal("Updated learner", field.After);
    }

    [Theory]
    [InlineData(true, false, "Deactivate")]
    [InlineData(false, true, "Activate")]
    public void Active_transitions_keep_the_old_and_new_state(bool before, bool after, string action)
    {
        using var db = Context();
        var student = Student(); student.IsActive = before; db.Attach(student); student.IsActive = after;
        db.ChangeTracker.DetectChanges();
        var audit = Capture(db, student)!;
        Assert.Equal(action, audit.Action);
        var active = Assert.Single(audit.Changes);
        Assert.Equal(before ? "true" : "false", active.Before); Assert.Equal(after ? "true" : "false", active.After);
    }

    [Fact]
    public void Physical_delete_preserves_old_snapshot_after_source_record_disappears()
    {
        using var db = Context();
        var student = Student(); db.Attach(student); db.Remove(student);
        var audit = Capture(db, student)!;
        Assert.Equal("Delete", audit.Action); Assert.All(audit.Changes, field => Assert.Null(field.After));
        Assert.Equal(student.FullName, Assert.Single(audit.Changes, field => field.Field == "FullName").Before);
    }

    [Fact]
    public void Photo_changes_are_audited_using_student_key_without_image_bytes()
    {
        using var db = Context();
        var photo = new StudentPhoto { StudentId = Guid.NewGuid(), Content = [1, 2, 3, 4], ContentType = "image/jpeg", SizeBytes = 4 };
        db.StudentPhotos.Add(photo);
        var audit = AuditChangeCapture.Capture(db.Entry(photo), "students", Actor, Guid.NewGuid(), DateTimeOffset.UtcNow)!;
        Assert.Equal(photo.StudentId.ToString(), audit.RecordId); Assert.Equal("StudentPhoto", audit.EntityType);
        var field = Assert.Single(audit.Changes, field => field.Field == "Content");
        Assert.True(field.Redacted); Assert.Equal(AuditValuePolicy.RedactedValue, field.After);
        Assert.DoesNotContain(Convert.ToBase64String(photo.Content), JsonSerializer.Serialize(audit));
    }

    [Fact]
    public void Delivery_metadata_is_never_audited_and_audit_outbox_is_in_source_database()
    {
        using var db = Context();
        var message = new AuditOutboxMessage { Id = Guid.NewGuid(), Payload = "internal", OccurredAt = DateTimeOffset.UtcNow };
        db.Add(message);
        Assert.Null(AuditChangeCapture.Capture(db.Entry(message), "students", Actor, Guid.NewGuid(), DateTimeOffset.UtcNow));
        Assert.Equal("AuditOutbox", db.Model.FindEntityType(typeof(AuditOutboxMessage))!.GetTableName());
        var student = Student(); db.Attach(student);
        Assert.Null(Capture(db, student));
    }

    [Theory]
    [InlineData("PasswordHash")]
    [InlineData("refresh_token")]
    [InlineData("ApiKey")]
    [InlineData("NationalId")]
    [InlineData("DeviceUserId")]
    [InlineData("Content")]
    public void Sensitive_field_policy_covers_credentials_private_documents_and_biometrics(string field)
        => Assert.True(AuditValuePolicy.IsSensitiveField(field));

    [Fact]
    public void Actor_is_taken_only_from_authenticated_claims_with_a_system_fallback()
    {
        var context = new DefaultHttpContext { TraceIdentifier = "request-123" };
        var provider = new HttpAuditActorProvider(new HttpContextAccessor { HttpContext = context });
        context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", Actor.Id!.Value.ToString()), new Claim("name", "Forged") ]));
        Assert.Null(provider.GetActor().Id); Assert.Equal("System", provider.GetActor().Name);
        context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", Actor.Id.Value.ToString()), new Claim("name", Actor.Name), new Claim("role", Actor.Role!)], "Bearer"));
        var actor = provider.GetActor(); Assert.Equal(Actor.Id, actor.Id); Assert.Equal(Actor.Name, actor.Name); Assert.Equal("Admin", actor.Role);
    }

    [Fact]
    public void Long_values_are_bounded_and_numbers_are_culture_independent()
    {
        Assert.Equal(AuditValuePolicy.MaximumValueLength, AuditValuePolicy.Format(new string('x', 3000))!.Length);
        Assert.Equal("1234.56", AuditValuePolicy.Format(1234.56m));
    }

    private static AuditRecorded? Capture(StudentsDbContext db, Student student) => AuditChangeCapture.Capture(db.Entry(student), "students", Actor, Guid.NewGuid(), DateTimeOffset.UtcNow);
    private static Student Student() => new() { StudentNo = "ST-AUDIT", FullName = "Original learner", GuardianPhone = "private-phone-017", DeviceUserId = "private-biometric-18", ClassLevel = 1 };
    private static StudentsDbContext Context() => new(new DbContextOptionsBuilder<StudentsDbContext>().UseNpgsql("Host=localhost;Database=translation_only;Username=test;Password=test").Options);
}
