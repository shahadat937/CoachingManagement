using System.Net;
using System.Text;
using Coaching.Accounts.Application.Features;
using Coaching.Accounts.Infrastructure.Integration;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Coaching.Accounts.Tests;

public sealed class FinanceStudentDirectoryTests
{
    private static readonly Guid StudentId = Guid.Parse("a12fed39-8587-459a-a04f-6b3e5db8ab66");
    private static readonly string StudentJson = $$"""{"id":"{{StudentId}}","studentNo":"DEMO-ST-0001","fullName":"Amina Rahman","classLevel":14,"batchId":null,"batchName":null}""";

    [Fact]
    public async Task Search_encodes_the_query_and_forwards_the_callers_token_to_the_minimal_endpoint()
    {
        var handler = new LookupHandler($"[{StudentJson}]");
        var students = await Directory(handler).SearchAsync("DEMO-ST & 01", CancellationToken.None);

        Assert.Equal(StudentId, Assert.Single(students).Id);
        Assert.Equal("students.test", handler.Uri!.Host);
        Assert.Equal("/api/students/finance-lookup", handler.Uri.AbsolutePath);
        Assert.Contains("search=DEMO-ST%20%26%2001", handler.Uri.Query);
        Assert.Equal("Bearer finance-test-token", handler.Authorization);
    }

    [Fact]
    public async Task Get_resolves_the_requested_student_and_returns_no_contact_or_device_details()
    {
        var handler = new LookupHandler(StudentJson);
        var student = await Directory(handler).GetAsync(StudentId, CancellationToken.None);

        Assert.Equal(StudentId, student!.Id);
        Assert.Equal(14, student.ClassLevel);
        Assert.Equal($"/api/students/finance-lookup/{StudentId:D}", handler.Uri!.AbsolutePath);
        Assert.Equal(["BatchId", "BatchName", "ClassLevel", "FullName", "Id", "StudentNo"],
            student.GetType().GetProperties().Select(property => property.Name).Order().ToArray());
    }

    [Fact]
    public async Task Missing_or_inactive_student_is_not_available_for_a_new_invoice()
    {
        var handler = new LookupHandler("", HttpStatusCode.NotFound);
        Assert.Null(await Directory(handler).GetAsync(StudentId, CancellationToken.None));
    }

    [Fact]
    public async Task Get_rejects_a_different_students_identity_in_an_upstream_response()
    {
        var handler = new LookupHandler(StudentJson);
        await Assert.ThrowsAsync<FinanceDependencyException>(() =>
            Directory(handler).GetAsync(Guid.NewGuid(), CancellationToken.None));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("[{\"id\":\"00000000-0000-0000-0000-000000000000\"}]")]
    [InlineData("not-json")]
    public async Task Search_rejects_incomplete_or_malformed_upstream_data(string response)
    {
        await Assert.ThrowsAsync<FinanceDependencyException>(() =>
            Directory(new LookupHandler(response)).SearchAsync("DEMO-ST", CancellationToken.None));
    }

    [Fact]
    public async Task Search_rejects_duplicate_student_ids_instead_of_presenting_ambiguous_results()
    {
        await Assert.ThrowsAsync<FinanceDependencyException>(() =>
            Directory(new LookupHandler($"[{StudentJson},{StudentJson}]"))
                .SearchAsync("DEMO-ST", CancellationToken.None));
    }

    [Fact]
    public async Task Search_rejects_upstream_responses_over_the_lookup_limit()
    {
        var json = "[" + string.Join(',', Enumerable.Range(0, 21).Select(_ =>
            StudentJson.Replace(StudentId.ToString(), Guid.NewGuid().ToString()))) + "]";
        await Assert.ThrowsAsync<FinanceDependencyException>(() =>
            Directory(new LookupHandler(json)).SearchAsync("DEMO-ST", CancellationToken.None));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task Search_reports_upstream_failures_as_dependency_errors(HttpStatusCode status)
    {
        await Assert.ThrowsAsync<FinanceDependencyException>(() =>
            Directory(new LookupHandler("[]", status)).SearchAsync("DEMO-ST", CancellationToken.None));
    }

    [Fact]
    public async Task Directory_does_not_make_unauthenticated_internal_requests()
    {
        var handler = new LookupHandler("[]");
        await Assert.ThrowsAsync<FinanceDependencyException>(() =>
            Directory(handler, signedIn: false).SearchAsync("DEMO-ST", CancellationToken.None));
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Upstream_timeout_is_reported_as_a_dependency_error()
    {
        var handler = new LookupHandler("[]") { Failure = new TaskCanceledException("Upstream timeout") };
        await Assert.ThrowsAsync<FinanceDependencyException>(() =>
            Directory(handler).SearchAsync("DEMO-ST", CancellationToken.None));
    }

    [Fact]
    public async Task Caller_cancellation_is_not_changed_into_an_upstream_failure()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var handler = new LookupHandler("[]") { Failure = new OperationCanceledException(cancellation.Token) };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Directory(handler).SearchAsync("DEMO-ST", cancellation.Token));
    }

    private static HttpFinanceStudentDirectory Directory(LookupHandler handler, bool signedIn = true)
    {
        var context = new DefaultHttpContext();
        if (signedIn) context.Request.Headers.Authorization = "Bearer finance-test-token";
        return new HttpFinanceStudentDirectory(new LookupClientFactory(handler),
            new HttpContextAccessor { HttpContext = context });
    }

    private sealed class LookupClientFactory(LookupHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            Assert.Equal(HttpFinanceStudentDirectory.ClientName, name);
            return new HttpClient(handler, disposeHandler: false) { BaseAddress = new Uri("https://students.test/") };
        }
    }

    private sealed class LookupHandler(string json, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public Uri? Uri { get; private set; }
        public string? Authorization { get; private set; }
        public int Calls { get; private set; }
        public Exception? Failure { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Uri = request.RequestUri;
            Authorization = request.Headers.Authorization?.ToString();
            if (Failure is not null) return Task.FromException<HttpResponseMessage>(Failure);
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        }
    }
}
