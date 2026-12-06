using System.Security.Claims;
using Coaching.BuildingBlocks.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Coaching.Accounts.Tests;

public sealed class TeacherClassAuthorizationTests
{
    [Theory]
    [InlineData(AppRoles.Admin, true)]
    [InlineData(AppRoles.Teacher, true)]
    [InlineData(AppRoles.Accountant, true)]
    [InlineData(AppRoles.Student, false)]
    [InlineData(AppRoles.Guardian, false)]
    public async Task Class_register_defaults_preserve_existing_access(string role, bool allowed)
    {
        using var provider = Provider();
        var result = await provider.GetRequiredService<IAuthorizationService>()
            .AuthorizeAsync(User(role), null, AuthorizationPolicies.TeacherClassManagement);
        Assert.Equal(allowed, result.Succeeded);
    }

    [Fact]
    public async Task Teacher_register_access_does_not_grant_salary_or_finance_access()
    {
        using var provider = Provider();
        var authorization = provider.GetRequiredService<IAuthorizationService>();
        Assert.True((await authorization.AuthorizeAsync(User(AppRoles.Teacher), null, AuthorizationPolicies.TeacherClassManagement)).Succeeded);
        Assert.False((await authorization.AuthorizeAsync(User(AppRoles.Teacher), null, AuthorizationPolicies.FinanceManagement)).Succeeded);
        Assert.False((await authorization.AuthorizeAsync(User(AppRoles.Teacher), null, AuthorizationPolicies.UserManagement)).Succeeded);
    }

    [Fact]
    public async Task Accountant_register_access_does_not_grant_student_or_academic_management()
    {
        using var provider = Provider();
        var authorization = provider.GetRequiredService<IAuthorizationService>();
        Assert.True((await authorization.AuthorizeAsync(User(AppRoles.Accountant), null, AuthorizationPolicies.TeacherClassManagement)).Succeeded);
        Assert.False((await authorization.AuthorizeAsync(User(AppRoles.Accountant), null, AuthorizationPolicies.StudentManagement)).Succeeded);
        Assert.False((await authorization.AuthorizeAsync(User(AppRoles.Accountant), null, AuthorizationPolicies.AcademicWrite)).Succeeded);
    }

    [Fact]
    public async Task Custom_roles_use_current_capabilities_and_view_does_not_allow_scheduling()
    {
        using var provider = Provider();
        var authorization = provider.GetRequiredService<IAuthorizationService>();
        var custom = new ClaimsPrincipal(new ClaimsIdentity([new Claim(JwtClaimTypes.Role, "ClassSupervisor")], "test"));
        custom.SetCurrentAccess(AppRoles.Guardian, ["teacher-attendance.view"]);
        Assert.True((await authorization.AuthorizeAsync(custom, null, "Permission:teacher-attendance.view")).Succeeded);
        Assert.False((await authorization.AuthorizeAsync(custom, null, "Permission:teacher-attendance.create")).Succeeded);
        custom.SetCurrentAccess(AppRoles.Guardian, ["teacher-attendance.view", "teacher-attendance.create"]);
        Assert.True((await authorization.AuthorizeAsync(custom, null, "Permission:teacher-attendance.create")).Succeeded);
        custom.SetCurrentAccess(AppRoles.Guardian, []);
        Assert.False((await authorization.AuthorizeAsync(custom, null, "Permission:teacher-attendance.view")).Succeeded);
    }

    private static ClaimsPrincipal User(string role)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(JwtClaimTypes.Role, role)], "test", "name", JwtClaimTypes.Role));
        principal.SetCurrentAccess(role, PermissionCatalog.PermissionsForBaseRole(role));
        return principal;
    }

    private static ServiceProvider Provider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Issuer"] = "test", ["Jwt:Audience"] = "test", ["Jwt:SigningKey"] = new string('t', 64),
        }).Build();
        services.AddCoachingJwtAuthenticationAndAuthorization(config, new DevelopmentHost());
        return services.BuildServiceProvider();
    }

    private sealed class DevelopmentHost : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "TeacherClassAuthorizationTests";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
