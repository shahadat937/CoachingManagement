using Coaching.Accounts.Application.Features;
using Coaching.Accounts.Domain;
using Xunit;

namespace Coaching.Accounts.Tests;

public sealed class OrganogramAccessTests
{
    private static readonly Guid Id = Guid.Parse("bc0ee000-0000-4000-8000-000000000001");
    private static OrgPosition Position() => new(Id) { Title = "Principal", SortOrder = 0, IsActive = true };
    private static OrgPositionInput Input() => new(Id, "Principal", null, null, null, 0, true, null);
    private static OrgChartActor Actor(bool create = false, bool edit = false, bool status = false) =>
        new(Guid.NewGuid(), "Access tester", create, edit, status);

    [Fact]
    public void Create_permission_does_not_allow_changing_existing_positions()
    {
        Assert.Throws<OrganogramAccessException>(() => OrganogramRules.ValidateAccess(
            [Input() with { Title = "Changed" }], [Position()], Actor(create: true)));
        OrganogramRules.ValidateAccess([Input(), Input() with { Id = Guid.NewGuid() }], [Position()], Actor(create: true));
    }

    [Fact]
    public void Editing_and_archiving_require_independent_permissions()
    {
        Assert.Throws<OrganogramAccessException>(() => OrganogramRules.ValidateAccess(
            [Input() with { IsActive = false }], [Position()], Actor(edit: true)));
        Assert.Throws<OrganogramAccessException>(() => OrganogramRules.ValidateAccess(
            [Input() with { Department = "Changed" }], [Position()], Actor(status: true)));
        OrganogramRules.ValidateAccess([Input() with { IsActive = false }], [Position()], Actor(status: true));
        OrganogramRules.ValidateAccess([Input() with { Department = "Changed" }], [Position()], Actor(edit: true));
    }

    [Fact]
    public void View_only_actor_cannot_smuggle_new_positions_into_bulk_save() =>
        Assert.Throws<OrganogramAccessException>(() => OrganogramRules.ValidateAccess([Input()], [], Actor()));
}
