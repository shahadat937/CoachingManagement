using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Coaching.Attendance.Infrastructure;

/// <summary>
/// Adds student-read-model and session compatibility columns to development
/// databases created before soft deactivation, batch attendance, and batch-wide
/// manual sessions. Replace this compatibility step with EF Core migrations
/// before a production deployment.
/// </summary>
public static class AttendanceStudentRefSchemaInitializer
{
    public static void EnsureAttendanceStudentRefSchema(this IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AttendanceDbContext>();

        db.Database.ExecuteSqlRaw("""
            ALTER TABLE "Students"
            ADD COLUMN IF NOT EXISTS "IsActive" boolean NOT NULL DEFAULT TRUE;
            """);
        db.Database.ExecuteSqlRaw("""
            ALTER TABLE "Students"
            ADD COLUMN IF NOT EXISTS "BatchId" uuid NULL;
            """);
        db.Database.ExecuteSqlRaw("""
            ALTER TABLE "Students"
            ADD COLUMN IF NOT EXISTS "BatchName" character varying(100) NULL;
            """);
        db.Database.ExecuteSqlRaw("""
            ALTER TABLE "Students"
            ADD COLUMN IF NOT EXISTS "StudentNo" character varying(64) NULL;
            """);
        db.Database.ExecuteSqlRaw("""
            ALTER TABLE "Sessions"
            ADD COLUMN IF NOT EXISTS "BatchId" uuid NULL;
            """);
        db.Database.ExecuteSqlRaw("""
            ALTER TABLE "Sessions"
            ADD COLUMN IF NOT EXISTS "BatchName" character varying(100) NULL;
            """);
        db.Database.ExecuteSqlRaw("""
            ALTER TABLE "Sessions"
            ADD COLUMN IF NOT EXISTS "SessionKind" integer NOT NULL DEFAULT 1;
            """);
        db.Database.ExecuteSqlRaw("""
            ALTER TABLE "Sessions"
            ALTER COLUMN "SubjectId" DROP NOT NULL;
            """);
        db.Database.ExecuteSqlRaw("""
            ALTER TABLE "Sessions"
            ALTER COLUMN "SubjectName" DROP NOT NULL;
            """);
        db.Database.ExecuteSqlRaw("""
            CREATE INDEX IF NOT EXISTS "IX_Students_ClassLevel_BatchId"
            ON "Students" ("ClassLevel", "BatchId");
            """);
        db.Database.ExecuteSqlRaw("""
            CREATE INDEX IF NOT EXISTS "IX_Students_StudentNo"
            ON "Students" ("StudentNo");
            """);
        db.Database.ExecuteSqlRaw("""
            CREATE INDEX IF NOT EXISTS "IX_Sessions_ClassLevel_BatchId_RoomCode_StartsAt"
            ON "Sessions" ("ClassLevel", "BatchId", "RoomCode", "StartsAt");
            """);
    }
}
