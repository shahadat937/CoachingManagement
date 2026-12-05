using System.Text.Json;
using Coaching.Accounts.Application;
using Coaching.Accounts.Application.Features;
using Coaching.Accounts.Domain;
using Coaching.Accounts.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coaching.Accounts.Tests;

public sealed class OrganogramTests
{
    private static readonly OrgChartActor Actor = new(Guid.NewGuid(), "Organization operator");
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 8, 0, 0, TimeSpan.Zero);
    private static readonly TimeProvider Clock = new FixedClock();
    private static OrgPositionInput Position(Guid? parent = null, Guid? staff = null, bool active = true) =>
        new(Guid.NewGuid(), "Position", "Academic", parent, staff, 0, active, null);
    private static SaveOrganogramCommand Save(params OrgPositionInput[] positions) => new(Guid.NewGuid(), 0, positions, Actor);
    private static OrgStaffReference Staff(bool active = true) => new(Guid.NewGuid(), "TCH-01", "Test teacher", "Teacher", "Teacher", active);

    [Fact]
    public async Task Saves_complete_chart_normalizes_text_and_records_global_revision_and_actor()
    {
        var store = new FakeStore(); var member = Staff(); store.Staff.Add(member);
        var director = Position() with { Title = "  Academy   director  ", Department = "  Management  ", Notes = "  Office   head " };
        var teacher = Position(director.Id, member.Id);
        var request = Save(teacher, director);
        var result = await new SaveOrganogramHandler(store, Clock).Handle(request, default);
        Assert.Equal(1, result.Revision); Assert.True(result.CanManage); Assert.Equal(2, result.Positions.Count);
        Assert.Equal("Academy director", result.Positions.Single(item => item.Id == director.Id).Title);
        Assert.Equal("Management", result.Positions.Single(item => item.Id == director.Id).Department);
        Assert.Equal("Office head", result.Positions.Single(item => item.Id == director.Id).Notes);
        Assert.Equal(Now, result.LastUpdatedAt); Assert.Equal(Actor.Name, result.LastUpdatedByName);
        var audit = Assert.Single(store.Changes);
        Assert.Equal(Actor.Id, audit.CreatedById); Assert.Equal(request.RequestId, audit.RequestId);
        Assert.Equal(1, audit.Revision); Assert.Equal(64, audit.PayloadHash.Length); Assert.Equal(1, store.Saves);
    }

    [Fact]
    public async Task Vacancies_multiple_roots_and_multiple_positions_for_one_person_are_allowed()
    {
        var store = new FakeStore(); var member = Staff(); store.Staff.Add(member);
        var result = await new SaveOrganogramHandler(store, Clock).Handle(Save(Position(staff: member.Id), Position(staff: member.Id), Position()), default);
        Assert.Equal(3, result.Positions.Count);
        Assert.Equal(2, result.Positions.Count(item => item.StaffId == member.Id));
        Assert.Single(result.Positions, item => item.StaffId is null);
    }

    [Fact]
    public async Task Rejects_self_reporting_two_node_cycles_and_cycles_in_archived_positions()
    {
        var a = Position(); var b = Position(a.Id);
        var handler = new SaveOrganogramHandler(new FakeStore(), Clock);
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(Save(a with { ParentId = a.Id }), default));
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(Save(a with { ParentId = b.Id }, b), default));
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(Save(a with { ParentId = b.Id, IsActive = false }, b with { IsActive = false }), default));
    }

    [Fact]
    public async Task Requires_existing_reporting_position_and_active_parent_for_active_children()
    {
        var store = new FakeStore(); var handler = new SaveOrganogramHandler(store, Clock);
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(Save(Position(Guid.NewGuid())), default));
        var parent = Position(active: false); var child = Position(parent.Id);
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(Save(parent, child), default));
        Assert.Equal(0, store.Saves); Assert.Empty(store.Positions);
        var archived = await handler.Handle(Save(parent, child with { IsActive = false }), default);
        Assert.Equal(2, archived.Positions.Count(item => !item.IsActive));
    }

    [Fact]
    public async Task Twelve_reporting_levels_are_allowed_but_a_thirteenth_is_rejected()
    {
        var positions = new List<OrgPositionInput>();
        for (var i = 0; i < 13; i++) positions.Add(Position(positions.LastOrDefault()?.Id));
        var accepted = await new SaveOrganogramHandler(new FakeStore(), Clock).Handle(Save(positions.Take(12).ToArray()), default);
        Assert.Equal(12, accepted.Positions.Count);
        await Assert.ThrowsAsync<FinanceInputException>(() => new SaveOrganogramHandler(new FakeStore(), Clock).Handle(Save(positions.ToArray()), default));
    }

    [Fact]
    public async Task Existing_positions_must_be_archived_instead_of_removed()
    {
        var store = new FakeStore(); var handler = new SaveOrganogramHandler(store, Clock); var position = Position();
        await handler.Handle(Save(position), default);
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(new(Guid.NewGuid(), 1, [], Actor), default));
        var archived = await handler.Handle(new(Guid.NewGuid(), 1, [position with { IsActive = false }], Actor), default);
        Assert.False(Assert.Single(archived.Positions).IsActive); Assert.Equal(2, archived.Revision);
    }

    [Fact]
    public async Task New_assignments_require_existing_active_staff_and_validate_before_staging_changes()
    {
        var store = new FakeStore(); var member = Staff(false); store.Staff.Add(member);
        var handler = new SaveOrganogramHandler(store, Clock);
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(Save(Position(staff: member.Id)), default));
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(Save(Position(), Position(staff: Guid.NewGuid())), default));
        Assert.Equal(0, store.Saves); Assert.Empty(store.Positions); Assert.Empty(store.Changes);
    }

    [Fact]
    public async Task Retains_an_inactive_staff_assignment_but_does_not_allow_new_inactive_assignments()
    {
        var store = new FakeStore(); var member = Staff(); store.Staff.Add(member);
        var handler = new SaveOrganogramHandler(store, Clock); var position = Position(staff: member.Id);
        await handler.Handle(Save(position), default);
        store.Staff[0] = member with { IsActive = false };
        var retained = await handler.Handle(new(Guid.NewGuid(), 1, [position with { Title = "Senior teacher" }], Actor), default);
        Assert.Equal(member.Id, Assert.Single(retained.Positions).StaffId);
        Assert.False(Assert.Single(retained.Staff).IsActive);
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(new(Guid.NewGuid(), 2,
            [position with { Title = "Senior teacher" }, Position(staff: member.Id)], Actor), default));
    }

    [Fact]
    public async Task Replay_returns_current_chart_after_later_saves_without_reapplying_old_relationships()
    {
        var store = new FakeStore(); var handler = new SaveOrganogramHandler(store, Clock);
        var parent = Position(); var child = Position(); var first = Save(parent, child);
        await handler.Handle(first, default);
        await handler.Handle(new(Guid.NewGuid(), 1, [parent, child with { ParentId = parent.Id }], Actor), default);
        var replay = await handler.Handle(first, default);
        Assert.Equal(2, replay.Revision); Assert.Equal(parent.Id, replay.Positions.Single(item => item.Id == child.Id).ParentId);
        Assert.Equal(2, store.Saves); Assert.Equal(2, store.Changes.Count);
    }

    [Fact]
    public async Task Replay_hash_is_stable_for_input_order_and_normalized_text_but_rejects_changed_payloads()
    {
        var store = new FakeStore(); var handler = new SaveOrganogramHandler(store, Clock);
        var a = Position() with { Title = "  Academic   coordinator " }; var b = Position(); var request = Save(a, b);
        await handler.Handle(request, default);
        var replay = await handler.Handle(request with { Positions = [b, a with { Title = "Academic coordinator" }] }, default);
        Assert.Equal(1, replay.Revision); Assert.Equal(1, store.Saves);
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(request with { Positions = [a with { Department = "Office" }, b] }, default));
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(request with { Revision = 1 }, default));
    }

    [Fact]
    public async Task Current_global_revision_is_required_even_when_different_positions_are_edited()
    {
        var store = new FakeStore(); var handler = new SaveOrganogramHandler(store, Clock);
        var a = Position(); var b = Position(); await handler.Handle(Save(a, b), default);
        var before = store.Positions.Select(OrganogramRules.Position).ToArray();
        await Assert.ThrowsAsync<FinanceConflictException>(() => handler.Handle(new(Guid.NewGuid(), 0, [a, b with { ParentId = a.Id }], Actor), default));
        Assert.Equal(before, store.Positions.Select(OrganogramRules.Position)); Assert.Equal(1, store.Saves);
    }

    [Fact]
    public async Task Resolves_a_concurrent_identical_save_using_its_committed_request_receipt()
    {
        var store = new FakeStore();
        store.BeforeSave = () =>
        {
            store.Changes.Add(Assert.Single(store.PendingChanges));
            throw new FinanceConflictException("Concurrent save");
        };
        var result = await new SaveOrganogramHandler(store, Clock).Handle(Save(Position()), default);
        Assert.Equal(1, result.Revision); Assert.Single(result.Positions); Assert.Single(store.Changes);
        Assert.Equal(1, store.Clears);
    }

    [Fact]
    public async Task Missing_actor_and_invalid_request_ids_cannot_change_the_chart()
    {
        var store = new FakeStore(); var handler = new SaveOrganogramHandler(store, Clock);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => handler.Handle(Save(Position()) with { Actor = new(Guid.Empty, "Operator") }, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => handler.Handle(Save(Position()) with { Actor = new(Guid.NewGuid(), " ") }, default));
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(Save(Position()) with { RequestId = Guid.Empty }, default));
        Assert.Empty(store.Positions); Assert.Equal(0, store.Saves);
    }

    [Fact]
    public async Task Validates_position_limits_ids_text_and_order()
    {
        var handler = new SaveOrganogramHandler(new FakeStore(), Clock); var position = Position();
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(Save(position with { Id = Guid.Empty }), default));
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(Save(position, position), default));
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(Save(position with { Title = "x" }), default));
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(Save(position with { Department = new('x', 101) }), default));
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(Save(position with { Notes = new('x', 501) }), default));
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(Save(position with { SortOrder = -1 }), default));
        await Assert.ThrowsAsync<FinanceInputException>(() => handler.Handle(Save(Enumerable.Range(0, 501).Select(_ => Position()).ToArray()), default));
    }

    [Fact]
    public async Task Read_uses_minimal_staff_contract_and_respects_manage_capability()
    {
        var store = new FakeStore(); store.Staff.Add(Staff());
        var readOnly = await new GetOrganogramHandler(store).Handle(new(false), default);
        Assert.False(readOnly.CanManage);
        var json = JsonSerializer.Serialize(readOnly).ToLowerInvariant();
        foreach (var forbidden in new[] { "rate", "salary", "phone", "paymenttype", "payroll" }) Assert.DoesNotContain(forbidden, json);
        var propertyNames = typeof(OrgStaffReference).GetProperties().Select(item => item.Name).ToArray();
        Assert.Equal(["Id", "StaffNo", "FullName", "StaffType", "Designation", "IsActive"], propertyNames);
    }

    [Fact]
    public void Ef_model_uses_a_global_concurrency_token_and_restricts_parent_and_staff_removal()
    {
        using var db = new AccountsDbContext(new DbContextOptionsBuilder<AccountsDbContext>().UseNpgsql("Host=localhost;Database=unused;Username=unused;Password=unused").Options);
        var state = db.Model.FindEntityType(typeof(OrgChartState))!;
        Assert.True(state.FindProperty(nameof(OrgChartState.Revision))!.IsConcurrencyToken);
        var position = db.Model.FindEntityType(typeof(OrgPosition))!;
        Assert.All(position.GetForeignKeys(), fk => Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior));
        Assert.Contains(position.GetForeignKeys(), fk => fk.PrincipalEntityType.ClrType == typeof(OrgPosition));
        Assert.Contains(position.GetForeignKeys(), fk => fk.PrincipalEntityType.ClrType == typeof(StaffMember));
        var change = db.Model.FindEntityType(typeof(OrgChartChange))!;
        Assert.Contains(change.GetIndexes(), index => index.IsUnique && index.Properties.Single().Name == nameof(OrgChartChange.RequestId));
        Assert.Contains(change.GetIndexes(), index => index.IsUnique && index.Properties.Single().Name == nameof(OrgChartChange.Revision));
    }

    private sealed class FixedClock : TimeProvider { public override DateTimeOffset GetUtcNow() => Now; }
    private sealed class FakeStore : IOrganogramStore
    {
        public OrgChartState State { get; } = new();
        public List<OrgPosition> Positions { get; } = [];
        public List<OrgStaffReference> Staff { get; } = [];
        public List<OrgChartChange> Changes { get; } = [];
        public List<OrgChartChange> PendingChanges { get; } = [];
        public Action? BeforeSave { get; set; }
        public int Saves { get; private set; }
        public int Clears { get; private set; }
        public Task<OrgChartDto> ReadAsync(bool canManage, CancellationToken ct) => Task.FromResult(new OrgChartDto(State.Revision,
            Positions.Select(OrganogramRules.Position).ToArray(), Staff, State.UpdatedAt, State.UpdatedByName, canManage));
        public Task<OrgChartChange?> ChangeByRequestAsync(Guid requestId, CancellationToken ct) => Task.FromResult(Changes.SingleOrDefault(item => item.RequestId == requestId));
        public Task<OrgChartState> StateForUpdateAsync(CancellationToken ct) => Task.FromResult(State);
        public Task<IReadOnlyList<OrgPosition>> PositionsForUpdateAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<OrgPosition>>(Positions);
        public Task<IReadOnlyList<OrgStaffReference>> StaffAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<OrgStaffReference>>(Staff);
        public Task AddPositionAsync(OrgPosition position, CancellationToken ct) { Positions.Add(position); return Task.CompletedTask; }
        public Task AddChangeAsync(OrgChartChange change, CancellationToken ct) { PendingChanges.Add(change); return Task.CompletedTask; }
        public Task SaveAsync(CancellationToken ct) { BeforeSave?.Invoke(); Saves++; Changes.AddRange(PendingChanges); PendingChanges.Clear(); return Task.CompletedTask; }
        public void ClearChanges() { Clears++; PendingChanges.Clear(); }
    }
}
