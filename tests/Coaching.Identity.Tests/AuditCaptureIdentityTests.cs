using Coaching.BuildingBlocks.Auditing;
using Coaching.BuildingBlocks.Messaging.Auditing;
using Coaching.BuildingBlocks.Security;
using Coaching.Identity.Domain;
using Coaching.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coaching.Identity.Tests;

public sealed class AuditCaptureIdentityTests
{
    private static readonly AuditActor Actor = new(Guid.NewGuid(), "Administrator", AppRoles.Admin, "identity-audit-test");

    [Fact]
    public void Password_reset_is_audited_without_exposing_hashes_or_access_revisions()
    {
        using var db = Context();
        var user = new AppUser("private@example.test", "A user", AppRoles.Staff);
        user.SetPasswordHash("before-secret-hash");
        db.AppUsers.Attach(user);
        user.ResetPasswordHash("after-secret-hash");
        db.ChangeTracker.DetectChanges();
        var record = AuditChangeCapture.Capture(db.Entry(user), "identity", Actor, Guid.NewGuid(), DateTimeOffset.UtcNow)!;
        Assert.Equal("Update", record.Action); Assert.Equal("user-accounts", record.Module);
        Assert.Equal(Actor.Id, record.ActorId); Assert.Equal(user.Id.ToString(), record.RecordId);
        var change = Assert.Single(record.Changes);
        Assert.Equal("PasswordHash", change.Field); Assert.True(change.Redacted);
        Assert.Equal(AuditValuePolicy.RedactedValue, change.Before); Assert.Equal(AuditValuePolicy.RedactedValue, change.After);
    }

    [Fact]
    public void Technical_revision_only_updates_produce_no_business_audit()
    {
        using var db = Context();
        var user = new AppUser("private@example.test", "A user", AppRoles.Staff); user.SetPasswordHash("hash");
        db.AppUsers.Attach(user);
        db.Entry(user).Property(nameof(AppUser.SecurityVersion)).CurrentValue = 3;
        db.Entry(user).Property(nameof(AppUser.Revision)).CurrentValue = 3;
        db.ChangeTracker.DetectChanges();
        Assert.Equal(EntityState.Modified, db.Entry(user).State);
        Assert.Null(AuditChangeCapture.Capture(db.Entry(user), "identity", Actor, Guid.NewGuid(), DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Role_permission_changes_preserve_before_and_after_grants()
    {
        using var db = Context();
        var role = new AccessRole("Collector", AppRoles.Staff, false, ["fee-collections.view"]);
        db.AccessRoles.Attach(role);
        role.Update(["fee-collections.view", "fee-collections.create"], true);
        db.ChangeTracker.DetectChanges();
        var record = AuditChangeCapture.Capture(db.Entry(role), "identity", Actor, Guid.NewGuid(), DateTimeOffset.UtcNow)!;
        Assert.Equal("Update", record.Action); Assert.Equal("access-control", record.Module); Assert.Equal("Collector", record.RecordId);
        var change = Assert.Single(record.Changes);
        Assert.Equal("Permissions", change.Field); Assert.False(change.Redacted);
        Assert.Equal("[\"fee-collections.view\"]", change.Before);
        Assert.Equal("[\"fee-collections.create\",\"fee-collections.view\"]", change.After);
    }

    [Fact]
    public void Account_status_transitions_are_classified_separately_from_edits()
    {
        using var db = Context();
        var user = new AppUser("private@example.test", "A user", AppRoles.Staff); user.SetPasswordHash("hash");
        db.AppUsers.Attach(user);
        user.SetActive(false); db.ChangeTracker.DetectChanges();
        var disabled = AuditChangeCapture.Capture(db.Entry(user), "identity", Actor, Guid.NewGuid(), DateTimeOffset.UtcNow)!;
        Assert.Equal("Deactivate", disabled.Action); Assert.Equal("false", Assert.Single(disabled.Changes).After);
        db.ChangeTracker.AcceptAllChanges();
        user.SetActive(true); db.ChangeTracker.DetectChanges();
        var enabled = AuditChangeCapture.Capture(db.Entry(user), "identity", Actor, Guid.NewGuid(), DateTimeOffset.UtcNow)!;
        Assert.Equal("Activate", enabled.Action); Assert.Equal("true", Assert.Single(enabled.Changes).After);
    }

    private static IdentityDbContext Context() => new(new DbContextOptionsBuilder<IdentityDbContext>()
        .UseNpgsql("Host=localhost;Database=unused;Username=unused;Password=unused").Options);
}
