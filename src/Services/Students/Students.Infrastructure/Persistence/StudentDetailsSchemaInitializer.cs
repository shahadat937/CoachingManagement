using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Coaching.Students.Infrastructure;

/// <summary>
/// Adds optional student details to databases created by earlier releases without
/// changing existing records. Repeated startup calls leave existing columns intact.
/// </summary>
public static class StudentDetailsSchemaInitializer
{
    public static void EnsureStudentDetailsSchema(this IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<StudentsDbContext>();

        db.Database.ExecuteSqlRaw("""
            ALTER TABLE "Students"
            ADD COLUMN IF NOT EXISTS "FullNameBangla" character varying(256) NULL,
            ADD COLUMN IF NOT EXISTS "EducationSession" character varying(64) NULL,
            ADD COLUMN IF NOT EXISTS "PresentAddress" character varying(1000) NULL,
            ADD COLUMN IF NOT EXISTS "PermanentAddress" character varying(1000) NULL;
            """);
    }
}
