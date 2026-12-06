using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Microsoft.AspNetCore.Authorization;

namespace Coaching.BuildingBlocks.Security;

public static class AppRoles
{
    public const string Admin = "Admin";
    public const string Accountant = "Accountant";
    public const string Teacher = "Teacher";
    public const string Student = "Student";
    public const string Guardian = "Guardian";
    public const string Staff = "Staff";

    private static readonly string[] KnownRoles = [Admin, Accountant, Teacher, Student, Guardian, Staff];

    public static IReadOnlyList<string> All => KnownRoles;

    public static string Normalize(string? role)
    {
        var normalized = KnownRoles.FirstOrDefault(candidate =>
            string.Equals(candidate, role?.Trim(), StringComparison.OrdinalIgnoreCase));

        return normalized ?? throw new ArgumentOutOfRangeException(
            nameof(role),
            $"Role must be one of: {string.Join(", ", KnownRoles)}.");
    }
}

public static class AuthorizationPolicies
{
    public const string UserManagement = nameof(UserManagement);
    public const string AcademicRead = nameof(AcademicRead);
    public const string AcademicWrite = nameof(AcademicWrite);
    public const string StudentManagement = nameof(StudentManagement);
    public const string AttendanceManagement = nameof(AttendanceManagement);
    public const string TeacherClassManagement = nameof(TeacherClassManagement);
    public const string OrganizationRead = nameof(OrganizationRead);
    public const string DeviceManagement = nameof(DeviceManagement);
    public const string FinanceManagement = nameof(FinanceManagement);
    public const string FeeManagement = nameof(FeeManagement);
    public const string StudentSelfService = nameof(StudentSelfService);
    public const string ExamManagement = nameof(ExamManagement);
}

public static class JwtClaimTypes
{
    public const string Role = "role";
    public const string StudentId = "student_id";
    public const string StaffId = "staff_id";
    public const string SecurityVersion = "security_version";
    public const string BaseRole = "base_role";
    public const string Permission = "permission";
}

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";
    public const string DevelopmentSigningKey = "development-only-change-this-signing-key-2026-11-23";

    public string Issuer { get; set; } = string.Empty;
    public string Audience { get; set; } = string.Empty;
    public string SigningKey { get; set; } = string.Empty;
    public int AccessTokenLifetimeMinutes { get; set; } = 60;

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Issuer))
            throw new InvalidOperationException("Jwt:Issuer must be configured.");
        if (string.IsNullOrWhiteSpace(Audience))
            throw new InvalidOperationException("Jwt:Audience must be configured.");
        if (string.IsNullOrWhiteSpace(SigningKey))
            throw new InvalidOperationException("Jwt:SigningKey must be configured.");
        if (Encoding.UTF8.GetByteCount(SigningKey) < 32)
            throw new InvalidOperationException("Jwt:SigningKey must contain at least 32 bytes.");
        if (AccessTokenLifetimeMinutes is < 1 or > 1440)
            throw new InvalidOperationException("Jwt:AccessTokenLifetimeMinutes must be between 1 and 1440.");
    }
}

public static class JwtAuthenticationExtensions
{
    public static IServiceCollection AddCoachingJwtAuthenticationAndAuthorization(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var jwt = new JwtOptions();
        configuration.GetSection(JwtOptions.SectionName).Bind(jwt);
        jwt.Validate();

        if (!environment.IsDevelopment() &&
            string.Equals(jwt.SigningKey, JwtOptions.DevelopmentSigningKey, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Jwt:SigningKey must be overridden with a secret outside the Development environment.");
        }

        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));
        services.AddHttpClient(HttpAccessTokenSessionValidator.ClientName, client =>
        {
            var fallback = environment.IsDevelopment() ? "http://localhost:5001/" : "http://identity-api:8080/";
            var address = configuration["ServiceUrls:Identity"] ?? fallback;
            if (!Uri.TryCreate(address.TrimEnd('/') + "/", UriKind.Absolute, out var uri)
                || uri.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(uri.UserInfo))
                throw new InvalidOperationException("ServiceUrls:Identity must be an HTTP or HTTPS service address.");
            client.BaseAddress = uri;
            client.Timeout = TimeSpan.FromSeconds(10);
        });
        Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddScoped<IAccessTokenSessionValidator, HttpAccessTokenSessionValidator>(services);
        services.AddHttpContextAccessor();
        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();
        services.AddSingleton<IAuthorizationHandler, AnyPermissionAuthorizationHandler>();

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.MapInboundClaims = false;
                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = async context =>
                    {
                        var authorization = context.Request.Headers.Authorization.ToString();
                        var token = authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                            ? authorization[7..].Trim() : string.Empty;
                        var validator = context.HttpContext.RequestServices.GetRequiredService<IAccessTokenSessionValidator>();
                        if (context.Principal is null || token.Length == 0
                            || !await validator.IsCurrentAsync(context.Principal, token, context.HttpContext.RequestAborted))
                            context.Fail("The sign-in session is no longer active.");
                    },
                };
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateLifetime = true,
                    RequireExpirationTime = true,
                    RequireSignedTokens = true,
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = "email",
                    RoleClaimType = JwtClaimTypes.Role,
                };
            });

        services.AddAuthorization(options =>
        {
            options.AddPolicy(AuthorizationPolicies.UserManagement,
                policy => policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement("user-accounts")));
            options.AddPolicy(AuthorizationPolicies.AcademicRead,
                policy => policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement("academics", "view")));
            options.AddPolicy(AuthorizationPolicies.AcademicWrite,
                policy => policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement("academics", "edit")));
            options.AddPolicy(AuthorizationPolicies.StudentManagement,
                policy => policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement("students")));
            options.AddPolicy(AuthorizationPolicies.AttendanceManagement,
                policy => policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement("student-attendance")));
            options.AddPolicy(AuthorizationPolicies.TeacherClassManagement,
                policy => policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement("teacher-attendance")));
            options.AddPolicy(AuthorizationPolicies.OrganizationRead,
                policy => policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement("organogram", "view")));
            options.AddPolicy(AuthorizationPolicies.DeviceManagement,
                policy => policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement("devices")));
            options.AddPolicy(AuthorizationPolicies.FinanceManagement,
                policy => policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement("payroll")));
            options.AddPolicy(AuthorizationPolicies.FeeManagement,
                policy => policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement("fee-collections")));
            options.AddPolicy(AuthorizationPolicies.StudentSelfService,
                policy => policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement("student-portal", "view"))
                    .RequireAssertion(context => context.User.BaseRole() == AppRoles.Student
                    && Guid.TryParse(context.User.FindFirst(JwtClaimTypes.StudentId)?.Value, out var id) && id != Guid.Empty));
            options.AddPolicy(AuthorizationPolicies.ExamManagement,
                policy => policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement("exams")));
        });

        return services;
    }
}
