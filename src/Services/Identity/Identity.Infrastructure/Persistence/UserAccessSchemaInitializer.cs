using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Coaching.Identity.Infrastructure.Persistence;

public static class UserAccessSchemaInitializer
{
    public static void EnsureUserAccessSchema(this IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        db.Database.ExecuteSqlRaw("""
            ALTER TABLE "AppUsers" ADD COLUMN IF NOT EXISTS "IsActive" boolean NOT NULL DEFAULT true;
            ALTER TABLE "AppUsers" ADD COLUMN IF NOT EXISTS "Revision" integer NOT NULL DEFAULT 0;
            ALTER TABLE "AppUsers" ADD COLUMN IF NOT EXISTS "SecurityVersion" integer NOT NULL DEFAULT 0;
            ALTER TABLE "AppUsers" ADD COLUMN IF NOT EXISTS "StudentId" uuid NULL;
            ALTER TABLE "AppUsers" ADD COLUMN IF NOT EXISTS "StaffId" uuid NULL;
            UPDATE "AppUsers" SET "Role" = CASE lower(trim("Role"))
                WHEN 'admin' THEN 'Admin' WHEN 'accountant' THEN 'Accountant'
                WHEN 'teacher' THEN 'Teacher' WHEN 'student' THEN 'Student'
                WHEN 'guardian' THEN 'Guardian' WHEN 'staff' THEN 'Staff' END
            WHERE lower(trim("Role")) IN ('admin','accountant','teacher','student','guardian','staff')
                AND "Role" <> CASE lower(trim("Role"))
                    WHEN 'admin' THEN 'Admin' WHEN 'accountant' THEN 'Accountant'
                    WHEN 'teacher' THEN 'Teacher' WHEN 'student' THEN 'Student'
                    WHEN 'guardian' THEN 'Guardian' WHEN 'staff' THEN 'Staff' END;
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_AppUsers_StudentId" ON "AppUsers" ("StudentId") WHERE "StudentId" IS NOT NULL;
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_AppUsers_StaffId" ON "AppUsers" ("StaffId") WHERE "StaffId" IS NOT NULL;
            CREATE TABLE IF NOT EXISTS "UserAdministrationState" (
                "Id" uuid NOT NULL PRIMARY KEY, "Revision" integer NOT NULL,
                CONSTRAINT "CK_UserAdministrationState_Singleton" CHECK ("Id" = '1de00000-0000-4000-8000-000000000001'::uuid AND "Revision" >= 0)
            );
            INSERT INTO "UserAdministrationState" ("Id", "Revision") VALUES ('1de00000-0000-4000-8000-000000000001', 0) ON CONFLICT DO NOTHING;
            """);
    }
}
