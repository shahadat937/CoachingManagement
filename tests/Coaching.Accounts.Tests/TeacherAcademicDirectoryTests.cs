using System.Net;
using System.Text;
using Coaching.Accounts.Application.Features;
using Coaching.Accounts.Infrastructure.Integration;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Coaching.Accounts.Tests;

public sealed class TeacherAcademicDirectoryTests
{
    private const string BatchId = "48516bd5-56a2-4bf8-906b-e73d5501cfe2";
    private const string ValidJson = """{"classes":[{"classLevel":14,"name":"Nursery"}],"batches":[{"id":"48516bd5-56a2-4bf8-906b-e73d5501cfe2","classLevel":14,"name":"Morning"}]}""";

    [Fact]
    public async Task Options_preserve_custom_class_names_and_forward_the_current_bearer_to_the_scoped_endpoint()
    {
        var handler = new OptionsHandler(ValidJson);
        var options = await Directory(handler).GetOptionsAsync(CancellationToken.None);
        Assert.Equal("Nursery", Assert.Single(options.Classes).Name);
        Assert.Equal(Guid.Parse(BatchId), Assert.Single(options.Batches).Id);
        Assert.Equal("/api/academic/teaching-options", handler.Uri!.AbsolutePath);
        Assert.Equal("academic.test", handler.Uri.Host);
        Assert.Equal("Bearer teacher-assignments-test-token", handler.Authorization);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Empty_academic_setup_is_a_valid_empty_choice_list()
    {
        var options = await Directory(new OptionsHandler("""{"classes":[],"batches":[]}"""))
            .GetOptionsAsync(CancellationToken.None);
        Assert.Empty(options.Classes);
        Assert.Empty(options.Batches);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("not-json")]
    [InlineData("{\"classes\":[null],\"batches\":[]}")]
    [InlineData("{\"classes\":[],\"batches\":[null]}")]
    [InlineData("{\"classes\":[{\"classLevel\":0,\"name\":\"Invalid\"}],\"batches\":[]}")]
    public async Task Malformed_or_incomplete_options_fail_as_dependency_errors(string json)
    {
        await Assert.ThrowsAsync<FinanceDependencyException>(() =>
            Directory(new OptionsHandler(json)).GetOptionsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Duplicate_class_keys_are_rejected()
    {
        var json = """{"classes":[{"classLevel":14,"name":"Nursery"},{"classLevel":14,"name":"Other"}],"batches":[]}""";
        await Assert.ThrowsAsync<FinanceDependencyException>(() =>
            Directory(new OptionsHandler(json)).GetOptionsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Batch_must_reference_a_class_present_in_the_authoritative_options()
    {
        var json = ValidJson.Replace("\"classLevel\":14,\"name\":\"Morning\"", "\"classLevel\":99,\"name\":\"Morning\"");
        await Assert.ThrowsAsync<FinanceDependencyException>(() =>
            Directory(new OptionsHandler(json)).GetOptionsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Duplicate_batch_keys_are_rejected()
    {
        var batch = $$"""{"id":"{{BatchId}}","classLevel":14,"name":"Morning"}""";
        var json = "{\"classes\":[{\"classLevel\":14,\"name\":\"Nursery\"}],\"batches\":[" + batch + "," + batch + "]}";
        await Assert.ThrowsAsync<FinanceDependencyException>(() =>
            Directory(new OptionsHandler(json)).GetOptionsAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Unavailable_or_old_Academic_service_does_not_produce_empty_success(HttpStatusCode status)
    {
        await Assert.ThrowsAsync<FinanceDependencyException>(() =>
            Directory(new OptionsHandler(ValidJson, status)).GetOptionsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Missing_bearer_prevents_any_internal_request()
    {
        var handler = new OptionsHandler(ValidJson);
        await Assert.ThrowsAsync<FinanceDependencyException>(() =>
            Directory(handler, signedIn: false).GetOptionsAsync(CancellationToken.None));
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Upstream_timeout_is_a_dependency_error()
    {
        var handler = new OptionsHandler(ValidJson) { Failure = new TaskCanceledException("Upstream timeout") };
        await Assert.ThrowsAsync<FinanceDependencyException>(() => Directory(handler).GetOptionsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Caller_cancellation_propagates()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var handler = new OptionsHandler(ValidJson) { Failure = new OperationCanceledException(cancellation.Token) };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Directory(handler).GetOptionsAsync(cancellation.Token));
    }

    private static HttpTeacherAcademicDirectory Directory(OptionsHandler handler, bool signedIn = true)
    {
        var context = new DefaultHttpContext();
        if (signedIn) context.Request.Headers.Authorization = "Bearer teacher-assignments-test-token";
        return new HttpTeacherAcademicDirectory(new ClientFactory(handler), new HttpContextAccessor { HttpContext = context });
    }

    private sealed class ClientFactory(OptionsHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            Assert.Equal(HttpTeacherAcademicDirectory.ClientName, name);
            return new HttpClient(handler, disposeHandler: false) { BaseAddress = new Uri("https://academic.test/") };
        }
    }

    private sealed class OptionsHandler(string json, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public Uri? Uri { get; private set; }
        public string? Authorization { get; private set; }
        public int Calls { get; private set; }
        public Exception? Failure { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Uri = request.RequestUri;
            Authorization = request.Headers.Authorization?.ToString();
            if (Failure is not null) return Task.FromException<HttpResponseMessage>(Failure);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }
}
