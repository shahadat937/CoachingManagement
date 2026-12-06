namespace Coaching.BuildingBlocks.Security;

public sealed record FeaturePermissionDefinition(string Key, IReadOnlyList<string> Actions);

/// <summary>The supported application capabilities. Role assignments live in Identity.</summary>
public static class PermissionCatalog
{
    private static readonly string[] FourActions = ["view", "create", "edit", "status"];

    public static IReadOnlyList<FeaturePermissionDefinition> Features { get; } = Array.AsReadOnly(new[]
    {
        Feature("dashboard", "view"),
        Feature("academics"), Feature("students"), Feature("student-attendance"),
        Feature("exams"), Feature("fee-collections"), Feature("employees"),
        Feature("payroll"), Feature("teacher-attendance"), Feature("organogram"),
        Feature("expense-heads"), Feature("expenses"), Feature("ledger", "view", "edit"),
        Feature("devices", "view", "create"), Feature("user-accounts"), Feature("access-control"),
        Feature("student-portal", "view"), Feature("audit-log", "view"),
    });

    public static IReadOnlyList<string> AllPermissions { get; } = Array.AsReadOnly(
        Features.SelectMany(feature => feature.Actions.Select(action => feature.Key + "." + action)).ToArray());

    private static readonly HashSet<string> Known = new(AllPermissions, StringComparer.Ordinal);

    public static bool IsKnown(string permission) => permission is not null && Known.Contains(permission);

    public static IReadOnlyList<string> PermissionsForBaseRole(string role)
    {
        role = AppRoles.Normalize(role);
        if (role == AppRoles.Admin) return AllPermissions;
        if (role == AppRoles.Student) return Array.AsReadOnly(new[] { "student-portal.view" });
        var fullFeatures = role switch
        {
            AppRoles.Teacher => new[] { "students", "student-attendance", "exams", "teacher-attendance" },
            AppRoles.Accountant => new[] { "fee-collections", "employees", "payroll", "teacher-attendance", "organogram", "expense-heads", "expenses", "ledger" },
            AppRoles.Staff => new[] { "students", "student-attendance", "fee-collections" },
            _ => Array.Empty<string>(),
        };
        var grants = new HashSet<string>(StringComparer.Ordinal) { "dashboard.view" };
        foreach (var feature in Features.Where(feature => fullFeatures.Contains(feature.Key)))
            foreach (var action in feature.Actions) grants.Add(feature.Key + "." + action);
        if (role is AppRoles.Teacher or AppRoles.Staff) grants.Add("academics.view");
        if (role is AppRoles.Teacher or AppRoles.Staff) grants.Add("organogram.view");
        return Array.AsReadOnly(AllPermissions.Where(grants.Contains).ToArray());
    }

    public static string[] ValidatePermissions(string baseRole, IEnumerable<string> permissions)
    {
        baseRole = AppRoles.Normalize(baseRole);
        ArgumentNullException.ThrowIfNull(permissions);
        var grants = new HashSet<string>(StringComparer.Ordinal);
        foreach (var permission in permissions)
        {
            if (!IsKnown(permission)) throw new ArgumentException("Choose only supported feature permissions.", nameof(permissions));
            if (!grants.Add(permission)) throw new ArgumentException("A feature permission cannot be repeated.", nameof(permissions));
            if (baseRole == AppRoles.Student && permission != "student-portal.view")
                throw new ArgumentException("Student account types can access only their own student portal.", nameof(permissions));
        }
        foreach (var permission in grants)
        {
            var separator = permission.LastIndexOf('.');
            if (permission[(separator + 1)..] != "view" && !grants.Contains(permission[..separator] + ".view"))
                throw new ArgumentException("View access is required before creating, editing, or changing status.", nameof(permissions));
        }
        return AllPermissions.Where(grants.Contains).ToArray();
    }

    public static string ActionForRequest(string method, string path)
    {
        var last = path.TrimEnd('/').Split('/').LastOrDefault()?.ToLowerInvariant();
        if (last is "activate" or "deactivate" or "cancel" or "publish" or "unpublish" or "void" or "reopen" or "confirm") return "status";
        if (last == "reset-password") return "edit";
        return method.ToUpperInvariant() switch
        {
            "GET" or "HEAD" or "OPTIONS" => "view",
            "POST" => "create",
            "PUT" or "PATCH" => "edit",
            "DELETE" => "status",
            _ => "view",
        };
    }

    private static FeaturePermissionDefinition Feature(string key, params string[] actions) =>
        new(key, Array.AsReadOnly(actions.Length == 0 ? FourActions.ToArray() : actions));
}
