using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Coaching.Accounts.Infrastructure;

public static class OrganogramSchemaInitializer
{
    public static void EnsureOrganogramSchema(this IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();
        db.Database.ExecuteSqlRaw("""
            CREATE TABLE IF NOT EXISTS "OrgChartState" (
                "Id" uuid NOT NULL PRIMARY KEY, "Revision" integer NOT NULL,
                "UpdatedAt" timestamptz NULL, "UpdatedById" uuid NULL, "UpdatedByName" varchar(256) NULL,
                CONSTRAINT "CK_OrgChartState_Singleton" CHECK ("Id" = '0a6a0000-0000-4000-8000-000000000001'::uuid AND "Revision" >= 0)
            );
            INSERT INTO "OrgChartState" ("Id", "Revision") VALUES ('0a6a0000-0000-4000-8000-000000000001', 0) ON CONFLICT DO NOTHING;
            CREATE TABLE IF NOT EXISTS "OrgPositions" (
                "Id" uuid NOT NULL PRIMARY KEY, "CreatedAt" timestamptz NOT NULL,
                "Title" varchar(120) NOT NULL, "Department" varchar(100) NULL,
                "ParentId" uuid NULL REFERENCES "OrgPositions" ("Id") ON DELETE RESTRICT,
                "StaffId" uuid NULL REFERENCES "StaffMembers" ("Id") ON DELETE RESTRICT,
                "SortOrder" integer NOT NULL, "IsActive" boolean NOT NULL, "Notes" varchar(500) NULL,
                CONSTRAINT "CK_OrgPositions_Parent" CHECK ("ParentId" IS NULL OR "ParentId" <> "Id"),
                CONSTRAINT "CK_OrgPositions_Title" CHECK (length(trim("Title")) BETWEEN 2 AND 120),
                CONSTRAINT "CK_OrgPositions_Order" CHECK ("SortOrder" BETWEEN 0 AND 10000)
            );
            CREATE INDEX IF NOT EXISTS "IX_OrgPositions_ParentId" ON "OrgPositions" ("ParentId");
            CREATE INDEX IF NOT EXISTS "IX_OrgPositions_StaffId" ON "OrgPositions" ("StaffId");
            CREATE TABLE IF NOT EXISTS "OrgChartChanges" (
                "Id" uuid NOT NULL PRIMARY KEY, "CreatedAt" timestamptz NOT NULL,
                "RequestId" uuid NOT NULL, "Revision" integer NOT NULL, "PayloadHash" varchar(64) NOT NULL,
                "CreatedById" uuid NOT NULL, "CreatedByName" varchar(256) NOT NULL,
                CONSTRAINT "CK_OrgChartChanges_Revision" CHECK ("Revision" > 0)
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_OrgChartChanges_RequestId" ON "OrgChartChanges" ("RequestId");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_OrgChartChanges_Revision" ON "OrgChartChanges" ("Revision");
            """);
    }
}
