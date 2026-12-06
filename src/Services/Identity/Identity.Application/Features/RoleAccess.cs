using System.Text.RegularExpressions;
using Coaching.BuildingBlocks.Security;
using Coaching.Identity.Domain;
using MediatR;

namespace Coaching.Identity.Application.Features;

public sealed record AccessRoleResponse(string Name, string BaseRole, bool IsSystem, bool IsActive, int Revision, IReadOnlyList<string> Permissions)
{
    public static AccessRoleResponse From(AccessRole role) => new(role.Name, role.BaseRole, role.IsSystem, role.IsActive, role.Revision,
        role.Name == AppRoles.Admin ? PermissionCatalog.AllPermissions : role.Permissions);
}
public sealed record AccessRoleOption(string Name, string BaseRole, bool IsSystem, bool IsActive);
public sealed record AccessCoordinator(Guid Id, string FullName, string Role);
public sealed record AccessRolesResponse(IReadOnlyList<FeaturePermissionDefinition> Features, IReadOnlyList<AccessRoleResponse> Roles);
public sealed record GetAccessRolesQuery : IRequest<AccessRolesResponse>;
public sealed class GetAccessRolesHandler(IRoleAccessStore roles) : IRequestHandler<GetAccessRolesQuery, AccessRolesResponse>
{
    public async Task<AccessRolesResponse> Handle(GetAccessRolesQuery query, CancellationToken ct) =>
        new(PermissionCatalog.Features, (await roles.ListAsync(ct)).Select(AccessRoleResponse.From).ToArray());
}

public sealed record GetAccessRoleOptionsQuery : IRequest<IReadOnlyList<AccessRoleOption>>;
public sealed class GetAccessRoleOptionsHandler(IRoleAccessStore roles) : IRequestHandler<GetAccessRoleOptionsQuery, IReadOnlyList<AccessRoleOption>>
{
    public async Task<IReadOnlyList<AccessRoleOption>> Handle(GetAccessRoleOptionsQuery query, CancellationToken ct) =>
        (await roles.ListAsync(ct)).Where(role => role.IsActive).Select(role => new AccessRoleOption(role.Name, role.BaseRole, role.IsSystem, role.IsActive)).ToArray();
}

public sealed record GetAccessCoordinatorsQuery : IRequest<IReadOnlyList<AccessCoordinator>>;
public sealed class GetAccessCoordinatorsHandler(IAppUserStore users, IRoleAccessStore roles)
    : IRequestHandler<GetAccessCoordinatorsQuery, IReadOnlyList<AccessCoordinator>>
{
    public async Task<IReadOnlyList<AccessCoordinator>> Handle(GetAccessCoordinatorsQuery query, CancellationToken ct)
    {
        var active = (await roles.ListAsync(ct)).Where(role => role.IsActive && role.BaseRole is AppRoles.Teacher or AppRoles.Admin)
            .Select(role => role.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (await users.ListAsync(ct)).Where(user => user.IsActive && active.Contains(user.Role))
            .OrderBy(user => user.FullName).ThenBy(user => user.Id)
            .Select(user => new AccessCoordinator(user.Id, user.FullName, user.Role)).ToArray();
    }
}

public sealed record CreateAccessRoleCommand(string? Name, string? BaseRole, IReadOnlyList<string>? Permissions, Guid ActorId) : IRequest<AccessRoleResponse>;
public sealed class CreateAccessRoleHandler(IRoleAccessStore roles, IUserAccessStore users, TimeProvider clock)
    : IRequestHandler<CreateAccessRoleCommand, AccessRoleResponse>
{
    public async Task<AccessRoleResponse> Handle(CreateAccessRoleCommand command, CancellationToken ct)
    {
        var administration = await users.AdministrationForUpdateAsync(ct);
        await RoleAccessRules.RequirePermissionAsync(users, roles, command.ActorId, "access-control.create", ct);
        var name = RoleAccessRules.Name(command.Name);
        string baseRole;
        try { baseRole = AppRoles.Normalize(command.BaseRole); }
        catch (ArgumentOutOfRangeException) { throw new UserInputException("Choose a valid base role."); }
        if (baseRole == AppRoles.Admin) throw new UserInputException("Custom roles cannot use the administrator base role.");
        if (await roles.FindAsync(name, ct: ct) is not null) throw new UserConflictException("A role with this name already exists.");
        var permissions = RoleAccessRules.Permissions(baseRole, command.Permissions);
        var role = new AccessRole(name, baseRole, false, permissions);
        await roles.AddAsync(role, ct);
        administration.Revision = checked(administration.Revision + 1);
        await roles.SaveAsync(null, clock.GetUtcNow(), ct);
        return AccessRoleResponse.From(role);
    }
}

public sealed record UpdateAccessRoleCommand(string Name, int Revision, IReadOnlyList<string>? Permissions, bool IsActive, Guid ActorId) : IRequest<AccessRoleResponse>;
public sealed class UpdateAccessRoleHandler(IRoleAccessStore roles, IUserAccessStore users, TimeProvider clock)
    : IRequestHandler<UpdateAccessRoleCommand, AccessRoleResponse>
{
    public async Task<AccessRoleResponse> Handle(UpdateAccessRoleCommand command, CancellationToken ct)
    {
        var administration = await users.AdministrationForUpdateAsync(ct);
        var role = await roles.FindAsync(RoleAccessRules.Name(command.Name), true, ct)
            ?? throw new UserNotFoundException("Role was not found.");
        if (role.Name == AppRoles.Admin) throw new UserConflictException("The administrator role always retains full access.");
        if (command.Revision < 0 || command.Revision != role.Revision || role.Revision == int.MaxValue)
            throw new UserConflictException("This role changed. Reload before saving again.");
        if (role.IsSystem && !command.IsActive) throw new UserConflictException("Built-in roles cannot be deactivated.");
        var permissions = RoleAccessRules.Permissions(role.BaseRole, command.Permissions);
        var permissionChange = !role.Permissions.ToHashSet(StringComparer.Ordinal).SetEquals(permissions);
        var statusChange = role.IsActive != command.IsActive;
        if (permissionChange || !statusChange)
            await RoleAccessRules.RequirePermissionAsync(users, roles, command.ActorId, "access-control.edit", ct);
        if (statusChange)
            await RoleAccessRules.RequirePermissionAsync(users, roles, command.ActorId, "access-control.status", ct);
        var deactivating = role.IsActive && !command.IsActive;
        if (role.Update(permissions, command.IsActive))
        {
            administration.Revision = checked(administration.Revision + 1);
            await roles.SaveAsync(deactivating ? role.Name : null, clock.GetUtcNow(), ct);
        }
        return AccessRoleResponse.From(role);
    }
}

public static class RoleAccessRules
{
    private static readonly Regex NamePattern = new("^[A-Za-z][A-Za-z0-9_-]{0,31}$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    public static string Name(string? value)
    {
        var name = value?.Trim();
        if (name is null || !NamePattern.IsMatch(name)) throw new UserInputException("Role names must start with a letter and contain 1–32 letters, numbers, underscores, or hyphens.");
        return name;
    }
    public static string[] Permissions(string baseRole, IEnumerable<string>? values)
    {
        if (values is null) throw new UserInputException("Supply the complete permission list.");
        try { return PermissionCatalog.ValidatePermissions(baseRole, values); }
        catch (ArgumentException exception) { throw new UserInputException(exception.Message); }
    }
    public static async Task<AccessRole> ResolveAsync(IRoleAccessStore? roles, string? value, CancellationToken ct)
    {
        var name = Name(value);
        AccessRole? role;
        if (roles is not null) role = await roles.FindAsync(name, ct: ct);
        else
        {
            // Constructor compatibility for isolated application tests. Production always supplies the persisted store.
            string builtin;
            try { builtin = AppRoles.Normalize(name); }
            catch (ArgumentOutOfRangeException) { throw new UserInputException("Choose an existing active role."); }
            role = new AccessRole(builtin, builtin, true, PermissionCatalog.PermissionsForBaseRole(builtin));
        }
        if (role is null || !role.IsActive) throw new UserInputException("Choose an existing active role.");
        return role;
    }
    public static async Task<IReadOnlyList<string>?> CurrentPermissionsAsync(AppUser user, IRoleAccessStore? roles, CancellationToken ct)
    {
        if (!user.IsActive) return null;
        AccessRole role;
        try { role = await ResolveAsync(roles, user.Role, ct); }
        catch (UserInputException) { return null; }
        if (role.BaseRole != user.BaseRole) return null;
        if (role.Name == AppRoles.Admin) return PermissionCatalog.AllPermissions;
        try { return PermissionCatalog.ValidatePermissions(role.BaseRole, role.Permissions); }
        catch (ArgumentException) { return null; }
    }
    public static async Task<AppUser> RequirePermissionAsync(IUserAccessStore users, IRoleAccessStore? roles, Guid actorId, string permission, CancellationToken ct)
    {
        var actor = actorId == Guid.Empty ? null : await users.UserForUpdateAsync(actorId, ct);
        var permissions = actor is null ? null : await CurrentPermissionsAsync(actor, roles, ct);
        if (actor is null || permissions is null || !permissions.Contains(permission, StringComparer.Ordinal)) throw new UnauthorizedAccessException();
        return actor;
    }
    public static void ProtectAdministrator(AppUser actor, string targetRole)
    {
        if (UserAccessRules.SameRole(targetRole, AppRoles.Admin) && !UserAccessRules.SameRole(actor.Role, AppRoles.Admin))
            throw new UserConflictException("Only an administrator can manage administrator accounts.");
    }
}
