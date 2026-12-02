using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Coaching.Exams.Application.Features;
using Coaching.Exams.Infrastructure.Integration;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Coaching.Exams.Tests;

public class ExamSetupDirectoryTests
{
    private static readonly Guid BatchId = Guid.Parse("ced95f0d-dc64-4004-b210-9fbef304a212");
    private static readonly Guid SubjectId = Guid.Parse("e25876c8-34c8-459c-af1b-10b47f5c509f");
    private static readonly Guid StudentId = Guid.Parse("a12fed39-8587-459a-a04f-6b3e5db8ab66");

    [Fact]
    public async Task Setup_uses_canonical_names_and_forwards_only_the_current_bearer_to_both_services()
    {
        var handler = new DirectoryHandler();
        var directory = Directory(handler);

        var setup = await directory.GetSetupAsync(13, BatchId, SubjectId, CancellationToken.None);

        Assert.Equal("Nursery", setup.ClassName);
        Assert.Equal("Morning", setup.BatchName);
        Assert.Equal("Early literacy", setup.SubjectName);
        var student = Assert.Single(setup.Students);
        Assert.Equal(StudentId, student.StudentId);
        Assert.Equal("NUR-001", student.StudentNo);
        Assert.Equal("Amina Rahman", student.FullName);
        Assert.Equal(4, handler.Requests.Count);
        Assert.All(handler.Requests, request => Assert.Equal("Bearer local-exams-test-token", request.Authorization));
        var roster = Assert.Single(handler.Requests, request => request.Uri.AbsolutePath == "/api/students/roster");
        Assert.Contains("classLevel=13", roster.Uri.Query);
        Assert.Contains($"batchId={BatchId:D}", roster.Uri.Query);
        Assert.Equal("students.test", roster.Uri.Host);
    }

    [Fact]
    public async Task Setup_rejects_a_batch_from_another_class_before_requesting_students()
    {
        var handler = new DirectoryHandler { BatchClassLevel = 14 };

        var error = await Assert.ThrowsAsync<ExamInputException>(() =>
            Directory(handler).GetSetupAsync(13, BatchId, SubjectId, CancellationToken.None));

        Assert.Equal("batchId", error.Field);
        Assert.DoesNotContain(handler.Requests, request => request.Uri.AbsolutePath == "/api/students/roster");
    }

    [Fact]
    public async Task Setup_rejects_a_subject_from_another_class_before_requesting_students()
    {
        var handler = new DirectoryHandler { SubjectClassLevel = 14 };

        var error = await Assert.ThrowsAsync<ExamInputException>(() =>
            Directory(handler).GetSetupAsync(13, BatchId, SubjectId, CancellationToken.None));

        Assert.Equal("subjectId", error.Field);
        Assert.DoesNotContain(handler.Requests, request => request.Uri.AbsolutePath == "/api/students/roster");
    }

    [Fact]
    public async Task Setup_reports_an_unavailable_students_service_instead_of_creating_a_partial_roster()
    {
        var handler = new DirectoryHandler { StudentsStatus = HttpStatusCode.ServiceUnavailable };

        var error = await Assert.ThrowsAsync<ExamDependencyException>(() =>
            Directory(handler).GetSetupAsync(13, BatchId, SubjectId, CancellationToken.None));

        Assert.Contains("Students", error.Message);
    }

    [Fact]
    public async Task Setup_does_not_make_unauthenticated_internal_requests()
    {
        var handler = new DirectoryHandler();

        await Assert.ThrowsAsync<ExamDependencyException>(() =>
            Directory(handler, signedIn: false).GetSetupAsync(13, BatchId, SubjectId, CancellationToken.None));

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Setup_reports_invalid_upstream_data_as_a_dependency_error()
    {
        var handler = new DirectoryHandler { MalformedRoster = true };

        await Assert.ThrowsAsync<ExamDependencyException>(() =>
            Directory(handler).GetSetupAsync(13, BatchId, SubjectId, CancellationToken.None));
    }

    [Fact]
    public async Task Setup_rejects_null_roster_entries_as_a_dependency_error()
    {
        var handler = new DirectoryHandler { NullRosterEntry = true };

        await Assert.ThrowsAsync<ExamDependencyException>(() =>
            Directory(handler).GetSetupAsync(13, BatchId, SubjectId, CancellationToken.None));
    }

    private static HttpExamSetupDirectory Directory(DirectoryHandler handler, bool signedIn = true)
    {
        var context = new DefaultHttpContext();
        if (signedIn) context.Request.Headers.Authorization = "Bearer local-exams-test-token";
        return new HttpExamSetupDirectory(new DirectoryClientFactory(handler), new HttpContextAccessor { HttpContext = context });
    }

    private sealed class DirectoryClientFactory(DirectoryHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false)
        {
            BaseAddress = new Uri(name == HttpExamSetupDirectory.AcademicClient ? "https://academic.test/" : "https://students.test/"),
        };
    }

    private sealed record RecordedRequest(Uri Uri, string? Authorization);

    private sealed class DirectoryHandler : HttpMessageHandler
    {
        public ConcurrentBag<RecordedRequest> Requests { get; } = [];
        public int BatchClassLevel { get; init; } = 13;
        public int SubjectClassLevel { get; init; } = 13;
        public HttpStatusCode StudentsStatus { get; init; } = HttpStatusCode.OK;
        public bool MalformedRoster { get; init; }
        public bool NullRosterEntry { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(new RecordedRequest(request.RequestUri!, request.Headers.Authorization?.ToString()));
            var path = request.RequestUri!.AbsolutePath;
            var json = path switch
            {
                "/api/academic/classes" => """[{"classLevel":13,"name":"Nursery"}]""",
                "/api/academic/batches" => $$"""[{"id":"{{BatchId}}","classLevel":{{BatchClassLevel}},"name":"Morning"}]""",
                "/api/academic/subjects" => $$"""[{"id":"{{SubjectId}}","classLevel":{{SubjectClassLevel}},"name":"Early literacy"}]""",
                "/api/students/roster" when MalformedRoster => "invalid-json",
                "/api/students/roster" when NullRosterEntry => "[null]",
                "/api/students/roster" => $$"""[{"studentId":"{{StudentId}}","studentNo":"NUR-001","fullName":"Amina Rahman"}]""",
                _ => throw new InvalidOperationException("Unexpected service request."),
            };
            return Task.FromResult(new HttpResponseMessage(path == "/api/students/roster" ? StudentsStatus : HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        }
    }
}
