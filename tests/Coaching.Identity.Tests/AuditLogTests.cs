using System.Text.Json;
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

public sealed class AuditLogTests
{
    [Fact]
    public void Audit_permission_is_view_only_and_defaults_to_Admin()
    {
        var permission = Assert.Single(PermissionCatalog.Features, feature => feature.Key == "audit-log");
        Assert.Equal(["view"], permission.Actions);
        Assert.Contains("audit-log.view", PermissionCatalog.PermissionsForBaseRole(AppRoles.Admin));
        foreach (var role in AppRoles.All.Where(role => role != AppRoles.Admin))
            Assert.DoesNotContain("audit-log.view", PermissionCatalog.PermissionsForBaseRole(role));
        Assert.Throws<ArgumentException>(() => PermissionCatalog.ValidatePermissions(AppRoles.Student, ["audit-log.view"]));
        Assert.Equal(["audit-log.view"], PermissionCatalog.ValidatePermissions(AppRoles.Staff, ["audit-log.view"]));
    }

    [Theory]
    [InlineData(0, 20)] [InlineData(100001, 20)] [InlineData(1, 0)] [InlineData(1, 101)]
    public void Query_rejects_invalid_pagination(int page, int size) =>
        Assert.Throws<ArgumentException>(() => AuditLogInput.Validate(new(page, size)));

    [Fact]
    public void Query_validates_ranges_actions_actor_ids_and_search()
    {
        Assert.Throws<ArgumentException>(() => AuditLogInput.Validate(new(From: new(2026, 12, 7), To: new(2026, 12, 6))));
        Assert.Throws<ArgumentException>(() => AuditLogInput.Validate(new(To: DateOnly.MaxValue)));
        Assert.Throws<ArgumentException>(() => AuditLogInput.Validate(new(From: DateOnly.MinValue)));
        Assert.Throws<ArgumentException>(() => AuditLogInput.Validate(new(Action: "delete")));
        Assert.Throws<ArgumentException>(() => AuditLogInput.Validate(new(ActorId: Guid.Empty)));
        Assert.Throws<ArgumentException>(() => AuditLogInput.Validate(new(Search: new string('x', 201))));
        Assert.Throws<ArgumentException>(() => AuditLogInput.Validate(new(Search: "one\ntwo")));
        var query = AuditLogInput.Validate(new(Action: " Update ", Module: " students ", Search: " learner "));
        Assert.Equal("Update", query.Action); Assert.Equal("students", query.Module); Assert.Equal("learner", query.Search);
        Assert.Null(AuditLogInput.Validate(new(Search: "  ")).Search);
    }

    [Fact]
    public void Consumer_deduplicates_by_original_event_id_and_preserves_historical_actor_snapshot()
    {
        var message = Message() with { ActorId = Guid.NewGuid(), ActorName = "Former coordinator", ActorRole = "Coordinator" };
        var normalized = AuditRecordedConsumer.Normalize(message);
        Assert.Equal(message.EventId, normalized.Id);
        Assert.Equal(message.ActorId, normalized.ActorId);
        Assert.Equal("Former coordinator", normalized.ActorName);
        Assert.Equal("Coordinator", normalized.ActorRole);
        var command = AuditRecordedConsumer.BuildInsert(normalized);
        Assert.Contains("ON CONFLICT (\"Id\") DO NOTHING", command.Sql);
        Assert.Contains(message.EventId, command.Parameters);
        Assert.DoesNotContain("Former coordinator", command.Sql);
        Assert.Contains("Former coordinator", command.Parameters);
        Assert.DoesNotContain(command.Parameters, value => value is null || value is DBNull);
    }

    [Theory]
    [InlineData("PasswordHash")] [InlineData("AccessToken")] [InlineData("Email")]
    [InlineData("PhoneNumber")] [InlineData("PhotoContent")] [InlineData("NationalId")]
    public void Consumer_scrubs_sensitive_fields_even_when_publisher_forgot_to_redact(string field)
    {
        var row = AuditRecordedConsumer.Normalize(Message() with { Changes = [new(field, "secret-before", "secret-after")] });
        var change = Assert.Single(JsonSerializer.Deserialize<AuditFieldChange[]>(row.ChangesJson)!);
        Assert.True(change.Redacted); Assert.Null(change.Before); Assert.Null(change.After);
        Assert.DoesNotContain("secret-before", row.ChangesJson); Assert.DoesNotContain("secret-after", row.ChangesJson);
    }

    [Fact]
    public void Consumer_retains_useful_values_but_bounds_size_and_honors_explicit_redaction()
    {
        var row = AuditRecordedConsumer.Normalize(Message() with { Changes = [
            new("TotalAmount", "2000.00", "2200.00"), new("Notes", null, new string('x', 3000)),
            new("CustomField", "hidden", "hidden", true)] });
        var changes = JsonSerializer.Deserialize<AuditFieldChange[]>(row.ChangesJson)!;
        Assert.Equal("2200.00", changes[0].After); Assert.False(changes[0].Redacted);
        Assert.Equal(2000, changes[1].After!.Length);
        Assert.True(changes[2].Redacted); Assert.Null(changes[2].After);
    }

    [Fact]
    public void Invalid_service_module_entity_actions_and_empty_diffs_fault_delivery()
    {
        var invalid = new[] { Message() with { EventId = Guid.Empty }, Message() with { Service = "unknown" },
            Message() with { Service = "identity" }, Message() with { Module = "access-control" },
            Message() with { EntityType = "RefreshToken" }, Message() with { Action = "Read" },
            Message() with { Changes = [] }, Message() with { RecordId = "" },
            Message() with { Changes = [new("Bad\nField", null, "x")] } };
        foreach (var message in invalid) Assert.Throws<ArgumentException>(() => AuditRecordedConsumer.Normalize(message));
    }

    [Fact]
    public void Schema_has_no_source_foreign_keys_so_deleting_accounts_cannot_erase_audit_history()
    {
        using var db = Context();
        var entity = db.Model.FindEntityType(typeof(AuditLog))!;
        Assert.Empty(entity.GetForeignKeys());
        Assert.Equal(nameof(AuditLog.Id), Assert.Single(entity.FindPrimaryKey()!.Properties).Name);
        Assert.Contains(entity.GetIndexes(), index => index.Properties.Select(property => property.Name).SequenceEqual(["Module", "OccurredAt"]));
    }

    [Fact]
    public void Filter_uses_Dhaka_day_boundaries_and_parameterized_literal_search()
    {
        using var db = Context();
        var query = AuditLogInput.Validate(new(From: new(2026, 12, 6), To: new(2026, 12, 6),
            Module: "students", Action: "Update", ActorId: Guid.Parse("c0000000-0000-4000-8000-000000000001"), Search: "A%_B"));
        var sql = AuditLogStore.Filter(db.AuditLogs, query).ToQueryString();
        Assert.Contains("2026-12-05T18:00:00", sql); Assert.Contains("2026-12-06T18:00:00", sql);
        Assert.Contains("ILIKE", sql); Assert.Contains("ESCAPE", sql);
        Assert.Contains("A\\%\\_B", sql);
        Assert.Contains("\"ActorId\"", sql); Assert.Contains("\"Module\"", sql); Assert.Contains("\"Action\"", sql);
    }

    private static AuditRecorded Message() => new(Guid.NewGuid(), "students", "students", "Student", Guid.NewGuid().ToString(),
        "DEMO-ST-0001", "Update", DateTimeOffset.UtcNow, null, "System", null, "correlation-test",
        [new("FullName", "Before learner", "After learner")]);

    private static IdentityDbContext Context() => new(new DbContextOptionsBuilder<IdentityDbContext>()
        .UseNpgsql("Host=localhost;Database=unused;Username=unused;Password=unused").Options);
}
