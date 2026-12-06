using System.Security.Claims;
using Coaching.BuildingBlocks.Contracts;
using Coaching.BuildingBlocks.Security;
using Coaching.Identity.Application;
using Coaching.Identity.Domain;
using Coaching.Identity.Infrastructure;
using Coaching.Identity.Infrastructure.Messaging;
using Coaching.Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coaching.Identity.Tests;

public sealed class NotificationTests
{
    private static readonly Guid StudentOne = Guid.Parse("ed200000-0000-4000-8000-000000000001");
    private static readonly Guid StudentTwo = Guid.Parse("ed200000-0000-4000-8000-000000000002");
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow.AddMinutes(1);

    [Fact]
    public void Materialization_uses_current_custom_role_grants_and_profile_ownership()
    {
        var manager = User("Collector", AppRoles.Staff);
        var student = User("Learner", AppRoles.Student, StudentOne);
        var otherStudent = User("Learner", AppRoles.Student, StudentTwo);
        var excluded = User("Examiner", AppRoles.Teacher);
        var roles = new[] { Role("Collector", AppRoles.Staff, "fee-collections.view"), Role("Learner", AppRoles.Student, "student-portal.view"), Role("Examiner", AppRoles.Teacher, "exams.view") };
        var rows = NotificationRecipients.Create(Event("invoice.created", [StudentOne]), [manager, student, otherStudent, excluded], roles);
        Assert.Equal(2, rows.Count);
        var own = Assert.Single(rows, note => note.UserId == student.Id);
        Assert.Equal(StudentOne, own.ScopeStudentId); Assert.Equal("portal", own.TargetType); Assert.Null(own.TargetId);
        var management = Assert.Single(rows, note => note.UserId == manager.Id);
        Assert.Equal("fee-collections.view", management.RequiredPermission); Assert.Equal("invoice", management.TargetType);
        Assert.DoesNotContain(rows, note => note.UserId == otherStudent.Id || note.UserId == excluded.Id);
    }

    [Fact]
    public void Inactive_accounts_roles_and_accounts_created_after_the_event_do_not_receive_old_alerts()
    {
        var inactive = User("Collector", AppRoles.Staff); inactive.SetActive(false);
        var disabledRoleUser = User("Disabled", AppRoles.Staff);
        var late = User("Collector", AppRoles.Staff);
        typeof(Coaching.BuildingBlocks.Entity).GetProperty(nameof(AppUser.CreatedAt))!.SetValue(late, Now.AddDays(1));
        var disabled = Role("Disabled", AppRoles.Staff, "fee-collections.view"); disabled.Update(disabled.Permissions, false);
        Assert.Empty(NotificationRecipients.Create(Event("invoice.created"), [inactive, disabledRoleUser, late],
            [Role("Collector", AppRoles.Staff, "fee-collections.view"), disabled]));
    }

    [Fact]
    public void Student_account_types_never_receive_management_alerts_even_with_invalid_broad_grants()
    {
        var student = User("Learner", AppRoles.Student, StudentOne);
        var rows = NotificationRecipients.Create(Event("expense.created"), [student],
            [Role("Learner", AppRoles.Student, "expenses.view", "student-portal.view")]);
        Assert.Empty(rows);
    }

    [Fact]
    public void Personal_account_alerts_are_generic_and_do_not_duplicate_manager_alerts()
    {
        var user = User(AppRoles.Admin, AppRoles.Admin);
        var message = Event("account.access-changed") with { TargetUserId = user.Id, Reference = "Sensitive administrator name" };
        var own = Assert.Single(NotificationRecipients.Create(message, [user], [Role(AppRoles.Admin, AppRoles.Admin)]));
        Assert.Null(own.Reference); Assert.Null(own.RequiredPermission); Assert.Null(own.TargetType); Assert.Null(own.TargetId);
    }

    [Fact]
    public void Stable_event_and_recipient_identity_supports_at_least_once_delivery()
    {
        var user = User("Collector", AppRoles.Staff);
        var message = Event("payment.received");
        var role = Role("Collector", AppRoles.Staff, "fee-collections.view");
        var first = Assert.Single(NotificationRecipients.Create(message, [user], [role]));
        var replay = Assert.Single(NotificationRecipients.Create(message, [user], [role]));
        Assert.Equal(first.Id, replay.Id);
        Assert.NotEqual(first.Id, NotificationRecipients.Id(message.EventId, Guid.NewGuid()));
        using var db = Context();
        var indexes = db.Model.FindEntityType(typeof(UserNotification))!.GetIndexes();
        Assert.Contains(indexes, index => index.IsUnique && index.Properties.Select(property => property.Name).SequenceEqual(["EventId", "UserId"]));
    }

    [Fact]
    public void Consumer_bulk_insert_uses_SQL_NULL_and_only_supported_non_null_parameter_values()
    {
        var personal = new UserNotification
        {
            Id = Guid.NewGuid(), EventId = Guid.NewGuid(), UserId = Guid.NewGuid(),
            Kind = "account.created", CreatedAt = Now,
        };
        var own = new UserNotification
        {
            Id = Guid.NewGuid(), EventId = Guid.NewGuid(), UserId = Guid.NewGuid(),
            Kind = "invoice.created", CreatedAt = Now, Reference = "An invoice 'reference'", RequiredPermission = "student-portal.view",
            ScopeStudentId = StudentOne, TargetType = "portal",
        };
        var command = NotificationRaisedConsumer.BuildInsert([personal, own]);
        Assert.Contains("({0},{1},{2},{3},NULL,{4},NULL,NULL,NULL,NULL)", command.Sql);
        Assert.Contains("ON CONFLICT (\"EventId\",\"UserId\") DO NOTHING", command.Sql);
        Assert.DoesNotContain("An invoice 'reference'", command.Sql);
        Assert.Contains("An invoice 'reference'", command.Parameters);
        Assert.DoesNotContain(command.Parameters, value => value is null || value is DBNull);
        Assert.Equal(14, command.Parameters.Length);
        Assert.Throws<ArgumentException>(() => NotificationRaisedConsumer.BuildInsert([]));
    }

    [Fact]
    public void Re_linking_a_student_account_hides_old_profile_alerts_even_for_the_same_user()
    {
        var user = User("Learner", AppRoles.Student, StudentOne);
        var own = Assert.Single(NotificationRecipients.Create(Event("exam.published", [StudentOne]), [user],
            [Role("Learner", AppRoles.Student, "student-portal.view")]));
        Assert.True(NotificationAccess.Visible(own, Audience(user, ["student-portal.view"], StudentOne)));
        Assert.False(NotificationAccess.Visible(own, Audience(user, ["student-portal.view"], StudentTwo)));
        Assert.False(NotificationAccess.Visible(own, Audience(user, [], StudentOne)));
    }

    [Fact]
    public void Revoked_permissions_and_other_user_ids_hide_existing_alerts()
    {
        var user = User("Collector", AppRoles.Staff);
        var alert = Assert.Single(NotificationRecipients.Create(Event("invoice.created"), [user], [Role("Collector", AppRoles.Staff, "fee-collections.view")]));
        Assert.True(NotificationAccess.Visible(alert, Audience(user, ["fee-collections.view"])));
        Assert.False(NotificationAccess.Visible(alert, Audience(user, [])));
        Assert.False(NotificationAccess.Visible(alert, new(Guid.NewGuid(), AppRoles.Staff, null, ["fee-collections.view"])));
        Assert.False(NotificationAccess.Visible(alert, new(user.Id, AppRoles.Student, StudentOne, ["fee-collections.view"])));
    }

    [Fact]
    public void Personal_alerts_remain_visible_without_any_module_permissions()
    {
        var user = User("NoFeatures", AppRoles.Guardian);
        var own = Assert.Single(NotificationRecipients.Create(Event("account.created") with { TargetUserId = user.Id }, [user], [Role("NoFeatures", AppRoles.Guardian)]));
        Assert.True(NotificationAccess.Visible(own, Audience(user, [])));
    }

    [Theory]
    [InlineData("student.created", "students.view", "student")]
    [InlineData("exam.published", "exams.view", "exam")]
    [InlineData("exam.reopened", "exams.view", "exam")]
    [InlineData("role.updated", "access-control.view", "access-control")]
    [InlineData("expense.voided", "expenses.view", "expense")]
    [InlineData("payroll.paid", "payroll.view", "employee")]
    public void Known_events_produce_allowlisted_targets(string kind, string permission, string targetType)
    {
        var user = User("Manager", AppRoles.Staff);
        var note = Assert.Single(NotificationRecipients.Create(Event(kind), [user], [Role("Manager", AppRoles.Staff, permission)]));
        Assert.Equal(targetType, note.TargetType);
        if (kind == "role.updated") Assert.Null(note.TargetId); else Assert.NotNull(note.TargetId);
    }

    [Fact]
    public void Unknown_or_invalid_events_are_ignored_without_creating_inbox_rows()
    {
        var user = User(AppRoles.Admin, AppRoles.Admin);
        var roles = new[] { Role(AppRoles.Admin, AppRoles.Admin) };
        Assert.Empty(NotificationRecipients.Create(Event("unknown"), [user], roles));
        Assert.Empty(NotificationRecipients.Create(Event("invoice.created") with { EventId = Guid.Empty }, [user], roles));
        Assert.Empty(NotificationRecipients.Create(Event("invoice.created") with { EntityId = Guid.Empty }, [user], roles));
        Assert.Empty(NotificationRecipients.Create(Event("invoice.created") with { Reference = new string('x', 257) }, [user], roles));
    }

    [Fact]
    public void All_inbox_queries_apply_owner_permission_and_profile_filters_in_SQL()
    {
        using var db = Context();
        var user = User("Learner", AppRoles.Student, StudentOne);
        var sql = new NotificationStore(db, TimeProvider.System).VisibleQuery(Audience(user, ["student-portal.view"], StudentOne)).ToQueryString();
        Assert.Contains("WHERE", sql); Assert.Contains("\"UserId\"", sql); Assert.Contains("\"ScopeStudentId\"", sql);
        Assert.Contains(user.Id.ToString(), sql); Assert.Contains(StudentOne.ToString(), sql);
        var manager = User("Collector", AppRoles.Staff);
        var managerSql = new NotificationStore(db, TimeProvider.System).VisibleQuery(Audience(manager, ["fee-collections.view"])).ToQueryString();
        Assert.Contains("\"RequiredPermission\"", managerSql); Assert.Contains("fee-collections.view", managerSql);
    }

    [Theory]
    [InlineData(null)] [InlineData("")] [InlineData("-1")] [InlineData("1.5")] [InlineData("9223372036854775808")]
    public void Mark_all_requires_a_nonnegative_bigint_cursor(string? value) =>
        Assert.Throws<ArgumentException>(() => NotificationInput.Snapshot(value));

    [Fact]
    public void Snapshot_is_lossless_above_JavaScript_integer_precision()
    {
        Assert.Equal(9007199254740993L, NotificationInput.Snapshot("9007199254740993"));
        Assert.Equal(0L, NotificationInput.Snapshot("0"));
        Assert.Throws<ArgumentException>(() => NotificationInput.Page(0, 10));
        Assert.Throws<ArgumentException>(() => NotificationInput.Page(1, 51));
    }

    [Fact]
    public async Task Account_and_role_factories_emit_only_meaningful_committed_changes()
    {
        using var db = Context();
        var factory = new IdentityNotificationEventFactory(TimeProvider.System);
        var user = User("Collector", AppRoles.Staff); db.AppUsers.Add(user);
        var created = Assert.Single(await factory.CreateAsync(db, default));
        Assert.Equal("account.created", created.Kind); Assert.Equal(user.Id, created.TargetUserId);
        db.Entry(user).State = EntityState.Unchanged;
        user.SetPasswordHash("replacement-hash");
        Assert.Empty(await factory.CreateAsync(db, default)); // A normal login rehash does not change access.
        user.ResetPasswordHash("reset-hash");
        var changed = Assert.Single(await factory.CreateAsync(db, default));
        Assert.Equal("account.access-changed", changed.Kind);
        Assert.NotEqual(created.EventId, changed.EventId);
        db.Entry(user).State = EntityState.Unchanged;
        var role = Role("Collector", AppRoles.Staff, "students.view"); db.AccessRoles.Attach(role);
        Assert.Empty(await factory.CreateAsync(db, default));
        role.Update(["students.view", "students.create"], true);
        var roleChange = Assert.Single(await factory.CreateAsync(db, default));
        Assert.Equal("role.updated", roleChange.Kind); Assert.Equal(Guid.Empty, roleChange.EntityId);
    }

    private static IdentityDbContext Context() => new(new DbContextOptionsBuilder<IdentityDbContext>()
        .UseNpgsql("Host=localhost;Database=unused;Username=unused;Password=unused").Options);
    private static AppUser User(string name, string baseRole, Guid? studentId = null)
    {
        var user = new AppUser(Guid.NewGuid().ToString("N") + "@test.local", "Notification user", name, baseRole);
        user.SetInitialLinks(studentId, null); user.SetPasswordHash("test-hash");
        return user;
    }
    private static AccessRole Role(string name, string baseRole, params string[] permissions) => new(name, baseRole, name == AppRoles.Admin, permissions);
    private static NotificationRaised Event(string kind, Guid[]? students = null) => new(Guid.NewGuid(), kind, Guid.NewGuid(), "Reference", Now, students);
    private static NotificationAudience Audience(AppUser user, string[] permissions, Guid? studentId = null) => new(user.Id, user.BaseRole, studentId, permissions);
}
