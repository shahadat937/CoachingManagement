using Coaching.BuildingBlocks.Contracts;

namespace Coaching.Identity.Application;

public sealed record AuditLogItem(Guid Id, string Service, string Module, string EntityType, string RecordId,
    string? Reference, string Action, DateTimeOffset OccurredAt, Guid? ActorId, string ActorName,
    string? ActorRole, string CorrelationId);
public sealed record AuditLogDetail(Guid Id, string Service, string Module, string EntityType, string RecordId,
    string? Reference, string Action, DateTimeOffset OccurredAt, Guid? ActorId, string ActorName,
    string? ActorRole, string CorrelationId, IReadOnlyList<AuditFieldChange> Changes);
public sealed record AuditLogPage(IReadOnlyList<AuditLogItem> Items, int TotalCount, int Page, int PageSize, int TotalPages);
public sealed record AuditLogQuery(int Page = 1, int PageSize = 20, DateOnly? From = null, DateOnly? To = null,
    string? Module = null, string? Action = null, string? Search = null, Guid? ActorId = null);

public interface IAuditLogStore
{
    Task<AuditLogPage> ListAsync(AuditLogQuery query, CancellationToken ct);
    Task<AuditLogDetail?> FindAsync(Guid id, CancellationToken ct);
}

public static class AuditLogInput
{
    public static readonly IReadOnlyList<string> Actions = Array.AsReadOnly(new[] { "Create", "Update", "Delete", "Activate", "Deactivate" });

    public static AuditLogQuery Validate(AuditLogQuery query)
    {
        if (query.Page is < 1 or > 100_000) throw new ArgumentException("Page must be between 1 and 100000.");
        if (query.PageSize is < 1 or > 100) throw new ArgumentException("Page size must be between 1 and 100.");
        if (query.From > query.To) throw new ArgumentException("The start date must be on or before the end date.");
        if (query.To == DateOnly.MaxValue) throw new ArgumentException("The end date must be before 9999-12-31.");
        if (query.From == DateOnly.MinValue || query.To == DateOnly.MinValue) throw new ArgumentException("Choose dates after 0001-01-01.");
        if (query.ActorId == Guid.Empty) throw new ArgumentException("Choose a valid actor identifier.");
        var module = Normalize(query.Module, 64, "module");
        var action = Normalize(query.Action, 16, "action");
        var search = Normalize(query.Search, 200, "search");
        if (action is not null && !Actions.Contains(action, StringComparer.Ordinal))
            throw new ArgumentException("Choose Create, Update, Delete, Activate, or Deactivate.");
        return query with { Module = module, Action = action, Search = search };
    }

    private static string? Normalize(string? value, int maximum, string field)
    {
        value = value?.Trim();
        if (string.IsNullOrEmpty(value)) return null;
        if (value.Length > maximum || value.Any(char.IsControl)) throw new ArgumentException($"Use a valid {field} of at most {maximum} characters.");
        return value;
    }
}
