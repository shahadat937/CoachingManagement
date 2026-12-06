using System.Net;
using System.Security.Claims;
using System.Text;
using Coaching.BuildingBlocks.Security;
using Coaching.Identity.Application;
using Coaching.Identity.Application.Features;
using Coaching.Identity.Domain;
using Coaching.Identity.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace Coaching.Identity.Tests;

public sealed class DynamicRoleAccessTests
{
    [Fact]
    public async Task Custom_roles_are_persisted_and_case_insensitive_duplicates_are_rejected()
    {
        var f = await Fixture.Create();
        var handler = new CreateAccessRoleHandler(f.Roles, f.Access, f.Clock);
        var result = await handler.Handle(new("Reception", AppRoles.Staff, ["students.view", "students.create"], f.Admin.Id), default);
        Assert.Equal("Reception", result.Name);
        Assert.Equal(AppRoles.Staff, result.BaseRole);
        Assert.False(result.IsSystem);
        Assert.True(result.IsActive);
        Assert.NotNull(await f.Roles.FindAsync("reception"));
        await Assert.ThrowsAsync<UserConflictException>(() => handler.Handle(new("RECEPTION", AppRoles.Teacher, [], f.Admin.Id), default));
        Assert.Equal(1, f.Roles.Saves);
    }

    [Theory]
    [InlineData("Bad role", AppRoles.Staff)]
    [InlineData("123Role", AppRoles.Staff)]
    [InlineData("Reception", AppRoles.Admin)]
    [InlineData("Reception", "Unknown")]
    public async Task Role_names_and_base_roles_are_validated(string name, string baseRole)
    {
        var f = await Fixture.Create();
        await Assert.ThrowsAsync<UserInputException>(() => new CreateAccessRoleHandler(f.Roles, f.Access, f.Clock)
            .Handle(new(name, baseRole, [], f.Admin.Id), default));
        Assert.Equal(0, f.Roles.Saves);
    }

    [Theory]
    [InlineData("students.view")]
    [InlineData("user-accounts.view")]
    public async Task Custom_student_roles_cannot_be_granted_other_peoples_records(string permission)
    {
        var f = await Fixture.Create();
        await Assert.ThrowsAsync<UserInputException>(() => new CreateAccessRoleHandler(f.Roles, f.Access, f.Clock)
            .Handle(new("Learner", AppRoles.Student, [permission], f.Admin.Id), default));
    }

    [Fact]
    public async Task Builtin_admin_is_immutable_and_builtin_roles_cannot_be_deactivated()
    {
        var f = await Fixture.Create();
        var handler = new UpdateAccessRoleHandler(f.Roles, f.Access, f.Clock);
        await Assert.ThrowsAsync<UserConflictException>(() => handler.Handle(new(AppRoles.Admin, 0, [], true, f.Admin.Id), default));
        var staff = await f.Roles.FindAsync(AppRoles.Staff);
        await Assert.ThrowsAsync<UserConflictException>(() => handler.Handle(new(AppRoles.Staff, 0, staff!.Permissions, false, f.Admin.Id), default));
        Assert.Equal(0, f.Roles.Saves);
    }

    [Fact]
    public async Task Status_only_delegate_can_deactivate_an_unchanged_role_without_edit_permission()
    {
        var f = await Fixture.Create();
        var operatorRole = new AccessRole("RoleOperator", AppRoles.Staff, false, ["access-control.view", "access-control.status"]);
        var targetRole = new AccessRole("Registrar", AppRoles.Staff, false, ["students.view", "students.create", "dashboard.view"]);
        await f.Roles.AddAsync(operatorRole); await f.Roles.AddAsync(targetRole);
        var actor = await f.AddUser(operatorRole.Name, operatorRole.BaseRole);
        var result = await new UpdateAccessRoleHandler(f.Roles, f.Access, f.Clock).Handle(new(targetRole.Name, 0,
            ["dashboard.view", "students.view", "students.create"], false, actor.Id), default);
        Assert.False(result.IsActive);
        Assert.Equal(targetRole.Name, f.Roles.DeactivatedRole);
        Assert.Equal(1, result.Revision);
        Assert.Equal(0, actor.SecurityVersion);
    }

    [Fact]
    public async Task Changing_both_permissions_and_status_requires_both_capabilities()
    {
        var f = await Fixture.Create();
        var operatorRole = new AccessRole("RoleOperator", AppRoles.Staff, false, ["access-control.view", "access-control.status"]);
        var targetRole = new AccessRole("Registrar", AppRoles.Staff, false, ["students.view"]);
        await f.Roles.AddAsync(operatorRole); await f.Roles.AddAsync(targetRole);
        var actor = await f.AddUser(operatorRole.Name, operatorRole.BaseRole);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new UpdateAccessRoleHandler(f.Roles, f.Access, f.Clock)
            .Handle(new(targetRole.Name, 0, ["students.view", "students.create"], false, actor.Id), default));
        Assert.True(targetRole.IsActive);
        Assert.Equal(0, targetRole.Revision);
    }

    [Fact]
    public async Task Role_updates_require_the_current_revision_and_preserve_prior_access_on_conflict()
    {
        var f = await Fixture.Create();
        var role = new AccessRole("Registrar", AppRoles.Staff, false, ["students.view"]);
        await f.Roles.AddAsync(role);
        var handler = new UpdateAccessRoleHandler(f.Roles, f.Access, f.Clock);
        await handler.Handle(new(role.Name, 0, ["students.view", "students.create"], true, f.Admin.Id), default);
        await Assert.ThrowsAsync<UserConflictException>(() => handler.Handle(new(role.Name, 0, [], true, f.Admin.Id), default));
        Assert.Contains("students.create", role.Permissions);
        Assert.Equal(1, role.Revision);
        using var db = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql("Host=localhost;Database=unused;Username=unused;Password=unused").Options);
        Assert.True(db.Model.FindEntityType(typeof(AccessRole))!.FindProperty(nameof(AccessRole.Revision))!.IsConcurrencyToken);
    }

    [Fact]
    public async Task Custom_role_user_creation_links_the_profile_kind_and_returns_the_base_role()
    {
        var f = await Fixture.Create();
        var role = new AccessRole("Reception", AppRoles.Staff, false, ["students.view"]);
        await f.Roles.AddAsync(role);
        var profile = f.Profiles.Add(AppRoles.Staff);
        var result = await new CreateAppUserHandler(f.Users, f.Hasher, f.Access, f.Profiles, f.Clock, f.Roles)
            .Handle(new("reception@example.test", "Reception user", role.Name, Fixture.Password, null, profile.Id, f.Admin.Id), default);
        Assert.Equal(role.Name, result.Role);
        Assert.Equal(AppRoles.Staff, result.BaseRole);
        Assert.Equal(profile.Id, result.StaffId);
        Assert.Equal(AppRoles.Staff, f.Profiles.LastKind);
        var user = await f.Users.GetByIdAsync(result.Id);
        Assert.Equal(AppRoles.Staff, user!.BaseRole);
        var token = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().ReadJwtToken(Fixture.Issuer().Issue(user).Value);
        Assert.Equal(role.Name, token.Claims.Single(claim => claim.Type == JwtClaimTypes.Role).Value);
        Assert.Equal(AppRoles.Staff, token.Claims.Single(claim => claim.Type == JwtClaimTypes.BaseRole).Value);
    }

    [Fact]
    public async Task A_user_account_delegate_cannot_create_modify_reset_or_deactivate_administrators()
    {
        var f = await Fixture.Create();
        var role = new AccessRole("UserOperator", AppRoles.Guardian, false,
            ["user-accounts.view", "user-accounts.create", "user-accounts.edit", "user-accounts.status"]);
        await f.Roles.AddAsync(role);
        var actor = await f.AddUser(role.Name, role.BaseRole);
        await Assert.ThrowsAsync<UserConflictException>(() => new CreateAppUserHandler(f.Users, f.Hasher, f.Access, f.Profiles, f.Clock, f.Roles)
            .Handle(new("otheradmin@example.test", "Other admin", AppRoles.Admin, Fixture.Password, ActorId: actor.Id), default));
        await Assert.ThrowsAsync<UserConflictException>(() => new UpdateAppUserHandler(f.Access, f.Profiles, f.Clock, f.Roles)
            .Handle(new(f.Admin.Id, 0, "Modified admin", AppRoles.Admin, null, null, actor.Id), default));
        await Assert.ThrowsAsync<UserConflictException>(() => new ResetAppUserPasswordHandler(f.Access, f.Hasher, f.Clock, f.Roles)
            .Handle(new(f.Admin.Id, 0, Fixture.Password + "new", actor.Id), default));
        await Assert.ThrowsAsync<UserConflictException>(() => new SetAppUserActiveHandler(f.Access, f.Clock, f.Roles)
            .Handle(new(f.Admin.Id, 0, false, actor.Id), default));
        Assert.True(f.Admin.IsActive);
        Assert.Equal(0, f.Admin.Revision);
    }

    [Fact]
    public async Task Grants_and_revocations_apply_to_an_existing_session_and_replace_forged_permission_claims()
    {
        var f = await Fixture.Create();
        var role = new AccessRole("Reception", AppRoles.Staff, false, ["students.view"]);
        await f.Roles.AddAsync(role);
        var user = await f.AddUser(role.Name, role.BaseRole);
        var principal = Principal(user);
        ((ClaimsIdentity)principal.Identity!).AddClaim(new(JwtClaimTypes.Permission, "access-control.edit"));
        var validator = new LocalAccessTokenSessionValidator(f.Users, f.Roles);
        Assert.True(await validator.IsCurrentAsync(principal, "unused"));
        Assert.True(principal.HasPermission("students", "view"));
        Assert.False(principal.HasPermission("students", "create"));
        Assert.False(principal.HasPermission("access-control", "edit"));
        role.Update(["students.view", "students.create"], true);
        Assert.True(await validator.IsCurrentAsync(principal, "unused"));
        Assert.True(principal.HasPermission("students", "create"));
        role.Update([], true);
        Assert.True(await validator.IsCurrentAsync(principal, "unused"));
        Assert.False(principal.HasPermission("students", "view"));
        Assert.Equal(0, user.SecurityVersion);
    }

    [Fact]
    public async Task Inactive_or_missing_roles_and_forged_base_role_claims_are_rejected()
    {
        var f = await Fixture.Create();
        var role = new AccessRole("Reception", AppRoles.Staff, false, ["students.view"]);
        await f.Roles.AddAsync(role);
        var user = await f.AddUser(role.Name, role.BaseRole);
        var validator = new LocalAccessTokenSessionValidator(f.Users, f.Roles);
        var forged = Principal(user);
        var identity = (ClaimsIdentity)forged.Identity!;
        identity.RemoveClaim(identity.FindFirst(JwtClaimTypes.BaseRole)!);
        identity.AddClaim(new(JwtClaimTypes.BaseRole, AppRoles.Admin));
        Assert.False(await validator.IsCurrentAsync(forged, "unused"));
        role.Update(role.Permissions, false);
        Assert.False(await validator.IsCurrentAsync(Principal(user), "unused"));
        var login = await new LoginHandler(f.Users, f.Hasher, Fixture.Issuer(), new InMemoryRefreshTokenStore(),
            new RefreshTokenFactory(Options.Create(new RefreshTokenOptions())), f.Clock, f.Roles).Handle(new(user.Email, Fixture.Password), default);
        Assert.Null(login);
        var missing = await f.AddUser("MissingRole", AppRoles.Staff);
        Assert.False(await validator.IsCurrentAsync(Principal(missing), "unused"));
    }

    [Fact]
    public async Task Http_session_validation_uses_identity_grants_instead_of_token_permissions()
    {
        var user = new AppUser("student@example.test", "Student user", "Learner", AppRoles.Student);
        user.SetInitialLinks(Guid.NewGuid(), null);
        var principal = Principal(user);
        ((ClaimsIdentity)principal.Identity!).AddClaim(new(JwtClaimTypes.Permission, "students.edit"));
        using var client = new HttpClient(new ReplyHandler()) { BaseAddress = new Uri("http://identity.example/") };
        Assert.True(await new HttpAccessTokenSessionValidator(new ClientFactory(client)).IsCurrentAsync(principal, "unused"));
        Assert.True(principal.HasPermission("student-portal", "view"));
        Assert.False(principal.HasPermission("students", "edit"));
        Assert.Single(principal.FindAll(JwtClaimTypes.BaseRole));
    }

    [Fact]
    public async Task Method_specific_permissions_do_not_treat_view_as_edit_or_create()
    {
        var user = new AppUser("viewer@example.test", "Viewer", AppRoles.Staff);
        var principal = Principal(user); principal.SetCurrentAccess(AppRoles.Staff, ["students.view"]);
        var http = new DefaultHttpContext(); http.Request.Method = "POST"; http.Request.Path = "/api/students";
        var handler = new PermissionAuthorizationHandler(new HttpContextAccessor { HttpContext = http });
        var write = new PermissionRequirement("students");
        var context = new AuthorizationHandlerContext([write], principal, http);
        await handler.HandleAsync(context);
        Assert.False(context.HasSucceeded);
        var view = new PermissionRequirement("students", "view");
        context = new AuthorizationHandlerContext([view], principal, http);
        await handler.HandleAsync(context);
        Assert.True(context.HasSucceeded);
    }

    private static ClaimsPrincipal Principal(AppUser user) => new(new ClaimsIdentity(new[]
    {
        new Claim("sub", user.Id.ToString()), new Claim(JwtClaimTypes.Role, user.Role),
        new Claim(JwtClaimTypes.BaseRole, user.BaseRole), new Claim(JwtClaimTypes.SecurityVersion, user.SecurityVersion.ToString()),
    }.Concat(user.StudentId is { } studentId ? new[] { new Claim(JwtClaimTypes.StudentId, studentId.ToString()) } : [])
        .Concat(user.StaffId is { } staffId ? new[] { new Claim(JwtClaimTypes.StaffId, staffId.ToString()) } : []), "test"));

    private sealed class Fixture
    {
        public const string Password = "testing-password-2026";
        public InMemoryAppUserStore Users { get; } = new();
        public FakeRoles Roles { get; } = new();
        public FakeProfiles Profiles { get; } = new();
        public PasswordHasher<AppUser> Hasher { get; } = new();
        public TimeProvider Clock { get; } = TimeProvider.System;
        public FakeAccess Access { get; private set; } = null!;
        public AppUser Admin { get; private set; } = null!;
        public static async Task<Fixture> Create()
        {
            var f = new Fixture(); f.Access = new FakeAccess(f.Users); f.Admin = await f.AddUser(AppRoles.Admin, AppRoles.Admin); return f;
        }
        public async Task<AppUser> AddUser(string role, string baseRole)
        {
            var user = new AppUser(Guid.NewGuid().ToString("N") + "@example.test", "Test " + role, role, baseRole);
            user.SetPasswordHash(Hasher.HashPassword(user, Password)); await Users.AddAsync(user); return user;
        }
        public static JwtTokenIssuer Issuer() => new(Options.Create(new JwtOptions
        { Issuer = "Tests", Audience = "Tests.Web", SigningKey = "unit-test-key-that-is-longer-than-thirty-two-bytes", AccessTokenLifetimeMinutes = 15 }));
    }
    private sealed class FakeRoles : IRoleAccessStore
    {
        private readonly List<AccessRole> roles = AppRoles.All.Select(name => new AccessRole(name, name, true, PermissionCatalog.PermissionsForBaseRole(name))).ToList();
        public int Saves { get; private set; }
        public string? DeactivatedRole { get; private set; }
        public Task<IReadOnlyList<AccessRole>> ListAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<AccessRole>>(roles.ToArray());
        public Task<AccessRole?> FindAsync(string name, bool forUpdate = false, CancellationToken ct = default) =>
            Task.FromResult(roles.SingleOrDefault(role => string.Equals(role.Name, name, StringComparison.OrdinalIgnoreCase)));
        public Task AddAsync(AccessRole role, CancellationToken ct = default) { roles.Add(role); return Task.CompletedTask; }
        public Task SaveAsync(string? deactivateRole, DateTimeOffset now, CancellationToken ct = default)
        { Saves++; DeactivatedRole = deactivateRole; return Task.CompletedTask; }
    }
    private sealed class FakeAccess(InMemoryAppUserStore users) : IUserAccessStore
    {
        private readonly UserAdministrationState state = new();
        public Task<UserAdministrationState> AdministrationForUpdateAsync(CancellationToken ct) => Task.FromResult(state);
        public Task<AppUser?> UserForUpdateAsync(Guid id, CancellationToken ct) => users.GetByIdAsync(id, ct);
        public async Task<int> ActiveAdministratorCountAsync(CancellationToken ct) => (await users.ListAsync(ct)).Count(user => user.Role == AppRoles.Admin && user.IsActive);
        public Task SaveAsync(Guid? revokeUserId, DateTimeOffset now, CancellationToken ct) => Task.CompletedTask;
    }
    private sealed class FakeProfiles : IAccountProfileDirectory
    {
        private readonly Dictionary<Guid, AccountProfile> records = [];
        public string? LastKind { get; private set; }
        public AccountProfile Add(string kind)
        { var value = new AccountProfile(Guid.NewGuid(), "TEST-PROFILE", "Test profile", kind, true); records.Add(value.Id, value); return value; }
        public Task<AccountProfile?> GetAsync(string role, Guid id, CancellationToken ct)
        { LastKind = role; return Task.FromResult(records.GetValueOrDefault(id)); }
        public Task<IReadOnlyList<AccountProfile>> SearchAsync(string role, string search, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<AccountProfile>>(records.Values.Where(profile => profile.Kind == role).ToArray());
    }
    private sealed class ReplyHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent("{\"active\":true,\"baseRole\":\"Student\",\"permissions\":[\"student-portal.view\"]}", Encoding.UTF8, "application/json") });
    }
    private sealed class ClientFactory(HttpClient client) : IHttpClientFactory
    { public HttpClient CreateClient(string name) => client; }
}
