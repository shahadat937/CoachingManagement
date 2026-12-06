using System.Globalization;
using System.Data.Common;
using System.Security.Claims;
using Coaching.BuildingBlocks.Security;
using Coaching.Identity.Application;

namespace Coaching.Identity.Infrastructure;

public sealed class LocalAccessTokenSessionValidator(IAppUserStore users) : IAccessTokenSessionValidator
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
        string expectedRole;
        try { expectedRole = AppRoles.Normalize(user.Role); } catch (ArgumentOutOfRangeException) { return false; }
        if (roles.Length != 1 || roles[0].Value != expectedRole) return false;
        var versions = principal.FindAll(JwtClaimTypes.SecurityVersion).ToArray();
        var version = 0;
        if (versions.Length > 1 || (versions.Length == 1 && !int.TryParse(versions[0].Value,
                NumberStyles.None, CultureInfo.InvariantCulture, out version)) || version != user.SecurityVersion) return false;
        return SameProfile(principal, JwtClaimTypes.StudentId, user.StudentId) && SameProfile(principal, JwtClaimTypes.StaffId, user.StaffId);
    }

    private static bool SameProfile(ClaimsPrincipal principal, string type, Guid? expected)
    {
        var claims = principal.FindAll(type).ToArray();
        if (expected is null) return claims.Length == 0;
        return claims.Length == 1 && Guid.TryParse(claims[0].Value, out var id) && id == expected;
    }
}
