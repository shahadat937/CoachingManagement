using Coaching.BuildingBlocks.Security;
using Xunit;

namespace Coaching.Identity.Tests;

public sealed class PermissionCatalogTests
{
    [Fact]
    public void Every_default_is_valid_and_Admin_retains_every_recovery_permission()
    {
        Assert.Equal(PermissionCatalog.AllPermissions.Count, PermissionCatalog.AllPermissions.Distinct().Count());
        foreach (var role in AppRoles.All)
            Assert.Equal(PermissionCatalog.PermissionsForBaseRole(role),
                PermissionCatalog.ValidatePermissions(role, PermissionCatalog.PermissionsForBaseRole(role)));
        Assert.Equal(PermissionCatalog.AllPermissions, PermissionCatalog.PermissionsForBaseRole(AppRoles.Admin));
    }

    [Fact]
    public void Student_account_types_cannot_be_granted_other_learners_records()
    {
        Assert.Equal(new[] { "student-portal.view" }, PermissionCatalog.PermissionsForBaseRole(AppRoles.Student));
        Assert.Throws<ArgumentException>(() => PermissionCatalog.ValidatePermissions(AppRoles.Student, ["students.view"]));
        Assert.Empty(PermissionCatalog.ValidatePermissions(AppRoles.Student, []));
    }

    [Fact]
    public void Rejects_unknown_duplicate_and_mutation_without_view_permissions()
    {
        Assert.Throws<ArgumentException>(() => PermissionCatalog.ValidatePermissions(AppRoles.Staff, ["students.remove"]));
        Assert.Throws<ArgumentException>(() => PermissionCatalog.ValidatePermissions(AppRoles.Staff, ["students.view", "students.view"]));
        Assert.Throws<ArgumentException>(() => PermissionCatalog.ValidatePermissions(AppRoles.Staff, ["students.edit"]));
        Assert.Equal(new[] { "students.view", "students.edit" },
            PermissionCatalog.ValidatePermissions(AppRoles.Staff, ["students.edit", "students.view"]));
    }

    [Fact]
    public void Staff_defaults_do_not_expose_payroll_ledger_or_access_administration()
    {
        var grants = PermissionCatalog.PermissionsForBaseRole(AppRoles.Staff);
        Assert.Contains("students.status", grants);
        Assert.Contains("fee-collections.create", grants);
        Assert.DoesNotContain(grants, permission => permission.StartsWith("payroll.") || permission.StartsWith("ledger.")
            || permission.StartsWith("access-control.") || permission.StartsWith("user-accounts."));
    }

    [Theory]
    [InlineData("GET", "/api/students", "view")]
    [InlineData("POST", "/api/students", "create")]
    [InlineData("POST", "/api/students/id/photo", "create")]
    [InlineData("PUT", "/api/students/id", "edit")]
    [InlineData("DELETE", "/api/students/id", "status")]
    [InlineData("POST", "/api/users/id/reset-password", "edit")]
    [InlineData("POST", "/api/exams/id/publish", "status")]
    public void Default_method_mapping_is_predictable(string method, string path, string action) =>
        Assert.Equal(action, PermissionCatalog.ActionForRequest(method, path));
}
