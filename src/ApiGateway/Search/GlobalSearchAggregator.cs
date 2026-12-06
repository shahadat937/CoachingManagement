using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Coaching.BuildingBlocks.Security;

namespace Coaching.ApiGateway.Search;

public sealed record SearchMatch(string Id, string Type, string Title, string? Subtitle, int? ClassLevel = null);
public sealed record SearchGroup(string Key, IReadOnlyList<SearchMatch> Items);
public sealed record GlobalSearchResponse(string Query, IReadOnlyList<SearchGroup> Groups, IReadOnlyList<string> UnavailableSources);

/// <summary>Queries each record owner with the caller's current session; never joins service databases.</summary>
public sealed class GlobalSearchAggregator(IHttpClientFactory clients, IConfiguration configuration)
{
    public const string ClientName = "WorkspaceSearch";
    private static readonly Source[] ManagementSources =
    [
        new("students", "Students", "students", "api/students/search", ["students.view"], ["student"]),
        new("employees", "Accounts", "accounts", "api/staff/search", ["employees.view", "payroll.view"], ["employee"]),
        new("invoices", "Accounts", "accounts", "api/fee-invoices/search", ["fee-collections.view"], ["invoice"]),
        new("academics", "Academic", "academic", "api/academic/search", ["academics.view"], ["class", "batch", "subject"]),
        new("exams", "Exams", "exams", "api/exams/search", ["exams.view"], ["exam"]),
        new("users", "Identity", "identity", "api/users/search", ["user-accounts.view"], ["user"]),
    ];
    private static readonly Source OwnStudent = new("portal", "Students", "students", "api/students/me/search", ["student-portal.view"], ["own-student"]);

    public async Task<GlobalSearchResponse> SearchAsync(ClaimsPrincipal user, string authorization, string query, int limit, CancellationToken ct = default)
    {
        if (user.Identity?.IsAuthenticated != true || !AuthenticationHeaderValue.TryParse(authorization, out var bearer)
            || !bearer.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(bearer.Parameter))
            throw new UnauthorizedAccessException();
        IEnumerable<Source> candidates = user.BaseRole() == AppRoles.Student ? [OwnStudent] : ManagementSources;
        var permitted = candidates.Where(source => source.Permissions.Any(user.HasPermission)).ToArray();
        var responses = await Task.WhenAll(permitted.Select(source => QueryAsync(source, bearer, query, limit, ct)));
        return new(query,
            responses.Where(result => result.Items.Count > 0).Select(result => new SearchGroup(result.Key, result.Items)).ToArray(),
            responses.Where(result => result.Unavailable).Select(result => result.Key).ToArray());
    }

    private async Task<SourceResult> QueryAsync(Source source, AuthenticationHeaderValue bearer, string query, int limit, CancellationToken ct)
    {
        // ResponseHeadersRead ends HttpClient's timeout when headers arrive. Keep
        // the same deadline through deserialization so a stalled body is bounded.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var baseAddress = configuration[$"ServiceUrls:{source.Service}"]
                ?? configuration[$"ReverseProxy:Clusters:{source.Cluster}:Destinations:d1:Address"];
            if (string.IsNullOrWhiteSpace(baseAddress))
                throw new InvalidOperationException($"Configure the {source.Service} search service address.");
            if (!Uri.TryCreate(baseAddress.TrimEnd('/') + "/", UriKind.Absolute, out var root)
                || root.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(root.UserInfo))
                throw new InvalidOperationException($"The {source.Service} search service address is invalid.");
            using var request = new HttpRequestMessage(HttpMethod.Get,
                new Uri(root, source.Path + "?q=" + Uri.EscapeDataString(query) + "&limit=" + limit));
            request.Headers.Authorization = bearer;
            using var response = await clients.CreateClient(ClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return new(source.Key, [], false); // A concurrent permission revocation must reveal no records or counts.
            if (!response.IsSuccessStatusCode) return new(source.Key, [], true);
            var matches = await response.Content.ReadFromJsonAsync<SearchMatch[]>(cancellationToken: deadline.Token);
            if (matches is null) return new(source.Key, [], true);
            var safe = matches.Where(item => ValidMatch(item, source)).DistinctBy(item => (item.Type, item.Id)).Take(limit).ToArray();
            return new(source.Key, safe, false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new(source.Key, [], true); }
        catch (HttpRequestException) { return new(source.Key, [], true); }
        catch (JsonException) { return new(source.Key, [], true); }
        catch (NotSupportedException) { return new(source.Key, [], true); }
        catch (InvalidOperationException) { return new(source.Key, [], true); }
    }

    private static bool ValidMatch(SearchMatch? match, Source source)
    {
        if (match is null || !source.Types.Contains(match.Type, StringComparer.Ordinal)
            || string.IsNullOrWhiteSpace(match.Title) || match.Title.Length > 256 || match.Subtitle?.Length > 512) return false;
        if (match.Type == "class")
            return int.TryParse(match.Id, out var level) && level > 0 && match.ClassLevel == level;
        return Guid.TryParse(match.Id, out var id) && id != Guid.Empty
            && (match.Type is not ("batch" or "subject") || match.ClassLevel is > 0);
    }

    private sealed record Source(string Key, string Service, string Cluster, string Path, string[] Permissions, string[] Types);
    private sealed record SourceResult(string Key, IReadOnlyList<SearchMatch> Items, bool Unavailable);
}
