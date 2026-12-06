using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Coaching.ApiGateway.Search;
using Coaching.BuildingBlocks.Security;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Coaching.Search.Tests;

public sealed class GlobalSearchTests
{
    private const string StudentId = "ae400000-0000-4000-8000-000000000001";

    [Fact]
    public async Task Fanout_calls_only_permitted_sources_and_forwards_the_bearer_token()
    {
        var factory = new TestClients(request => Matches(new SearchMatch(StudentId, "student", "Amina Rahman", "DEMO-ST-0001")));
        var result = await Search(factory).SearchAsync(User(AppRoles.Staff, "students.view"), "Bearer current-session", "DEMO-ST-0001", 5);
        var call = Assert.Single(factory.Requests);
        Assert.Equal("Bearer current-session", call.Authorization);
        Assert.Equal("/api/students/search?q=DEMO-ST-0001&limit=5", call.Uri.PathAndQuery);
        Assert.Equal("students", Assert.Single(result.Groups).Key);
    }

    [Fact]
    public async Task Student_account_types_only_search_the_verified_own_profile_endpoint()
    {
        var factory = new TestClients(_ => Matches(new SearchMatch(StudentId, "own-student", "Amina", "QA-ST-01")));
        var user = User(AppRoles.Student, "student-portal.view", "students.view", "fee-collections.view");
        var result = await Search(factory).SearchAsync(user, "Bearer student-session", "Amina", 5);
        Assert.Equal("/api/students/me/search", Assert.Single(factory.Requests).Uri.AbsolutePath);
        Assert.Equal("portal", Assert.Single(result.Groups).Key);
    }

    [Fact]
    public async Task Empty_permissions_never_contact_downstream_services()
    {
        var factory = new TestClients(_ => throw new InvalidOperationException("Must not query any records."));
        var result = await Search(factory).SearchAsync(User(AppRoles.Guardian), "Bearer current-session", "learner", 5);
        Assert.Empty(factory.Requests); Assert.Empty(result.Groups); Assert.Empty(result.UnavailableSources);
    }

    [Fact]
    public async Task One_unavailable_service_does_not_discard_other_authorized_results()
    {
        var factory = new TestClients(request => request.RequestUri!.Host == "students.test"
            ? new(HttpStatusCode.ServiceUnavailable)
            : Matches(new SearchMatch(StudentId, "invoice", "INV-0001", "Test invoice")));
        var result = await Search(factory).SearchAsync(User(AppRoles.Staff, "students.view", "fee-collections.view"), "Bearer session", "test", 5);
        Assert.Equal("invoices", Assert.Single(result.Groups).Key);
        Assert.Equal(new[] { "students" }, result.UnavailableSources);
    }

    [Fact]
    public async Task A_source_permission_revoked_during_search_reveals_no_group_or_count()
    {
        var factory = new TestClients(_ => new(HttpStatusCode.Forbidden));
        var result = await Search(factory).SearchAsync(User(AppRoles.Staff, "students.view"), "Bearer session", "test", 5);
        Assert.Empty(result.Groups); Assert.Empty(result.UnavailableSources);
    }

    [Fact]
    public async Task Results_cannot_smuggle_another_record_type_an_invalid_id_or_duplicate()
    {
        var valid = new SearchMatch(StudentId, "student", "Amina", "ST-01");
        var factory = new TestClients(_ => Matches(valid, valid,
            new("https://other.example", "student", "Invalid", null),
            new(StudentId, "user", "Wrong module", null),
            new(Guid.NewGuid().ToString(), "student", "Second", null)));
        var result = await Search(factory).SearchAsync(User(AppRoles.Teacher, "students.view"), "Bearer session", "test", 1);
        Assert.Equal(valid, Assert.Single(Assert.Single(result.Groups).Items));
    }

    [Fact]
    public async Task Escapes_query_parameters_and_treats_non_json_responses_as_unavailable()
    {
        var factory = new TestClients(_ => new(HttpStatusCode.OK) { Content = new StringContent("<html>not a record list</html>") });
        var result = await Search(factory).SearchAsync(User(AppRoles.Teacher, "students.view"), "Bearer session", "A&B #1", 5);
        Assert.Contains("q=A%26B%20%231", Assert.Single(factory.Requests).Uri.OriginalString);
        Assert.Equal(new[] { "students" }, result.UnavailableSources);
    }

    [Fact]
    public async Task Anonymous_callers_are_rejected_before_any_source_is_contacted()
    {
        var factory = new TestClients(_ => Matches());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Search(factory).SearchAsync(new ClaimsPrincipal(), "", "test", 5));
        Assert.Empty(factory.Requests);
    }

    private static ClaimsPrincipal User(string baseRole, params string[] permissions)
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(JwtClaimTypes.Role, "CustomRole")], "test"));
        user.SetCurrentAccess(baseRole, permissions);
        return user;
    }

    private static GlobalSearchAggregator Search(TestClients clients) => new(clients,
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ServiceUrls:Students"] = "http://students.test/", ["ServiceUrls:Accounts"] = "http://accounts.test/",
            ["ServiceUrls:Academic"] = "http://academic.test/", ["ServiceUrls:Exams"] = "http://exams.test/",
            ["ServiceUrls:Identity"] = "http://identity.test/",
        }).Build());
    private static HttpResponseMessage Matches(params SearchMatch[] matches) => new(HttpStatusCode.OK) { Content = JsonContent.Create(matches) };

    private sealed class TestClients(Func<HttpRequestMessage, HttpResponseMessage> respond) : IHttpClientFactory
    {
        public ConcurrentQueue<(Uri Uri, string? Authorization)> Requests { get; } = new();
        public HttpClient CreateClient(string name) => new(new Handler(request =>
        {
            Requests.Enqueue((request.RequestUri!, request.Headers.Authorization?.ToString()));
            return respond(request);
        }));
        private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(respond(request));
        }
    }
}
