using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;

namespace Coaching.BuildingBlocks.Security;

public interface IAccessTokenSessionValidator
{
    Task<bool> IsCurrentAsync(ClaimsPrincipal principal, string accessToken, CancellationToken ct = default);
}

/// <summary>Signature checks happen locally first; Identity remains the authority for current account access.</summary>
public sealed class HttpAccessTokenSessionValidator(IHttpClientFactory clients) : IAccessTokenSessionValidator
{
    public const string ClientName = "Coaching.IdentitySession";

    public async Task<bool> IsCurrentAsync(ClaimsPrincipal principal, string accessToken, CancellationToken ct = default)
    {
        if (!Guid.TryParse(principal.FindFirst("sub")?.Value, out var id) || id == Guid.Empty) return false;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "api/auth/session-state");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var response = await clients.CreateClient(ClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode) return false;
            var state = await response.Content.ReadFromJsonAsync<SessionState>(cancellationToken: ct);
            if (state?.Active != true || state.BaseRole is null || !AppRoles.All.Contains(state.BaseRole)
                || state.Permissions is null || state.Permissions.Any(permission => !PermissionCatalog.IsKnown(permission))) return false;
            principal.SetCurrentAccess(state.BaseRole, state.Permissions);
            return true;
        }
        catch (HttpRequestException) { return false; }
        catch (OperationCanceledException) { return false; }
        catch (JsonException) { return false; }
    }
    private sealed record SessionState(bool Active, string? BaseRole, string[]? Permissions);
}
