using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Coaching.Accounts.Infrastructure;

public static class TeacherClassSchemaInitializer
{
    public static void EnsureTeacherClassSchema(this IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();
        db.Database.ExecuteSqlRaw("""
            CREATE TABLE IF NOT EXISTS "TeacherClassSessions" (
                "Id" uuid NOT NULL CONSTRAINT "PK_TeacherClassSessions" PRIMARY KEY,
                "CreatedAt" timestamptz NOT NULL, "RequestId" uuid NOT NULL,
                "TeacherId" uuid NOT NULL, "TeacherNo" varchar(32) NOT NULL, "TeacherName" varchar(256) NOT NULL,
                "ClassLevel" integer NOT NULL, "ClassName" varchar(100) NOT NULL,
                "BatchId" uuid NOT NULL, "BatchName" varchar(100) NOT NULL,
                "SubjectId" uuid NOT NULL, "SubjectName" varchar(120) NOT NULL,
                "ClassDate" date NOT NULL, "StartsAt" time NOT NULL, "EndsAt" time NOT NULL,
                "Status" varchar(20) NOT NULL DEFAULT 'Scheduled', "ArrivalTime" time NULL,
                "IsCompleted" boolean NOT NULL DEFAULT FALSE,
                "MarkedAt" timestamptz NULL, "MarkedById" uuid NULL, "MarkedByName" varchar(256) NULL,
                "VerifiedAt" timestamptz NULL, "VerifiedById" uuid NULL, "VerifiedByName" varchar(256) NULL,
                "CreatedById" uuid NOT NULL, "CreatedByName" varchar(256) NOT NULL,
                "Notes" varchar(500) NULL, "OriginalNotes" varchar(500) NULL,
                "ReopenReason" varchar(500) NULL, "ReopenedAt" timestamptz NULL,
                "ReopenedById" uuid NULL, "ReopenedByName" varchar(256) NULL,
                "Revision" integer NOT NULL DEFAULT 0, "PayrollId" uuid NULL,
                CONSTRAINT "FK_TeacherClassSessions_StaffMembers_TeacherId" FOREIGN KEY ("TeacherId") REFERENCES "StaffMembers" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_TeacherClassSessions_StaffPayrolls_PayrollId" FOREIGN KEY ("PayrollId") REFERENCES "StaffPayrolls" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "CK_TeacherClassSessions_Time" CHECK ("EndsAt" > "StartsAt"),
                CONSTRAINT "CK_TeacherClassSessions_Status" CHECK ("Status" IN ('Scheduled','Present','Late','Absent','Cancelled')),
                CONSTRAINT "CK_TeacherClassSessions_Completed" CHECK (NOT "IsCompleted" OR ("Status" IN ('Present','Late') AND "VerifiedAt" IS NOT NULL AND "VerifiedById" IS NOT NULL AND "VerifiedById" <> '00000000-0000-0000-0000-000000000000'::uuid)),
                CONSTRAINT "CK_TeacherClassSessions_Payroll" CHECK ("PayrollId" IS NULL OR "IsCompleted")
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_TeacherClassSessions_RequestId" ON "TeacherClassSessions" ("RequestId");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_TeacherClassSessions_TeacherId_ClassDate_StartsAt" ON "TeacherClassSessions" ("TeacherId", "ClassDate", "StartsAt") WHERE "Status" <> 'Cancelled';
            CREATE INDEX IF NOT EXISTS "IX_TeacherClassSessions_BatchId_ClassDate" ON "TeacherClassSessions" ("BatchId", "ClassDate");
            CREATE INDEX IF NOT EXISTS "IX_TeacherClassSessions_PayrollId" ON "TeacherClassSessions" ("PayrollId");
            """);
    }
}
