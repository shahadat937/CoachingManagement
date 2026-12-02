using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Coaching.Exams.Infrastructure;

/// <summary>Compatibility for local databases created before the Exams workflow was added.</summary>
public static class ExamsSchemaInitializer
{
    public static void EnsureExamsSchema(this IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ExamsDbContext>();
        db.Database.ExecuteSqlRaw("""
            ALTER TABLE "Exams" ADD COLUMN IF NOT EXISTS "ClassName" character varying(100) NOT NULL DEFAULT '';
            ALTER TABLE "Exams" ADD COLUMN IF NOT EXISTS "BatchId" uuid NULL;
            ALTER TABLE "Exams" ADD COLUMN IF NOT EXISTS "BatchName" character varying(100) NULL;
            ALTER TABLE "Exams" ADD COLUMN IF NOT EXISTS "SubjectName" character varying(120) NOT NULL DEFAULT '';
            ALTER TABLE "Exams" ADD COLUMN IF NOT EXISTS "PassMarks" numeric(8,2) NULL;
            UPDATE "Exams" SET "PassMarks" = ROUND(LEAST(GREATEST("TotalMarks", 0), 100000) * 0.4, 2)
                WHERE "PassMarks" IS NULL;
            ALTER TABLE "Exams" ALTER COLUMN "PassMarks" SET NOT NULL;
            ALTER TABLE "Exams" ADD COLUMN IF NOT EXISTS "IsPublished" boolean NOT NULL DEFAULT FALSE;
            ALTER TABLE "Exams" ADD COLUMN IF NOT EXISTS "PublishedAt" timestamp with time zone NULL;
            ALTER TABLE "Exams" ADD COLUMN IF NOT EXISTS "Revision" integer NOT NULL DEFAULT 0;
            UPDATE "Exams" SET "ClassName" = 'Class ' || "ClassLevel" WHERE "ClassName" = '';
            CREATE INDEX IF NOT EXISTS "IX_Exams_ClassLevel_BatchId_ExamDate" ON "Exams" ("ClassLevel", "BatchId", "ExamDate");

            CREATE TABLE IF NOT EXISTS "ExamResults" (
                "Id" uuid NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "ExamId" uuid NOT NULL,
                "StudentId" uuid NOT NULL,
                "StudentNo" character varying(64) NOT NULL,
                "FullName" character varying(256) NOT NULL,
                "Score" numeric(8,2) NULL,
                "IsAbsent" boolean NOT NULL DEFAULT FALSE,
                "MarkedAt" timestamp with time zone NULL,
                CONSTRAINT "PK_ExamResults" PRIMARY KEY ("Id"),
                CONSTRAINT "FK_ExamResults_Exams_ExamId" FOREIGN KEY ("ExamId") REFERENCES "Exams" ("Id") ON DELETE CASCADE,
                CONSTRAINT "CK_ExamResults_Score" CHECK ("Score" IS NULL OR "Score" >= 0),
                CONSTRAINT "CK_ExamResults_Absent" CHECK (NOT "IsAbsent" OR "Score" IS NULL)
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_ExamResults_ExamId_StudentId" ON "ExamResults" ("ExamId", "StudentId");
            """);
    }
}
