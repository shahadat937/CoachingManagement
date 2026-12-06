using Coaching.BuildingBlocks;
using Coaching.BuildingBlocks.Security;

namespace Coaching.Identity.Domain;

public class AppUser : Entity
{
    private AppUser() { }

    public AppUser(string email, string fullName, string role, string? baseRole = null)
    {
        Email = email;
        FullName = fullName;
        Role = role;
        if (baseRole is not null) BaseRole = baseRole;
        else
        {
            try { BaseRole = AppRoles.Normalize(role); }
            catch (ArgumentOutOfRangeException) { BaseRole = role; }
        }
    }

    public string Email { get; private set; } = default!;
    public string FullName { get; private set; } = default!;
    public string Role { get; private set; } = default!;
    public string BaseRole { get; private set; } = default!;
    public string PasswordHash { get; private set; } = default!;
    public bool IsActive { get; private set; } = true;
    public int Revision { get; private set; }
    public int SecurityVersion { get; private set; }
    public Guid? StudentId { get; private set; }
    public Guid? StaffId { get; private set; }

    public void SetInitialLinks(Guid? studentId, Guid? staffId) { StudentId = studentId; StaffId = staffId; }
    public bool UpdateProfile(string fullName, string role, Guid? studentId, Guid? staffId, string? baseRole = null)
    {
        baseRole ??= role;
        if (FullName == fullName && Role == role && BaseRole == baseRole && StudentId == studentId && StaffId == staffId) return false;
        FullName = fullName; Role = role; BaseRole = baseRole; StudentId = studentId; StaffId = staffId;
        AdvanceAccess(); return true;
    }
    public bool SetActive(bool active)
    {
        if (IsActive == active) return false;
        IsActive = active; AdvanceAccess(); return true;
    }
    public void ResetPasswordHash(string passwordHash) { SetPasswordHash(passwordHash); AdvanceAccess(); }
    private void AdvanceAccess() { Revision = checked(Revision + 1); SecurityVersion = checked(SecurityVersion + 1); }

    public void SetPasswordHash(string passwordHash)
    {
        PasswordHash = string.IsNullOrWhiteSpace(passwordHash)
            ? throw new ArgumentException("A password hash is required.", nameof(passwordHash))
            : passwordHash;
    }
}
