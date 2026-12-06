using System.Security.Claims;
using Coaching.BuildingBlocks.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Coaching.Identity.Tests;

public sealed class RolePolicyTests
{
    [Theory]
    [InlineData(AuthorizationPolicies.StudentManagement, true)]
    [InlineData(AuthorizationPolicies.AttendanceManagement, true)]
    [InlineData(AuthorizationPolicies.AcademicRead, true)]
    [InlineData(AuthorizationPolicies.OrganizationRead, true)]
    [InlineData(AuthorizationPolicies.FeeManagement, true)]
    [InlineData(AuthorizationPolicies.FinanceManagement, false)]
    [InlineData(AuthorizationPolicies.AcademicWrite, false)]
    [InlineData(AuthorizationPolicies.ExamManagement, false)]
    [InlineData(AuthorizationPolicies.TeacherClassManagement, false)]
    [InlineData(AuthorizationPolicies.UserManagement, false)]
    public async Task Staff_permissions_stop_at_the_agreed_operational_boundaries(string policy, bool expected)
    {
        using var services = Services();
        var principal = User(AppRoles.Staff);
        var result = await services.GetRequiredService<IAuthorizationService>().AuthorizeAsync(principal, null, policy);
        Assert.Equal(expected, result.Succeeded);
    }

    [Theory]
    [InlineData(AppRoles.Student, null, false)]
    [InlineData(AppRoles.Student, "invalid", false)]
    [InlineData(AppRoles.Student, "00000000-0000-0000-0000-000000000000", false)]
    [InlineData(AppRoles.Student, "ab000000-0000-4000-8000-000000000001", true)]
    [InlineData(AppRoles.Teacher, "ab000000-0000-4000-8000-000000000001", false)]
    [InlineData(AppRoles.Staff, "ab000000-0000-4000-8000-000000000001", false)]
    public async Task Student_self_service_requires_both_the_student_role_and_a_verified_owner_claim(string role, string? owner, bool expected)
    {
        using var services = Services(); var principal = User(role);
        if (owner is not null) ((ClaimsIdentity)principal.Identity!).AddClaim(new(JwtClaimTypes.StudentId, owner));
        var result = await services.GetRequiredService<IAuthorizationService>().AuthorizeAsync(principal, null, AuthorizationPolicies.StudentSelfService);
        Assert.Equal(expected, result.Succeeded);
    }

    private static ClaimsPrincipal User(string role) => new(new ClaimsIdentity(
        new[] { new Claim(JwtClaimTypes.Role, role), new Claim(JwtClaimTypes.BaseRole, role) }
            .Concat(PermissionCatalog.PermissionsForBaseRole(role).Select(permission => new Claim(JwtClaimTypes.Permission, permission))),
        "test", "name", JwtClaimTypes.Role));
    private static ServiceProvider Services()
    {
        var services = new ServiceCollection(); services.AddLogging();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["Jwt:Issuer"] = "Tests", ["Jwt:Audience"] = "Tests.Web", ["Jwt:SigningKey"] = new string('t', 64) }).Build();
        services.AddCoachingJwtAuthenticationAndAuthorization(config, new TestHost());
        return services.BuildServiceProvider();
    }
    private sealed class TestHost : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Identity.Tests";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
