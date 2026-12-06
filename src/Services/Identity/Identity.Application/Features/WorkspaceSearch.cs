using MediatR;

namespace Coaching.Identity.Application.Features;

public sealed record DirectorySearchMatch(string Id, string Type, string Title, string? Subtitle, int? ClassLevel = null);

public interface IWorkspaceSearchStore
{
    Task<IReadOnlyList<DirectorySearchMatch>> UsersAsync(string search, int limit, CancellationToken ct);
}

public sealed record SearchUsersDirectoryQuery(string? Q, int Limit = 5) : IRequest<IReadOnlyList<DirectorySearchMatch>>;
public sealed class SearchUsersDirectoryHandler(IWorkspaceSearchStore store) : IRequestHandler<SearchUsersDirectoryQuery, IReadOnlyList<DirectorySearchMatch>>
{
    public Task<IReadOnlyList<DirectorySearchMatch>> Handle(SearchUsersDirectoryQuery request, CancellationToken ct)
    {
        var search = WorkspaceSearchInput.Normalize(request.Q, request.Limit);
        return store.UsersAsync(search, request.Limit, ct);
    }
}

public sealed record GetDirectoryUserQuery(Guid Id) : IRequest<AppUserResponse?>;
public sealed class GetDirectoryUserHandler(IAppUserStore users) : IRequestHandler<GetDirectoryUserQuery, AppUserResponse?>
{
    public async Task<AppUserResponse?> Handle(GetDirectoryUserQuery request, CancellationToken ct)
    {
        var user = request.Id == Guid.Empty ? null : await users.GetByIdAsync(request.Id, ct);
        return user is null ? null : AppUserResponse.From(user);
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

