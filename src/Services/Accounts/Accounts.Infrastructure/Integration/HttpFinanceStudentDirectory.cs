using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Coaching.Accounts.Application;
using Coaching.Accounts.Application.Features;
using Microsoft.AspNetCore.Http;

namespace Coaching.Accounts.Infrastructure.Integration;

/// <summary>Resolves safe billing identities using the caller's own finance authorization.</summary>
public sealed class HttpFinanceStudentDirectory(
    IHttpClientFactory clients,
    IHttpContextAccessor context) : IFinanceStudentDirectory
{
    public const string ClientName = "Accounts.Students";

    public async Task<IReadOnlyList<FinanceStudent>> SearchAsync(string search, CancellationToken ct)
    {
        var students = await ReadAsync<FinanceStudent[]>(
            $"api/students/finance-lookup?search={Uri.EscapeDataString(search)}", allowNotFound: false, ct)
            ?? throw InvalidResponse();
        if (students.Length > 20 || students.Any(student => !IsValid(student))
            || students.Select(student => student.Id).Distinct().Count() != students.Length)
            throw InvalidResponse();
        return students;
    }

    public async Task<FinanceStudent?> GetAsync(Guid studentId, CancellationToken ct)
    {
        var student = await ReadAsync<FinanceStudent>(
            $"api/students/finance-lookup/{studentId:D}", allowNotFound: true, ct);
        if (student is not null && (!IsValid(student) || student.Id != studentId))
            throw InvalidResponse();
        return student;
    }

    private async Task<T?> ReadAsync<T>(string path, bool allowNotFound, CancellationToken ct)
    {
        var authorization = context.HttpContext?.Request.Headers.Authorization.ToString();
        if (!AuthenticationHeaderValue.TryParse(authorization, out var bearer)
            || !bearer.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(bearer.Parameter))
            throw new FinanceDependencyException("Your sign-in token is unavailable. Sign in again before creating an invoice.");

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Authorization = bearer;
            using var response = await clients.CreateClient(ClientName).SendAsync(request, ct);
            if (allowNotFound && response.StatusCode == HttpStatusCode.NotFound) return default;
            if (!response.IsSuccessStatusCode)
                throw new FinanceDependencyException("The Students service could not verify billing details. Check the connection and your sign-in session, then try again.");
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken: ct)
                ?? throw InvalidResponse();
        }
        catch (HttpRequestException)
        {
            throw new FinanceDependencyException("The Students service is unavailable. Start it and try again.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new FinanceDependencyException("The Students service took too long to respond. Try again.");
        }
        catch (JsonException) { throw InvalidResponse(); }
    }

    private static bool IsValid(FinanceStudent? student) => student is not null
        && student.Id != Guid.Empty && student.ClassLevel > 0
        && !string.IsNullOrWhiteSpace(student.StudentNo) && student.StudentNo.Length <= 64
        && !string.IsNullOrWhiteSpace(student.FullName) && student.FullName.Length <= 256
        && student.BatchId != Guid.Empty && student.BatchName?.Length is not > 100;

    private static FinanceDependencyException InvalidResponse() =>
        new("The Students service returned invalid billing details. Check that its latest version is running.");
}
