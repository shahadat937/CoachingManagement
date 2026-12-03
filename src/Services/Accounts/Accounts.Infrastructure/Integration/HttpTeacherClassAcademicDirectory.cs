using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Coaching.Accounts.Application;
using Coaching.Accounts.Application.Features;
using Microsoft.AspNetCore.Http;

namespace Coaching.Accounts.Infrastructure.Integration;

public sealed class HttpTeacherClassAcademicDirectory(
    IHttpClientFactory clients, IHttpContextAccessor context) : ITeacherClassAcademicDirectory
{
    public async Task<TeacherRegisterOptions> GetOptionsAsync(CancellationToken ct)
    {
        var authorization = context.HttpContext?.Request.Headers.Authorization.ToString();
        if (!AuthenticationHeaderValue.TryParse(authorization, out var bearer)
            || !bearer.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(bearer.Parameter))
            throw new FinanceDependencyException("Your sign-in token is unavailable. Sign in again before managing teacher classes.");
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "api/academic/teacher-class-options");
            request.Headers.Authorization = bearer;
            using var response = await clients.CreateClient(HttpTeacherAcademicDirectory.ClientName).SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
                throw new FinanceDependencyException("The Academic service could not provide teacher class setup. Check the connection and your sign-in session, then try again.");
            var options = await response.Content.ReadFromJsonAsync<TeacherRegisterOptions>(cancellationToken: ct);
            if (options?.Classes is null || options.Batches is null || options.Subjects is null
                || options.Classes.Any(item => item is null || item.ClassLevel <= 0 || !ValidName(item.Name, 100))
                || options.Batches.Any(item => item is null || item.Id == Guid.Empty || item.ClassLevel <= 0
                    || item.CoordinatorUserId == Guid.Empty || !ValidName(item.Name, 100))
                || options.Subjects.Any(item => item is null || item.Id == Guid.Empty || item.ClassLevel <= 0 || !ValidName(item.Name, 120))
                || options.Classes.Select(item => item.ClassLevel).Distinct().Count() != options.Classes.Count
                || options.Batches.Select(item => item.Id).Distinct().Count() != options.Batches.Count
                || options.Subjects.Select(item => item.Id).Distinct().Count() != options.Subjects.Count)
                throw InvalidResponse();
            var classLevels = options.Classes.Select(item => item.ClassLevel).ToHashSet();
            if (options.Batches.Any(item => !classLevels.Contains(item.ClassLevel))
                || options.Subjects.Any(item => !classLevels.Contains(item.ClassLevel))) throw InvalidResponse();
            return options;
        }
        catch (HttpRequestException)
        {
            throw new FinanceDependencyException("The Academic service is unavailable. Start it and try again.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new FinanceDependencyException("The Academic service took too long to respond. Try again.");
        }
        catch (JsonException) { throw InvalidResponse(); }
    }

    private static bool ValidName(string? name, int length) => !string.IsNullOrWhiteSpace(name) && name.Length <= length;
    private static FinanceDependencyException InvalidResponse() =>
        new("The Academic service returned invalid teacher class setup. Check that its latest version is running.");
}
