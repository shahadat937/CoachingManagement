using System.Net;
using System.Text;
using Coaching.Accounts.Application.Features;
using Coaching.Accounts.Infrastructure.Integration;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Coaching.Accounts.Tests;

public sealed class TeacherClassAcademicDirectoryTests
{
    private const string ValidJson = """{"classes":[{"classLevel":14,"name":"Nursery"}],"batches":[{"id":"48516bd5-56a2-4bf8-906b-e73d5501cfe2","classLevel":14,"name":"Morning","coordinatorUserId":"52c726c1-1739-4c2d-b89b-f6a97c264bd1"}],"subjects":[{"id":"c1068717-2896-4207-8a60-b7e42b76453d","classLevel":14,"name":"Early literacy"}]}""";

    [Fact]
    public async Task Uses_the_callers_bearer_and_preserves_canonical_custom_class_and_coordinator_ids()
    {
        var handler = new Handler(ValidJson);
        var options = await Directory(handler).GetOptionsAsync(CancellationToken.None);
        Assert.Equal("Nursery", Assert.Single(options.Classes).Name);
        Assert.Equal(Guid.Parse("52c726c1-1739-4c2d-b89b-f6a97c264bd1"), Assert.Single(options.Batches).CoordinatorUserId);
        Assert.Equal("Early literacy", Assert.Single(options.Subjects).Name);
        Assert.Equal("/api/academic/teacher-class-options", handler.Uri!.AbsolutePath);
        Assert.Equal("Bearer teacher-register-test-token", handler.Authorization);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("not-json")]
    [InlineData("{\"classes\":[null],\"batches\":[],\"subjects\":[]}")]
    [InlineData("{\"classes\":[],\"batches\":[null],\"subjects\":[]}")]
    [InlineData("{\"classes\":[],\"batches\":[],\"subjects\":[null]}")]
    public async Task Rejects_incomplete_or_malformed_academic_data(string json)
    {
        await Assert.ThrowsAsync<FinanceDependencyException>(() => Directory(new Handler(json)).GetOptionsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Rejects_a_subject_from_an_unknown_class()
    {
        var json = ValidJson.Replace("\"classLevel\":14,\"name\":\"Early literacy\"", "\"classLevel\":99,\"name\":\"Early literacy\"");
        await Assert.ThrowsAsync<FinanceDependencyException>(() => Directory(new Handler(json)).GetOptionsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Rejects_an_empty_coordinator_identity_instead_of_granting_an_ambiguous_scope()
    {
        var json = ValidJson.Replace("52c726c1-1739-4c2d-b89b-f6a97c264bd1", Guid.Empty.ToString());
        await Assert.ThrowsAsync<FinanceDependencyException>(() => Directory(new Handler(json)).GetOptionsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Allows_an_unassigned_coordinator_without_fabricating_access()
    {
        var json = ValidJson.Replace("\"52c726c1-1739-4c2d-b89b-f6a97c264bd1\"", "null");
        var options = await Directory(new Handler(json)).GetOptionsAsync(CancellationToken.None);
        Assert.Null(Assert.Single(options.Batches).CoordinatorUserId);
    }

    [Fact]
    public async Task Allows_an_empty_academic_setup()
    {
        var options = await Directory(new Handler("""{"classes":[],"batches":[],"subjects":[]}""")).GetOptionsAsync(CancellationToken.None);
        Assert.Empty(options.Classes); Assert.Empty(options.Batches); Assert.Empty(options.Subjects);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Upstream_failures_surface_as_dependency_errors(HttpStatusCode status)
    {
        await Assert.ThrowsAsync<FinanceDependencyException>(() => Directory(new Handler(ValidJson, status)).GetOptionsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Missing_bearer_prevents_internal_requests()
    {
        var handler = new Handler(ValidJson);
        await Assert.ThrowsAsync<FinanceDependencyException>(() => Directory(handler, signedIn: false).GetOptionsAsync(CancellationToken.None));
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Timeout_is_distinct_from_caller_cancellation()
    {
        var timeout = new Handler(ValidJson) { Failure = new TaskCanceledException("Timeout") };
        await Assert.ThrowsAsync<FinanceDependencyException>(() => Directory(timeout).GetOptionsAsync(CancellationToken.None));
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        var caller = new Handler(ValidJson) { Failure = new OperationCanceledException(cancellation.Token) };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Directory(caller).GetOptionsAsync(cancellation.Token));
    }

    private static HttpTeacherClassAcademicDirectory Directory(Handler handler, bool signedIn = true)
    {
        var context = new DefaultHttpContext();
        if (signedIn) context.Request.Headers.Authorization = "Bearer teacher-register-test-token";
        return new HttpTeacherClassAcademicDirectory(new Factory(handler), new HttpContextAccessor { HttpContext = context });
    }
    private sealed class Factory(Handler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            Assert.Equal(HttpTeacherAcademicDirectory.ClientName, name);
            return new HttpClient(handler, disposeHandler: false) { BaseAddress = new Uri("https://academic.test/") };
        }
    }
    private sealed class Handler(string json, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public Uri? Uri { get; private set; }
        public string? Authorization { get; private set; }
        public int Calls { get; private set; }
        public Exception? Failure { get; init; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++; Uri = request.RequestUri; Authorization = request.Headers.Authorization?.ToString();
            return Failure is not null ? Task.FromException<HttpResponseMessage>(Failure)
                : Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }
}
