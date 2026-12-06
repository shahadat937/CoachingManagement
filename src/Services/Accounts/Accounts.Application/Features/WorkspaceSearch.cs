using MediatR;

namespace Coaching.Accounts.Application.Features;

public sealed record DirectorySearchMatch(string Id, string Type, string Title, string? Subtitle, int? ClassLevel = null);

public interface IWorkspaceSearchStore
{
    Task<IReadOnlyList<DirectorySearchMatch>> EmployeesAsync(string search, int limit, CancellationToken ct);
    Task<IReadOnlyList<DirectorySearchMatch>> InvoicesAsync(string search, int limit, CancellationToken ct);
}

public sealed record SearchEmployeesDirectoryQuery(string? Q, int Limit = 5) : IRequest<IReadOnlyList<DirectorySearchMatch>>;
public sealed class SearchEmployeesDirectoryHandler(IWorkspaceSearchStore store) : IRequestHandler<SearchEmployeesDirectoryQuery, IReadOnlyList<DirectorySearchMatch>>
{
    public Task<IReadOnlyList<DirectorySearchMatch>> Handle(SearchEmployeesDirectoryQuery request, CancellationToken ct)
    {
        var search = WorkspaceSearchInput.Normalize(request.Q, request.Limit);
        return store.EmployeesAsync(search, request.Limit, ct);
    }
}

public sealed record SearchInvoicesDirectoryQuery(string? Q, int Limit = 5) : IRequest<IReadOnlyList<DirectorySearchMatch>>;
public sealed class SearchInvoicesDirectoryHandler(IWorkspaceSearchStore store) : IRequestHandler<SearchInvoicesDirectoryQuery, IReadOnlyList<DirectorySearchMatch>>
{
    public Task<IReadOnlyList<DirectorySearchMatch>> Handle(SearchInvoicesDirectoryQuery request, CancellationToken ct)
    {
        var search = WorkspaceSearchInput.Normalize(request.Q, request.Limit);
        return store.InvoicesAsync(search, request.Limit, ct);
    }
}

public static class WorkspaceSearchInput
{
    public static string Normalize(string? query, int limit)
    {
        var value = query?.Trim();
        if (value is null || value.Length is < 2 or > 100)
            throw new ArgumentException("Search must contain 2 to 100 characters.", nameof(query));
        if (limit is < 1 or > 5) throw new ArgumentException("Search limit must be between 1 and 5.", nameof(limit));
        return value;
    }
    public static string Literal(string value) => value.Replace("!", "!!").Replace("%", "!%").Replace("_", "!_");
}

