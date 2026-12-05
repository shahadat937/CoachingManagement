using Coaching.BuildingBlocks;

namespace Coaching.Accounts.Domain;

public sealed class OrgChartState
{
    public static readonly Guid SingletonId = Guid.Parse("0a6a0000-0000-4000-8000-000000000001");
    public Guid Id { get; set; } = SingletonId;
    public int Revision { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public Guid? UpdatedById { get; set; }
    public string? UpdatedByName { get; set; }
}

public sealed class OrgPosition : Entity
{
    public OrgPosition() { }
    public OrgPosition(Guid id) { Id = id; }
    public string Title { get; set; } = string.Empty;
    public string? Department { get; set; }
    public Guid? ParentId { get; set; }
    public Guid? StaffId { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
}

/// <summary>An immutable acknowledgement of one whole-chart save.</summary>
public sealed class OrgChartChange : Entity
{
    public Guid RequestId { get; set; }
    public int Revision { get; set; }
    public string PayloadHash { get; set; } = string.Empty;
    public Guid CreatedById { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
}
