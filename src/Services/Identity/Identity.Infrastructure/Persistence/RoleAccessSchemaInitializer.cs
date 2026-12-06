using Coaching.BuildingBlocks.Security;
using Coaching.Identity.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Coaching.Identity.Infrastructure.Persistence;

public static class RoleAccessSchemaInitializer
{
    public static void EnsureRoleAccessSchema(this IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        db.Database.ExecuteSqlRaw("""
            ALTER TABLE "AppUsers" ADD COLUMN IF NOT EXISTS "BaseRole" character varying(32) NOT NULL DEFAULT '';
            UPDATE "AppUsers" SET "BaseRole" = "Role"
                WHERE "BaseRole" = '' AND "Role" IN ('Admin','Accountant','Teacher','Student','Guardian','Staff');
            CREATE TABLE IF NOT EXISTS "AccessRoles" (
                "Name" character varying(32) NOT NULL PRIMARY KEY,
                "BaseRole" character varying(32) NOT NULL,
                "IsSystem" boolean NOT NULL,
                "IsActive" boolean NOT NULL DEFAULT true,
                "Revision" integer NOT NULL DEFAULT 0,
                "Permissions" text[] NOT NULL DEFAULT ARRAY[]::text[],
                CONSTRAINT "CK_AccessRoles_Revision" CHECK ("Revision" >= 0)
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_AccessRoles_NormalizedName" ON "AccessRoles" (lower("Name"));
            """);
        foreach (var name in AppRoles.All)
        {
            var permissions = PermissionCatalog.PermissionsForBaseRole(name).ToArray();
            db.Database.ExecuteSqlInterpolated($"""
                INSERT INTO "AccessRoles" ("Name", "BaseRole", "IsSystem", "IsActive", "Revision", "Permissions")
                VALUES ({name}, {name}, true, true, 0, {permissions}) ON CONFLICT DO NOTHING;
                """);
        }
    }
}
