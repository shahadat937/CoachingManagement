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
    public async Task Class_register_has_a_dedicated_role_policy(string role, bool allowed)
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

    private static ClaimsPrincipal User(string role) => new(new ClaimsIdentity(
        [new Claim(JwtClaimTypes.Role, role)], "test", "name", JwtClaimTypes.Role));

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
