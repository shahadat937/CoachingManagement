using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Coaching.Academic.Infrastructure;

/// <summary>
/// Brings an already-created local Academic database forward while the service still uses
/// EnsureCreated during development. Replace with EF Core migrations before production.
/// </summary>
public static class AcademicSetupSchemaInitializer
{
    public static void EnsureAcademicSetupSchema(this IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AcademicDbContext>();

        db.Database.ExecuteSqlRaw("""
            CREATE TABLE IF NOT EXISTS "AcademicClasses" (
                "ClassLevel" integer NOT NULL,
                "Name" character varying(100) NOT NULL,
                CONSTRAINT "PK_AcademicClasses" PRIMARY KEY ("ClassLevel"),
                CONSTRAINT "CK_AcademicClasses_ClassLevel" CHECK ("ClassLevel" > 0)
            );

            ALTER TABLE "AcademicClasses"
                ADD COLUMN IF NOT EXISTS "Name" character varying(100) NULL;
            UPDATE "AcademicClasses" SET "Name" = 'Class ' || "ClassLevel"
                WHERE "Name" IS NULL OR btrim("Name") = '';
            ALTER TABLE "AcademicClasses" ALTER COLUMN "Name" SET NOT NULL;
            ALTER TABLE "AcademicClasses" DROP CONSTRAINT IF EXISTS "CK_AcademicClasses_ClassLevel";
            ALTER TABLE "AcademicClasses" ADD CONSTRAINT "CK_AcademicClasses_ClassLevel" CHECK ("ClassLevel" > 0);
            ALTER TABLE "AcademicClasses"
                ADD COLUMN IF NOT EXISTS "NormalizedName" character varying(100)
                    GENERATED ALWAYS AS (upper("Name")) STORED;
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_AcademicClasses_NormalizedName"
                ON "AcademicClasses" ("NormalizedName");

            CREATE TABLE IF NOT EXISTS "AcademicBatches" (
                "Id" uuid NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "ClassLevel" integer NOT NULL,
                "Name" character varying(100) NOT NULL,
                "Code" character varying(32) NULL,
                "CoordinatorUserId" uuid NULL,
                "CoordinatorName" character varying(200) NULL,
                CONSTRAINT "PK_AcademicBatches" PRIMARY KEY ("Id")
            );

            ALTER TABLE "AcademicBatches"
                ADD COLUMN IF NOT EXISTS "CoordinatorUserId" uuid NULL;
            ALTER TABLE "AcademicBatches"
                ADD COLUMN IF NOT EXISTS "CoordinatorName" character varying(200) NULL;

            CREATE UNIQUE INDEX IF NOT EXISTS "IX_AcademicBatches_ClassLevel_Name"
                ON "AcademicBatches" ("ClassLevel", "Name");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_AcademicBatches_ClassLevel_Code"
                ON "AcademicBatches" ("ClassLevel", "Code");
            CREATE INDEX IF NOT EXISTS "IX_AcademicBatches_CoordinatorUserId"
                ON "AcademicBatches" ("CoordinatorUserId");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_Subjects_ClassLevel_Name"
                ON "Subjects" ("ClassLevel", "Name");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_Subjects_ClassLevel_Code"
                ON "Subjects" ("ClassLevel", "Code");

            -- Preserve only class levels that existing academic records use.
            -- A new academy can configure its offered classes explicitly.
            INSERT INTO "AcademicClasses" ("ClassLevel", "Name")
                SELECT "ClassLevel", 'Class ' || "ClassLevel" FROM "Subjects" WHERE "ClassLevel" > 0
                UNION
                SELECT "ClassLevel", 'Class ' || "ClassLevel" FROM "AcademicBatches" WHERE "ClassLevel" > 0
                ON CONFLICT ("ClassLevel") DO NOTHING;

            CREATE SEQUENCE IF NOT EXISTS "AcademicClassLevelSequence"
                AS integer MINVALUE 13 START WITH 13;
            DO $class_sequence$
            DECLARE
                highest_class integer;
                sequence_value bigint;
            BEGIN
                -- Use the same transaction-scoped lock as allocation, so a
                -- restart cannot reset the sequence behind concurrent requests.
                PERFORM pg_advisory_xact_lock(81039321);
                SELECT GREATEST(COALESCE(MAX("ClassLevel"), 12), 12)
                    INTO highest_class FROM "AcademicClasses";
                SELECT last_value INTO sequence_value FROM "AcademicClassLevelSequence";
                IF sequence_value <= highest_class THEN
                    PERFORM setval('"AcademicClassLevelSequence"', highest_class, true);
                END IF;
            END
            $class_sequence$;

            CREATE TABLE IF NOT EXISTS "BatchRoutineSlots" (
                "Id" uuid NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "BatchId" uuid NOT NULL,
                "SubjectId" uuid NOT NULL,
                "DayOfWeek" integer NOT NULL,
                "StartTime" time without time zone NOT NULL,
                "EndTime" time without time zone NOT NULL,
                "RoomCode" character varying(60) NOT NULL,
                "TeacherName" character varying(100) NULL,
                CONSTRAINT "PK_BatchRoutineSlots" PRIMARY KEY ("Id"),
                CONSTRAINT "CK_BatchRoutineSlots_DayOfWeek" CHECK ("DayOfWeek" BETWEEN 1 AND 7),
                CONSTRAINT "CK_BatchRoutineSlots_TimeRange" CHECK ("EndTime" > "StartTime"),
                CONSTRAINT "FK_BatchRoutineSlots_AcademicBatches_BatchId"
                    FOREIGN KEY ("BatchId") REFERENCES "AcademicBatches" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_BatchRoutineSlots_Subjects_SubjectId"
                    FOREIGN KEY ("SubjectId") REFERENCES "Subjects" ("Id") ON DELETE CASCADE
            );

            ALTER TABLE "BatchRoutineSlots"
                ADD COLUMN IF NOT EXISTS "TeacherName" character varying(100) NULL;

            CREATE UNIQUE INDEX IF NOT EXISTS "IX_BatchRoutineSlots_BatchId_DayOfWeek_StartTime"
                ON "BatchRoutineSlots" ("BatchId", "DayOfWeek", "StartTime");
            CREATE INDEX IF NOT EXISTS "IX_BatchRoutineSlots_BatchId_DayOfWeek"
                ON "BatchRoutineSlots" ("BatchId", "DayOfWeek");
            """);
    }
}
