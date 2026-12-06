using System.Globalization;
using System.Data.Common;
using System.Security.Claims;
using Coaching.BuildingBlocks.Security;
using Coaching.Identity.Application;
using Coaching.Identity.Application.Features;

namespace Coaching.Identity.Infrastructure;

public sealed class LocalAccessTokenSessionValidator(IAppUserStore users, IRoleAccessStore? roleStore = null) : IAccessTokenSessionValidator
{
    public async Task<bool> IsCurrentAsync(ClaimsPrincipal principal, string accessToken, CancellationToken ct = default)
    {
        var subjects = principal.FindAll("sub").ToArray();
        if (subjects.Length != 1 || !Guid.TryParse(subjects[0].Value, out var id) || id == Guid.Empty) return false;
        Coaching.Identity.Domain.AppUser? user;
        try { user = await users.GetByIdAsync(id, ct); }
        catch (DbException) { return false; }
        catch (OperationCanceledException) { return false; }
        if (user is null || !user.IsActive) return false;
        var roles = principal.FindAll(JwtClaimTypes.Role).ToArray();
        Coaching.Identity.Domain.AccessRole definition;
        IReadOnlyList<string>? permissions;
        try
        {
            definition = await RoleAccessRules.ResolveAsync(roleStore, user.Role, ct);
            permissions = await RoleAccessRules.CurrentPermissionsAsync(user, roleStore, ct);
        }
        catch (Exception exception) when (exception is UserInputException or DbException or OperationCanceledException) { return false; }
        if (permissions is null || roles.Length != 1 || roles[0].Value != definition.Name) return false;
        var bases = principal.FindAll(JwtClaimTypes.BaseRole).ToArray();
        if (bases.Length > 1 || (bases.Length == 1 && bases[0].Value != definition.BaseRole)
            || (bases.Length == 0 && !definition.IsSystem)) return false;
        var versions = principal.FindAll(JwtClaimTypes.SecurityVersion).ToArray();
        var version = 0;
        if (versions.Length > 1 || (versions.Length == 1 && !int.TryParse(versions[0].Value,
                NumberStyles.None, CultureInfo.InvariantCulture, out version)) || version != user.SecurityVersion) return false;
        if (!SameProfile(principal, JwtClaimTypes.StudentId, user.StudentId) || !SameProfile(principal, JwtClaimTypes.StaffId, user.StaffId)) return false;
        principal.SetCurrentAccess(definition.BaseRole, permissions);
        return true;
    }

    private static bool SameProfile(ClaimsPrincipal principal, string type, Guid? expected)
    {
        var claims = principal.FindAll(type).ToArray();
        if (expected is null) return claims.Length == 0;
        return claims.Length == 1 && Guid.TryParse(claims[0].Value, out var id) && id == expected;
    }
}
