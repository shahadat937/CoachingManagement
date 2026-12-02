using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Coaching.Accounts.Infrastructure;

public static class TeacherAssignmentSchemaInitializer
{
    public static void EnsureTeacherAssignmentsSchema(this IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();
        db.Database.ExecuteSqlRaw("""
            CREATE TABLE IF NOT EXISTS "TeacherClassAssignments" (
                "Id" uuid NOT NULL CONSTRAINT "PK_TeacherClassAssignments" PRIMARY KEY,
                "CreatedAt" timestamp with time zone NOT NULL,
                "StaffId" uuid NOT NULL,
                "ClassLevel" integer NOT NULL,
                "ClassName" character varying(100) NOT NULL,
                CONSTRAINT "FK_TeacherClassAssignments_StaffMembers_StaffId" FOREIGN KEY ("StaffId") REFERENCES "StaffMembers" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "CK_TeacherClassAssignments_ClassLevel" CHECK ("ClassLevel" > 0)
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_TeacherClassAssignments_StaffId_ClassLevel" ON "TeacherClassAssignments" ("StaffId", "ClassLevel");
            CREATE TABLE IF NOT EXISTS "TeacherBatchAssignments" (
                "Id" uuid NOT NULL CONSTRAINT "PK_TeacherBatchAssignments" PRIMARY KEY,
                "CreatedAt" timestamp with time zone NOT NULL,
                "ClassAssignmentId" uuid NOT NULL,
                "BatchId" uuid NOT NULL,
                "BatchName" character varying(100) NOT NULL,
                CONSTRAINT "FK_TeacherBatchAssignments_TeacherClassAssignments_ClassAssignmentId" FOREIGN KEY ("ClassAssignmentId") REFERENCES "TeacherClassAssignments" ("Id") ON DELETE CASCADE
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_TeacherBatchAssignments_ClassAssignmentId_BatchId" ON "TeacherBatchAssignments" ("ClassAssignmentId", "BatchId");
            """);
    }
}
