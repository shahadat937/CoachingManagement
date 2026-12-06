using MediatR;

namespace Coaching.Academic.Application.Features;

public sealed record DirectorySearchMatch(string Id, string Type, string Title, string? Subtitle, int? ClassLevel = null);

public interface IWorkspaceSearchStore
{
    Task<IReadOnlyList<DirectorySearchMatch>> AcademicsAsync(string search, int limit, CancellationToken ct);
}

public sealed record SearchAcademicDirectoryQuery(string? Q, int Limit = 5) : IRequest<IReadOnlyList<DirectorySearchMatch>>;
public sealed class SearchAcademicDirectoryHandler(IWorkspaceSearchStore store) : IRequestHandler<SearchAcademicDirectoryQuery, IReadOnlyList<DirectorySearchMatch>>
{
    public Task<IReadOnlyList<DirectorySearchMatch>> Handle(SearchAcademicDirectoryQuery request, CancellationToken ct)
    {
        var search = WorkspaceSearchInput.Normalize(request.Q, request.Limit);
        return store.AcademicsAsync(search, request.Limit, ct);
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

