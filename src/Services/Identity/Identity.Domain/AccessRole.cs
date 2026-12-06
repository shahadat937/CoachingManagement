namespace Coaching.Identity.Domain;

public sealed class AccessRole
{
    private AccessRole() { }
    public AccessRole(string name, string baseRole, bool isSystem, IEnumerable<string> permissions)
    {
        Name = name;
        BaseRole = baseRole;
        IsSystem = isSystem;
        Permissions = permissions.Order(StringComparer.Ordinal).ToArray();
    }

    public string Name { get; private set; } = default!;
    public string BaseRole { get; private set; } = default!;
    public bool IsSystem { get; private set; }
    public bool IsActive { get; private set; } = true;
    public int Revision { get; private set; }
    public string[] Permissions { get; private set; } = [];

    public bool Update(IEnumerable<string> permissions, bool isActive)
    {
        var next = permissions.Order(StringComparer.Ordinal).ToArray();
        if (IsActive == isActive && Permissions.SequenceEqual(next, StringComparer.Ordinal)) return false;
        Permissions = next;
        IsActive = isActive;
        Revision = checked(Revision + 1);
        return true;
    }
}
