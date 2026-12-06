using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Coaching.BuildingBlocks.Security;

public sealed class PermissionRequirement(string feature, string? action = null) : IAuthorizationRequirement
{
    public string Feature { get; } = feature;
    public string? Action { get; } = action;
}

public sealed class AnyPermissionRequirement(params string[] permissions) : IAuthorizationRequirement
{
    public IReadOnlyList<string> Permissions { get; } = permissions;
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class RequirePermissionAttribute(string feature, string action) : AuthorizeAttribute(PermissionPolicyProvider.Prefix + feature + "." + action);

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class RequireAnyPermissionAttribute(params string[] permissions) : AuthorizeAttribute(PermissionPolicyProvider.AnyPrefix + string.Join(",", permissions));

public sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    public const string Prefix = "Permission:";
    public const string AnyPrefix = "AnyPermission:";

    public override Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (policyName.StartsWith(Prefix, StringComparison.Ordinal))
        {
            var permission = policyName[Prefix.Length..];
            var dot = permission.LastIndexOf('.');
            if (dot > 0 && PermissionCatalog.IsKnown(permission))
                return Task.FromResult<AuthorizationPolicy?>(new AuthorizationPolicyBuilder().RequireAuthenticatedUser()
                    .AddRequirements(new PermissionRequirement(permission[..dot], permission[(dot + 1)..])).Build());
        }
        else if (policyName.StartsWith(AnyPrefix, StringComparison.Ordinal))
        {
            var permissions = policyName[AnyPrefix.Length..].Split(',', StringSplitOptions.RemoveEmptyEntries);
            if (permissions.Length > 0 && permissions.All(PermissionCatalog.IsKnown))
                return Task.FromResult<AuthorizationPolicy?>(new AuthorizationPolicyBuilder().RequireAuthenticatedUser()
                    .AddRequirements(new AnyPermissionRequirement(permissions)).Build());
        }
        return base.GetPolicyAsync(policyName);
    }
}

public sealed class PermissionAuthorizationHandler(IHttpContextAccessor context) : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext authorization, PermissionRequirement requirement)
    {
        var request = (authorization.Resource as HttpContext ?? context.HttpContext)?.Request;
        var action = requirement.Action ?? PermissionCatalog.ActionForRequest(request?.Method ?? "GET", request?.Path.Value ?? "");
        if (authorization.User.HasPermission(requirement.Feature, action)) authorization.Succeed(requirement);
        return Task.CompletedTask;
    }
}

public sealed class AnyPermissionAuthorizationHandler : AuthorizationHandler<AnyPermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, AnyPermissionRequirement requirement)
    {
        if (requirement.Permissions.Any(context.User.HasPermission)) context.Succeed(requirement);
        return Task.CompletedTask;
    }
}

public static class PermissionPrincipalExtensions
{
    public static bool HasPermission(this ClaimsPrincipal principal, string feature, string action) => principal.HasPermission(feature + "." + action);

    public static bool HasPermission(this ClaimsPrincipal principal, string permission) =>
        principal.Identity?.IsAuthenticated == true && PermissionCatalog.IsKnown(permission)
        && principal.FindAll(JwtClaimTypes.Permission).Any(claim => claim.Value == permission);

    public static string? BaseRole(this ClaimsPrincipal principal)
    {
        var explicitBase = principal.FindFirst(JwtClaimTypes.BaseRole)?.Value;
        if (explicitBase is not null) return AppRoles.All.Contains(explicitBase) ? explicitBase : null;
        try { return AppRoles.Normalize(principal.FindFirst(JwtClaimTypes.Role)?.Value); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    /// <summary>Only call after Identity has validated the current account and supplied its current grants.</summary>
    public static void SetCurrentAccess(this ClaimsPrincipal principal, string baseRole, IEnumerable<string> permissions)
    {
        foreach (var identity in principal.Identities)
            foreach (var claim in identity.FindAll(JwtClaimTypes.Permission).Concat(identity.FindAll(JwtClaimTypes.BaseRole)).ToArray())
                identity.RemoveClaim(claim);
        var target = principal.Identities.FirstOrDefault(identity => identity.IsAuthenticated);
        if (target is null) return;
        target.AddClaim(new Claim(JwtClaimTypes.BaseRole, baseRole));
        foreach (var permission in permissions.Where(PermissionCatalog.IsKnown).Distinct(StringComparer.Ordinal))
            target.AddClaim(new Claim(JwtClaimTypes.Permission, permission));
    }
}
