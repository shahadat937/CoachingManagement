using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Coaching.Accounts.Application;
using Coaching.Accounts.Application.Features;
using Microsoft.AspNetCore.Http;

namespace Coaching.Accounts.Infrastructure.Integration;

/// <summary>Fetches canonical class and batch identities with the current user's authorization.</summary>
public sealed class HttpTeacherAcademicDirectory(
    IHttpClientFactory clients, IHttpContextAccessor context) : ITeacherAcademicDirectory
{
    public const string ClientName = "Accounts.TeachingAcademic";

    public async Task<TeachingOptions> GetOptionsAsync(CancellationToken ct)
    {
        var authorization = context.HttpContext?.Request.Headers.Authorization.ToString();
        if (!AuthenticationHeaderValue.TryParse(authorization, out var bearer)
            || !bearer.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(bearer.Parameter))
            throw new FinanceDependencyException("Your sign-in token is unavailable. Sign in again before managing teaching assignments.");
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "api/academic/teaching-options");
            request.Headers.Authorization = bearer;
            using var response = await clients.CreateClient(ClientName).SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
                throw new FinanceDependencyException("The Academic service could not provide teaching options. Check the connection and your sign-in session, then try again.");
            var options = await response.Content.ReadFromJsonAsync<TeachingOptions>(cancellationToken: ct);
            if (options is null || options.Classes is null || options.Batches is null
                || options.Classes.Any(item => item is null || item.ClassLevel <= 0
                    || string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 100)
                || options.Batches.Any(item => item is null || item.Id == Guid.Empty || item.ClassLevel <= 0
                    || string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 100)
                || options.Classes.Select(item => item.ClassLevel).Distinct().Count() != options.Classes.Count
                || options.Batches.Select(item => item.Id).Distinct().Count() != options.Batches.Count)
                throw InvalidResponse();
            var classLevels = options.Classes.Select(item => item.ClassLevel).ToHashSet();
            if (options.Batches.Any(item => !classLevels.Contains(item.ClassLevel))) throw InvalidResponse();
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

    private static FinanceDependencyException InvalidResponse() =>
        new("The Academic service returned invalid teaching options. Check that its latest version is running.");
}
