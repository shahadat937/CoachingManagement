using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Coaching.BuildingBlocks.Security;
using Coaching.Identity.Application;
using Coaching.Identity.Application.Features;
using Microsoft.AspNetCore.Http;

namespace Coaching.Identity.Infrastructure;

public sealed class HttpAccountProfileDirectory(IHttpClientFactory clients, IHttpContextAccessor context) : IAccountProfileDirectory
{
    public const string StudentsClient = "Identity.StudentProfiles";
    public const string AccountsClient = "Identity.StaffProfiles";

    public async Task<IReadOnlyList<AccountProfile>> SearchAsync(string role, string search, CancellationToken ct)
    {
        var (clientName, path) = Route(role);
        path += "?search=" + Uri.EscapeDataString(search);
        if (role != AppRoles.Student) path += "&staffType=" + (role == AppRoles.Teacher ? "Teacher" : "OfficeStaff");
        var records = await ReadAsync<ProfileRecord[]>(clientName, path, ct) ?? [];
        return records.Select(record => Map(record, role)).Where(profile => profile.IsActive && profile.Kind == role).ToArray();
    }

    public async Task<AccountProfile?> GetAsync(string role, Guid id, CancellationToken ct)
    {
        var (clientName, path) = Route(role);
        var record = await ReadAsync<ProfileRecord>(clientName, path + "/" + id, ct);
        return record is null ? null : Map(record, role);
    }

    private async Task<T?> ReadAsync<T>(string clientName, string path, CancellationToken ct) where T : class
    {
        var bearer = context.HttpContext?.Request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(bearer) || !AuthenticationHeaderValue.TryParse(bearer, out var auth)
            || !auth.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase))
            throw new UserDependencyException("Profile validation requires the administrator's current sign-in session.");
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Authorization = auth;
            using var response = await clients.CreateClient(clientName).SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            if (!response.IsSuccessStatusCode) throw new UserDependencyException("Profile records are unavailable. Reload and try again.");
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken: ct)
                ?? throw new UserDependencyException("Profile records are unavailable. Reload and try again.");
        }
        catch (HttpRequestException) { throw new UserDependencyException("Profile records are unavailable. Reload and try again."); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new UserDependencyException("Profile lookup timed out. Try again."); }
        catch (JsonException) { throw new UserDependencyException("The profile service returned an invalid response."); }
    }

    private static (string Client, string Path) Route(string role) => role == AppRoles.Student
        ? (StudentsClient, "api/students/finance-lookup") : (AccountsClient, "api/staff/account-lookup");

    private static AccountProfile Map(ProfileRecord record, string role)
    {
        var number = role == AppRoles.Student ? record.StudentNo : record.StaffNo;
        var kind = role == AppRoles.Student ? AppRoles.Student : record.StaffType switch
        { "Teacher" => AppRoles.Teacher, "OfficeStaff" => AppRoles.Staff, _ => string.Empty };
        if (record.Id == Guid.Empty || string.IsNullOrWhiteSpace(number) || number.Length > 64
            || string.IsNullOrWhiteSpace(record.FullName) || record.FullName.Length > 256 || kind.Length == 0)
            throw new UserDependencyException("The profile service returned an invalid profile.");
        return new(record.Id, number, record.FullName, kind, role == AppRoles.Student ? record.IsActive ?? true : record.IsActive == true);
    }

    private sealed record ProfileRecord(Guid Id, string? StudentNo, string? StaffNo, string? FullName, string? StaffType, bool? IsActive);
}
