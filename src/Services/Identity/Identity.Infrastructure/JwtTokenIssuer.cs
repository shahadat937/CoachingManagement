using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Coaching.BuildingBlocks.Security;
using Coaching.Identity.Application;
using Coaching.Identity.Domain;
using Coaching.Identity.Application.Features;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Coaching.Identity.Infrastructure;

public sealed class JwtTokenIssuer(IOptions<JwtOptions> options) : ITokenIssuer
{
    public IssuedAccessToken Issue(AppUser user)
    {
        var jwt = options.Value;
        jwt.Validate();
        var role = AppRoles.All.FirstOrDefault(candidate => string.Equals(candidate, user.Role.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? RoleAccessRules.Name(user.Role);
        var baseRole = AppRoles.Normalize(user.BaseRole);

        var issuedAt = DateTimeOffset.UtcNow;
        var expiresAt = issuedAt.AddMinutes(jwt.AccessTokenLifetimeMinutes);
        var claims = new List<Claim>
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new Claim(JwtRegisteredClaimNames.Email, user.Email),
            new Claim(JwtRegisteredClaimNames.Name, user.FullName),
            new Claim(JwtClaimTypes.Role, role),
            new Claim(JwtClaimTypes.BaseRole, baseRole),
            new Claim(JwtClaimTypes.SecurityVersion, user.SecurityVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new Claim(JwtRegisteredClaimNames.Iat, issuedAt.ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64),
        };
        if (user.StudentId is { } studentId) claims.Add(new Claim(JwtClaimTypes.StudentId, studentId.ToString()));
        if (user.StaffId is { } staffId) claims.Add(new Claim(JwtClaimTypes.StaffId, staffId.ToString()));

        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
            SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: jwt.Issuer,
            audience: jwt.Audience,
            claims: claims,
            notBefore: issuedAt.UtcDateTime,
            expires: expiresAt.UtcDateTime,
            signingCredentials: credentials);

        return new IssuedAccessToken(new JwtSecurityTokenHandler().WriteToken(token), expiresAt);
    }
}
