using MediatR;

namespace Coaching.Exams.Application.Features;

public sealed record DirectorySearchMatch(string Id, string Type, string Title, string? Subtitle, int? ClassLevel = null);

public interface IWorkspaceSearchStore
{
    Task<IReadOnlyList<DirectorySearchMatch>> ExamsAsync(string search, int limit, CancellationToken ct);
}

public sealed record SearchExamsDirectoryQuery(string? Q, int Limit = 5) : IRequest<IReadOnlyList<DirectorySearchMatch>>;
public sealed class SearchExamsDirectoryHandler(IWorkspaceSearchStore store) : IRequestHandler<SearchExamsDirectoryQuery, IReadOnlyList<DirectorySearchMatch>>
{
    public Task<IReadOnlyList<DirectorySearchMatch>> Handle(SearchExamsDirectoryQuery request, CancellationToken ct)
    {
        var search = WorkspaceSearchInput.Normalize(request.Q, request.Limit);
        return store.ExamsAsync(search, request.Limit, ct);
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

