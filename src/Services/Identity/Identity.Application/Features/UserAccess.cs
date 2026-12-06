using Coaching.BuildingBlocks.Security;
using Coaching.Identity.Domain;
using MediatR;
using Microsoft.AspNetCore.Identity;

namespace Coaching.Identity.Application.Features;

public sealed record SearchAccountProfilesQuery(string? Role, string? Search) : IRequest<IReadOnlyList<AccountProfile>>;
public sealed class SearchAccountProfilesHandler(IAccountProfileDirectory directory, IRoleAccessStore? roles = null)
    : IRequestHandler<SearchAccountProfilesQuery, IReadOnlyList<AccountProfile>>
{
    public async Task<IReadOnlyList<AccountProfile>> Handle(SearchAccountProfilesQuery query, CancellationToken ct)
    {
        var role = (await RoleAccessRules.ResolveAsync(roles, query.Role, ct)).BaseRole;
        if (role is not (AppRoles.Student or AppRoles.Teacher or AppRoles.Staff))
            throw new UserInputException("Choose Student, Teacher, or Office staff to search profiles.");
        var search = query.Search?.Trim() ?? "";
        if (search.Length is < 2 or > 100) throw new UserInputException("Enter 2 to 100 characters to search profiles.");
        return await directory.SearchAsync(role, search, ct);
    }
}

public sealed record UpdateAppUserCommand(Guid Id, int Revision, string? FullName, string? Role,
    Guid? StudentId, Guid? StaffId, Guid ActorId) : IRequest<AppUserResponse>;
public sealed class UpdateAppUserHandler(IUserAccessStore store, IAccountProfileDirectory profiles, TimeProvider clock, IRoleAccessStore? roles = null)
    : IRequestHandler<UpdateAppUserCommand, AppUserResponse>
{
    public async Task<AppUserResponse> Handle(UpdateAppUserCommand command, CancellationToken ct)
    {
        var name = UserInput.NormalizeFullName(command.FullName);
        var definition = await RoleAccessRules.ResolveAsync(roles, command.Role, ct);
        var role = definition.Name;
        var administration = await store.AdministrationForUpdateAsync(ct);
        var actor = await RoleAccessRules.RequirePermissionAsync(store, roles, command.ActorId, "user-accounts.edit", ct);
        var user = await UserAccessRules.UserAsync(store, command.Id, command.Revision, ct);
        RoleAccessRules.ProtectAdministrator(actor, user.Role);
        RoleAccessRules.ProtectAdministrator(actor, role);
        if (user.Id == command.ActorId && !UserAccessRules.SameRole(user.Role, role)) throw new UserConflictException("You cannot change your own administrator role.");
        if (user.IsActive && UserAccessRules.SameRole(user.Role, AppRoles.Admin) && role != AppRoles.Admin
            && await store.ActiveAdministratorCountAsync(ct) <= 1)
            throw new UserConflictException("Keep at least one active administrator.");
        await UserAccessRules.ValidateLinksAsync(profiles, definition.BaseRole, command.StudentId, command.StaffId, user, ct);
        if (user.UpdateProfile(name, role, command.StudentId, command.StaffId, definition.BaseRole))
        {
            administration.Revision = checked(administration.Revision + 1);
            await store.SaveAsync(user.Id, clock.GetUtcNow(), ct);
        }
        return AppUserResponse.From(user);
    }
}

public sealed record SetAppUserActiveCommand(Guid Id, int Revision, bool IsActive, Guid ActorId) : IRequest<AppUserResponse>;
public sealed class SetAppUserActiveHandler(IUserAccessStore store, TimeProvider clock, IRoleAccessStore? roles = null)
    : IRequestHandler<SetAppUserActiveCommand, AppUserResponse>
{
    public async Task<AppUserResponse> Handle(SetAppUserActiveCommand command, CancellationToken ct)
    {
        var administration = await store.AdministrationForUpdateAsync(ct);
        var actor = await RoleAccessRules.RequirePermissionAsync(store, roles, command.ActorId, "user-accounts.status", ct);
        var user = await UserAccessRules.UserAsync(store, command.Id, command.Revision, ct);
        RoleAccessRules.ProtectAdministrator(actor, user.Role);
        if (!command.IsActive && user.Id == command.ActorId) throw new UserConflictException("You cannot deactivate your own account.");
        if (!command.IsActive && user.IsActive && UserAccessRules.SameRole(user.Role, AppRoles.Admin) && await store.ActiveAdministratorCountAsync(ct) <= 1)
            throw new UserConflictException("Keep at least one active administrator.");
        if (user.SetActive(command.IsActive))
        {
            administration.Revision = checked(administration.Revision + 1);
            await store.SaveAsync(user.Id, clock.GetUtcNow(), ct);
        }
        return AppUserResponse.From(user);
    }
}

public sealed record ResetAppUserPasswordCommand(Guid Id, int Revision, string? NewPassword, Guid ActorId) : IRequest<AppUserResponse>;
public sealed class ResetAppUserPasswordHandler(IUserAccessStore store, IPasswordHasher<AppUser> hasher, TimeProvider clock, IRoleAccessStore? roles = null)
    : IRequestHandler<ResetAppUserPasswordCommand, AppUserResponse>
{
    public async Task<AppUserResponse> Handle(ResetAppUserPasswordCommand command, CancellationToken ct)
    {
        UserInput.ValidatePassword(command.NewPassword);
        var administration = await store.AdministrationForUpdateAsync(ct);
        var actor = await RoleAccessRules.RequirePermissionAsync(store, roles, command.ActorId, "user-accounts.edit", ct);
        var user = await UserAccessRules.UserAsync(store, command.Id, command.Revision, ct);
        RoleAccessRules.ProtectAdministrator(actor, user.Role);
        user.ResetPasswordHash(hasher.HashPassword(user, command.NewPassword!));
        administration.Revision = checked(administration.Revision + 1);
        await store.SaveAsync(user.Id, clock.GetUtcNow(), ct);
        return AppUserResponse.From(user);
    }
}

internal static class UserAccessRules
{
    public static bool SameRole(string stored, string role) =>
        string.Equals(stored.Trim(), role, StringComparison.OrdinalIgnoreCase);

    public static async Task RequireAdministratorAsync(IUserAccessStore store, Guid id, CancellationToken ct)
    {
        var actor = id == Guid.Empty ? null : await store.UserForUpdateAsync(id, ct);
        if (actor is null || !actor.IsActive || !SameRole(actor.Role, AppRoles.Admin)) throw new UnauthorizedAccessException();
    }
    public static async Task<AppUser> UserAsync(IUserAccessStore store, Guid id, int revision, CancellationToken ct)
    {
        if (id == Guid.Empty) throw new UserInputException("Choose a valid user account.");
        var user = await store.UserForUpdateAsync(id, ct) ?? throw new UserNotFoundException("User account was not found.");
        if (revision < 0 || user.Revision != revision || user.Revision == int.MaxValue || user.SecurityVersion == int.MaxValue)
            throw new UserConflictException("This account changed. Reload it before saving again.");
        return user;
    }
    public static async Task ValidateLinksAsync(IAccountProfileDirectory directory, string role, Guid? studentId,
        Guid? staffId, AppUser? previous, CancellationToken ct)
    {
        if (studentId == Guid.Empty || staffId == Guid.Empty) throw new UserInputException("Choose a valid profile.");
        Guid? profileId;
        if (role == AppRoles.Student)
        {
            if (staffId is not null) throw new UserInputException("Student accounts can link only to student profiles.");
            profileId = studentId;
        }
        else if (role is AppRoles.Teacher or AppRoles.Staff)
        {
            if (studentId is not null) throw new UserInputException("Teacher and Office staff accounts can link only to staff profiles.");
            profileId = staffId;
        }
        else
        {
            if (studentId is not null || staffId is not null) throw new UserInputException("This role does not use a student or staff profile link.");
            return;
        }
        var unchanged = previous is not null && SameRole(previous.BaseRole, role) && previous.StudentId == studentId && previous.StaffId == staffId;
        if (unchanged) return; // Existing unlinked legacy accounts and retained inactive profiles remain manageable.
        if (profileId is null) throw new UserInputException("Choose the existing profile belonging to this user.");
        var profile = await directory.GetAsync(role, profileId.Value, ct);
        if (profile is null || !profile.IsActive || profile.Kind != role)
            throw new UserInputException("Choose an active profile matching the selected role.");
    }
}
