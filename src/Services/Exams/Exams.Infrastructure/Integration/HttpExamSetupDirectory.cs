using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Coaching.Exams.Application;
using Coaching.Exams.Application.Features;
using Microsoft.AspNetCore.Http;

namespace Coaching.Exams.Infrastructure.Integration;

/// <summary>
/// Resolves exam metadata and an authoritative active roster from their owning
/// services. Calls carry the current authenticated user's bearer token; no
/// browser-supplied student identities or message-broker projection is trusted.
/// </summary>
public sealed class HttpExamSetupDirectory(
    IHttpClientFactory clients,
    IHttpContextAccessor context) : IExamSetupDirectory
{
    public const string AcademicClient = "Exams.Academic";
    public const string StudentsClient = "Exams.Students";

    public async Task<ExamSetup> GetSetupAsync(int classLevel, Guid batchId, Guid subjectId, CancellationToken ct)
    {
        var academicClient = clients.CreateClient(AcademicClient);
        var classesTask = ReadAsync<ClassReference[]>(academicClient, "api/academic/classes", "Academic", ct);
        var batchesTask = ReadAsync<BatchReference[]>(academicClient, $"api/academic/batches?classLevel={classLevel}", "Academic", ct);
        var subjectsTask = ReadAsync<SubjectReference[]>(academicClient, $"api/academic/subjects?classLevel={classLevel}", "Academic", ct);
        await Task.WhenAll(classesTask, batchesTask, subjectsTask);

        if ((await classesTask).Any(item => item is null) || (await batchesTask).Any(item => item is null)
            || (await subjectsTask).Any(item => item is null))
            throw new ExamDependencyException("Academic returned incomplete exam setup. Reload and try again.");

        var academicClass = (await classesTask).SingleOrDefault(item => item.ClassLevel == classLevel)
            ?? throw new ExamInputException("classLevel", "Choose an existing class level.");
        var batch = (await batchesTask).SingleOrDefault(item => item.Id == batchId && item.ClassLevel == classLevel)
            ?? throw new ExamInputException("batchId", "Choose a batch belonging to the selected class.");
        var subject = (await subjectsTask).SingleOrDefault(item => item.Id == subjectId && item.ClassLevel == classLevel)
            ?? throw new ExamInputException("subjectId", "Choose a subject belonging to the selected class.");

        var studentsClient = clients.CreateClient(StudentsClient);
        var students = await ReadAsync<StudentReference[]>(studentsClient,
            $"api/students/roster?classLevel={classLevel}&batchId={batchId:D}", "Students", ct);
        if (students.Length > 5_000)
            throw new ExamInputException("batchId", "An exam roster may contain at most 5000 learners.");
        if (students.Any(student => student is null || student.StudentId == Guid.Empty
                || string.IsNullOrWhiteSpace(student.StudentNo) || string.IsNullOrWhiteSpace(student.FullName)))
            throw new ExamDependencyException("Students returned an incomplete exam roster. Reload and try again.");

        if (string.IsNullOrWhiteSpace(academicClass.Name) || string.IsNullOrWhiteSpace(batch.Name)
            || string.IsNullOrWhiteSpace(subject.Name))
            throw new ExamDependencyException("Academic returned incomplete exam setup. Check the class, batch, and subject and try again.");

        return new ExamSetup(academicClass.Name, batch.Name, subject.Name,
            students.Select(student => new ExamStudent(student.StudentId, student.StudentNo, student.FullName)).ToArray());
    }

    private async Task<T> ReadAsync<T>(HttpClient client, string path, string service, CancellationToken ct)
    {
        var authorization = context.HttpContext?.Request.Headers.Authorization.ToString();
        if (!AuthenticationHeaderValue.TryParse(authorization, out var bearer)
            || !bearer.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(bearer.Parameter))
            throw new ExamDependencyException("Your sign-in token is unavailable. Sign in again before scheduling an exam.");

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Authorization = bearer;
            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
                throw new ExamDependencyException($"The {service} service could not provide exam setup. Check the connection and your sign-in session, then try again.");
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken: ct)
                ?? throw new ExamDependencyException($"The {service} service returned no exam setup. Try again.");
        }
        catch (HttpRequestException)
        {
            throw new ExamDependencyException($"The {service} service is unavailable. Start it and try again.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ExamDependencyException($"The {service} service took too long to respond. Try again.");
        }
        catch (JsonException)
        {
            throw new ExamDependencyException($"The {service} service returned an invalid response. Check that its latest version is running.");
        }
    }

    private sealed record ClassReference(int ClassLevel, string Name);
    private sealed record BatchReference(Guid Id, int ClassLevel, string Name);
    private sealed record SubjectReference(Guid Id, int ClassLevel, string Name);
    private sealed record StudentReference(Guid StudentId, string StudentNo, string FullName);
}
