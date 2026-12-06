using System.Net;
using System.Security.Claims;
using System.Text;
using Coaching.BuildingBlocks.Security;
using Coaching.Identity.Application;
using Coaching.Identity.Application.Features;
using Coaching.Identity.Domain;
using Coaching.Identity.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coaching.Identity.Tests;

public sealed class UserAccountManagementTests
{
    private const string Password = "Unit-test-password-2026";

    [Theory]
    [InlineData(AppRoles.Student)]
    [InlineData(AppRoles.Teacher)]
    [InlineData(AppRoles.Staff)]
    public async Task New_operational_accounts_require_a_matching_profile(string role)
    {
        var f = await Fixture.Create();
        await Assert.ThrowsAsync<UserInputException>(() => f.Creator.Handle(
            new CreateAppUserCommand("person@example.test", "Test person", role, Password, ActorId: f.Admin.Id), default));
        Assert.Single(await f.Users.ListAsync());
    }

    [Theory]
    [InlineData(AppRoles.Student)]
    [InlineData(AppRoles.Teacher)]
    [InlineData(AppRoles.Staff)]
    public async Task New_accounts_link_to_verified_profiles_and_return_no_credentials(string role)
    {
        var f = await Fixture.Create(); var profile = f.Profiles.Add(role);
        var result = await f.Creator.Handle(new CreateAppUserCommand(" PERSON@example.test ", "Test person", role,
            Password, role == AppRoles.Student ? profile.Id : null, role == AppRoles.Student ? null : profile.Id, f.Admin.Id), default);
        Assert.Equal("person@example.test", result.Email);
        Assert.Equal(role == AppRoles.Student ? profile.Id : null, result.StudentId);
        Assert.Equal(role == AppRoles.Student ? null : profile.Id, result.StaffId);
        Assert.True(result.IsActive);
        var stored = await f.Users.GetByIdAsync(result.Id);
        Assert.NotNull(stored); Assert.NotEqual(Password, stored.PasswordHash);
        Assert.Equal(PasswordVerificationResult.Success, f.Hasher.VerifyHashedPassword(stored, stored.PasswordHash, Password));
        Assert.DoesNotContain(typeof(AppUserResponse).GetProperties(), property => property.Name.Contains("Password"));
        Assert.Equal(1, f.Access.State.Revision);
    }

    [Fact]
    public async Task Inactive_or_wrong_kind_profile_cannot_create_a_teacher_account()
    {
        var f = await Fixture.Create(); var wrong = f.Profiles.Add(AppRoles.Staff); var inactive = f.Profiles.Add(AppRoles.Teacher, false);
        foreach (var id in new[] { wrong.Id, inactive.Id })
            await Assert.ThrowsAsync<UserInputException>(() => f.Creator.Handle(new CreateAppUserCommand(
                "teacher@example.test", "Test teacher", AppRoles.Teacher, Password, null, id, f.Admin.Id), default));
    }

    [Fact]
    public async Task Role_change_invalidates_existing_sessions_and_advances_global_revision()
    {
        var f = await Fixture.Create(); var target = await f.AddUser(AppRoles.Accountant);
        var response = await new UpdateAppUserHandler(f.Access, f.Profiles, f.Clock).Handle(
            new UpdateAppUserCommand(target.Id, 0, target.FullName, AppRoles.Admin, null, null, f.Admin.Id), default);
        Assert.Equal(AppRoles.Admin, response.Role); Assert.Equal(1, response.Revision);
        Assert.Equal(1, target.SecurityVersion); Assert.Equal(target.Id, f.Access.RevokedUser);
        Assert.Equal(1, f.Access.State.Revision);
    }

    [Fact]
    public async Task Administrator_cannot_deactivate_or_demote_their_own_account()
    {
        var f = await Fixture.Create();
        await Assert.ThrowsAsync<UserConflictException>(() => new SetAppUserActiveHandler(f.Access, f.Clock).Handle(
            new SetAppUserActiveCommand(f.Admin.Id, 0, false, f.Admin.Id), default));
        await Assert.ThrowsAsync<UserConflictException>(() => new UpdateAppUserHandler(f.Access, f.Profiles, f.Clock).Handle(
            new UpdateAppUserCommand(f.Admin.Id, 0, f.Admin.FullName, AppRoles.Accountant, null, null, f.Admin.Id), default));
        Assert.True(f.Admin.IsActive); Assert.Equal(AppRoles.Admin, f.Admin.Role);
    }

    [Fact]
    public async Task A_demoted_administrator_cannot_finish_an_administration_operation()
    {
        var f = await Fixture.Create(); var target = await f.AddUser(AppRoles.Accountant);
        f.Admin.UpdateProfile(f.Admin.FullName, AppRoles.Accountant, null, null);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new SetAppUserActiveHandler(f.Access, f.Clock).Handle(
            new SetAppUserActiveCommand(target.Id, 0, false, f.Admin.Id), default));
        Assert.True(target.IsActive);
    }

    [Fact]
    public async Task Deactivation_and_password_reset_invalidate_token_versions()
    {
        var f = await Fixture.Create(); var target = await f.AddUser(AppRoles.Accountant);
        await new SetAppUserActiveHandler(f.Access, f.Clock).Handle(new(target.Id, 0, false, f.Admin.Id), default);
        Assert.False(target.IsActive); Assert.Equal(1, target.SecurityVersion); Assert.Equal(target.Id, f.Access.RevokedUser);
        await new SetAppUserActiveHandler(f.Access, f.Clock).Handle(new(target.Id, 1, true, f.Admin.Id), default);
        var oldHash = target.PasswordHash;
        await new ResetAppUserPasswordHandler(f.Access, f.Hasher, f.Clock).Handle(new(target.Id, 2, Password + "-new", f.Admin.Id), default);
        Assert.True(target.IsActive); Assert.Equal(3, target.SecurityVersion); Assert.NotEqual(oldHash, target.PasswordHash);
    }

    [Fact]
    public async Task Existing_legacy_unlinked_account_can_be_managed_without_fabricating_a_profile()
    {
        var f = await Fixture.Create(); var target = await f.AddUser(AppRoles.Teacher);
        var result = await new UpdateAppUserHandler(f.Access, f.Profiles, f.Clock).Handle(
            new(target.Id, 0, "Updated legacy teacher", AppRoles.Teacher, null, null, f.Admin.Id), default);
        Assert.Null(result.StaffId); Assert.Equal("Updated legacy teacher", result.FullName);
    }

    [Theory]
    [InlineData(" student ", AppRoles.Student)]
    [InlineData("teacher", AppRoles.Teacher)]
    [InlineData("STAFF", AppRoles.Staff)]
    public async Task Legacy_role_casing_keeps_an_existing_unlinked_account_manageable(string storedRole, string canonicalRole)
    {
        var f = await Fixture.Create(); var target = await f.AddUser(storedRole);
        var result = await new UpdateAppUserHandler(f.Access, f.Profiles, f.Clock).Handle(
            new(target.Id, 0, "Updated legacy account", canonicalRole, null, null, f.Admin.Id), default);
        Assert.Equal(canonicalRole, result.Role);
        Assert.Null(result.StudentId); Assert.Null(result.StaffId);
    }

    [Theory]
    [InlineData(" student ", AppRoles.Student)]
    [InlineData("teacher", AppRoles.Teacher)]
    [InlineData("STAFF", AppRoles.Staff)]
    [InlineData("unknown-legacy-role", "unknown-legacy-role")]
    public void Safe_user_response_canonicalizes_known_legacy_roles_without_hiding_unknown_roles(string storedRole, string expected)
    {
        var user = new AppUser("legacy@example.test", "Legacy user", storedRole);
        var response = AppUserResponse.From(user);
        Assert.Equal(expected, response.Role);
        Assert.Equal(0, user.SecurityVersion);
    }

    [Fact]
    public async Task Changing_student_link_requires_a_new_active_profile()
    {
        var f = await Fixture.Create(); var target = await f.AddUser(AppRoles.Student);
        var oldProfile = f.Profiles.Add(AppRoles.Student); target.SetInitialLinks(oldProfile.Id, null);
        var inactive = f.Profiles.Add(AppRoles.Student, false);
        await Assert.ThrowsAsync<UserInputException>(() => new UpdateAppUserHandler(f.Access, f.Profiles, f.Clock).Handle(
            new(target.Id, 0, target.FullName, AppRoles.Student, inactive.Id, null, f.Admin.Id), default));
        Assert.Equal(oldProfile.Id, target.StudentId);
    }

    [Fact]
    public async Task Stale_user_revision_cannot_overwrite_a_later_change()
    {
        var f = await Fixture.Create(); var target = await f.AddUser(AppRoles.Accountant);
        target.UpdateProfile("New name", AppRoles.Accountant, null, null);
        await Assert.ThrowsAsync<UserConflictException>(() => new SetAppUserActiveHandler(f.Access, f.Clock).Handle(
            new(target.Id, 0, false, f.Admin.Id), default));
        Assert.True(target.IsActive);
    }

    [Fact]
    public async Task Refresh_token_from_before_password_reset_cannot_rotate_even_if_a_race_left_it_unrevoked()
    {
        var f = await Fixture.Create(); var user = await f.AddUser(AppRoles.Accountant);
        var refresh = new InMemoryRefreshTokenStore(); var factory = new DeterministicRefreshTokenFactory();
        var token = factory.Create(f.Clock.GetUtcNow());
        await refresh.AddAsync(new RefreshToken(user.Id, token.Hash, token.ExpiresAt, user.SecurityVersion));
        user.ResetPasswordHash("new-hash-after-racing-reset");
        var result = await new RefreshSessionHandler(f.Users, refresh, factory, new RecordingTokenIssuer(), f.Clock)
            .Handle(new RefreshSessionCommand(token.Value), default);
        Assert.Null(result); Assert.Single(refresh.Tokens); Assert.False(refresh.Tokens[0].IsActive(f.Clock.GetUtcNow()));
    }

    [Fact]
    public void Administration_and_user_revisions_are_real_database_concurrency_tokens()
    {
        using var db = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql("Host=localhost;Database=unused;Username=unused;Password=unused").Options);
        Assert.True(db.Model.FindEntityType(typeof(UserAdministrationState))!.FindProperty(nameof(UserAdministrationState.Revision))!.IsConcurrencyToken);
        Assert.True(db.Model.FindEntityType(typeof(AppUser))!.FindProperty(nameof(AppUser.Revision))!.IsConcurrencyToken);
        Assert.Contains(db.Model.FindEntityType(typeof(AppUser))!.GetIndexes(), index => index.IsUnique && index.Properties.Any(property => property.Name == nameof(AppUser.StudentId)));
        Assert.Contains(db.Model.FindEntityType(typeof(AppUser))!.GetIndexes(), index => index.IsUnique && index.Properties.Any(property => property.Name == nameof(AppUser.StaffId)));
    }

    private sealed class Fixture
    {
        public InMemoryAppUserStore Users { get; } = new();
        public FakeProfiles Profiles { get; } = new();
        public PasswordHasher<AppUser> Hasher { get; } = new();
        public TimeProvider Clock { get; } = new FixedTimeProvider(new DateTimeOffset(2026, 12, 5, 6, 0, 0, TimeSpan.Zero));
        public FakeAccess Access { get; private set; } = null!;
        public AppUser Admin { get; private set; } = null!;
        public CreateAppUserHandler Creator => new(Users, Hasher, Access, Profiles, Clock);
        public static async Task<Fixture> Create()
        {
            var f = new Fixture(); f.Access = new FakeAccess(f.Users); f.Admin = await f.AddUser(AppRoles.Admin); return f;
        }
        public async Task<AppUser> AddUser(string role)
        {
            var user = new AppUser(Guid.NewGuid().ToString("N") + "@example.test", "Test " + role, role);
            user.SetPasswordHash(Hasher.HashPassword(user, Password)); await Users.AddAsync(user); return user;
        }
    }
    private sealed class FakeAccess(InMemoryAppUserStore users) : IUserAccessStore
    {
        public UserAdministrationState State { get; } = new();
        public Guid? RevokedUser { get; private set; }
        public Task<UserAdministrationState> AdministrationForUpdateAsync(CancellationToken ct) => Task.FromResult(State);
        public Task<AppUser?> UserForUpdateAsync(Guid id, CancellationToken ct) => users.GetByIdAsync(id, ct);
        public async Task<int> ActiveAdministratorCountAsync(CancellationToken ct) => (await users.ListAsync(ct)).Count(user => user.IsActive && user.Role == AppRoles.Admin);
        public Task SaveAsync(Guid? revokeUserId, DateTimeOffset now, CancellationToken ct) { RevokedUser = revokeUserId; return Task.CompletedTask; }
    }
    private sealed class FakeProfiles : IAccountProfileDirectory
    {
        private readonly Dictionary<Guid, AccountProfile> records = [];
        public AccountProfile Add(string kind, bool active = true)
        { var profile = new AccountProfile(Guid.NewGuid(), "TEST-01", "Test profile", kind, active); records.Add(profile.Id, profile); return profile; }
        public Task<AccountProfile?> GetAsync(string role, Guid id, CancellationToken ct) => Task.FromResult(records.GetValueOrDefault(id));
        public Task<IReadOnlyList<AccountProfile>> SearchAsync(string role, string search, CancellationToken ct) => Task.FromResult<IReadOnlyList<AccountProfile>>(records.Values.Where(profile => profile.Kind == role).ToArray());
    }
}

public sealed class CurrentAccessSessionTests
{
    [Fact]
    public async Task Untouched_legacy_version_zero_token_remains_valid_but_a_reset_invalidates_it()
    {
        var users = new InMemoryAppUserStore(); var user = new AppUser("legacy@example.test", "Legacy admin", AppRoles.Admin);
        await users.AddAsync(user); var validator = new LocalAccessTokenSessionValidator(users);
        var legacy = Principal(user, version: null);
        Assert.True(await validator.IsCurrentAsync(legacy, "unused"));
        user.ResetPasswordHash("replacement-hash");
        Assert.False(await validator.IsCurrentAsync(legacy, "unused"));
        Assert.True(await validator.IsCurrentAsync(Principal(user, "1"), "unused"));
    }

    [Fact]
    public async Task Role_profile_and_active_status_are_checked_against_current_identity_state()
    {
        var users = new InMemoryAppUserStore(); var user = new AppUser("student@example.test", "Test student", AppRoles.Student);
        user.SetInitialLinks(Guid.NewGuid(), null); await users.AddAsync(user);
        var validator = new LocalAccessTokenSessionValidator(users);
        Assert.True(await validator.IsCurrentAsync(Principal(user, "0"), "unused"));
        var wrongOwner = Principal(user, "0");
        var identity = (ClaimsIdentity)wrongOwner.Identity!;
        identity.RemoveClaim(identity.FindFirst(JwtClaimTypes.StudentId)!);
        identity.AddClaim(new Claim(JwtClaimTypes.StudentId, Guid.NewGuid().ToString()));
        Assert.False(await validator.IsCurrentAsync(wrongOwner, "unused"));
        var wrongRole = Principal(user, "0"); ((ClaimsIdentity)wrongRole.Identity!).AddClaim(new Claim(JwtClaimTypes.Role, AppRoles.Admin));
        Assert.False(await validator.IsCurrentAsync(wrongRole, "unused"));
        user.SetActive(false);
        Assert.False(await validator.IsCurrentAsync(Principal(user, "1"), "unused"));
    }

    [Theory]
    [InlineData(200, "{\"active\":true,\"baseRole\":\"Admin\",\"permissions\":[]}", true)]
    [InlineData(200, "{\"active\":true}", false)]
    [InlineData(200, "{\"active\":true,\"baseRole\":\"Admin\",\"permissions\":[\"unsupported.permission\"]}", false)]
    [InlineData(200, "{\"active\":false}", false)]
    [InlineData(200, "<html>not the identity API</html>", false)]
    [InlineData(401, "{}", false)]
    [InlineData(503, "{}", false)]
    public async Task Http_session_validation_requires_an_explicit_current_identity_response(int status, string body, bool expected)
    {
        string? forwarded = null;
        using var client = new HttpClient(new ReplyHandler(request =>
        {
            forwarded = request.Headers.Authorization?.ToString();
            Assert.Equal("/api/auth/session-state", request.RequestUri!.AbsolutePath);
            return new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        })) { BaseAddress = new Uri("http://identity.example/") };
        var user = new AppUser("test@example.test", "Test user", AppRoles.Admin);
        var valid = await new HttpAccessTokenSessionValidator(new ClientFactory(client)).IsCurrentAsync(Principal(user, "0"), "test-access-token");
        Assert.Equal(expected, valid); Assert.Equal("Bearer test-access-token", forwarded);
    }

    [Fact]
    public async Task Unreachable_identity_fails_closed()
    {
        using var client = new HttpClient(new ReplyHandler(_ => throw new HttpRequestException("Unavailable"))) { BaseAddress = new Uri("http://identity.example/") };
        var user = new AppUser("test@example.test", "Test user", AppRoles.Admin);
        Assert.False(await new HttpAccessTokenSessionValidator(new ClientFactory(client)).IsCurrentAsync(Principal(user, "0"), "test"));
    }

    [Fact]
    public void Issued_token_carries_verified_ownership_and_security_version()
    {
        var user = new AppUser("student@example.test", "Test student", AppRoles.Student);
        user.SetInitialLinks(Guid.NewGuid(), null); user.UpdateProfile("Updated student", user.Role, user.StudentId, null);
        var issuer = new JwtTokenIssuer(Options.Create(new JwtOptions { Issuer = "Tests", Audience = "Tests.Web",
            SigningKey = "unit-test-key-that-is-longer-than-thirty-two-bytes", AccessTokenLifetimeMinutes = 15 }));
        var token = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().ReadJwtToken(issuer.Issue(user).Value);
        Assert.Equal(user.StudentId.ToString(), token.Claims.Single(claim => claim.Type == JwtClaimTypes.StudentId).Value);
        Assert.Equal("1", token.Claims.Single(claim => claim.Type == JwtClaimTypes.SecurityVersion).Value);
    }

    private static ClaimsPrincipal Principal(AppUser user, string? version)
    {
        var claims = new List<Claim> { new("sub", user.Id.ToString()), new(JwtClaimTypes.Role, user.Role) };
        if (version is not null) claims.Add(new(JwtClaimTypes.SecurityVersion, version));
        if (user.StudentId is { } studentId) claims.Add(new(JwtClaimTypes.StudentId, studentId.ToString()));
        if (user.StaffId is { } staffId) claims.Add(new(JwtClaimTypes.StaffId, staffId.ToString()));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }
    private sealed class ReplyHandler(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(reply(request));
    }
    private sealed class ClientFactory(HttpClient client) : IHttpClientFactory
    { public HttpClient CreateClient(string name) => client; }
}
