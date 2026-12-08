using System.Data.Common;
using System.Text.Json;
using Coaching.Students.Application.Features;
using Coaching.Students.Domain;
using Coaching.Students.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Coaching.Students.Tests;

public sealed class StudentDetailsSchemaTests
{
    [Theory]
    [InlineData(nameof(Student.FullNameBangla), 256)]
    [InlineData(nameof(Student.EducationSession), 64)]
    [InlineData(nameof(Student.PresentAddress), 1000)]
    [InlineData(nameof(Student.PermanentAddress), 1000)]
    public void Student_details_are_nullable_bounded_postgres_columns(string name, int maximumLength)
    {
        using var db = new StudentsDbContext(Options());
        var property = db.Model.FindEntityType(typeof(Student))!.FindProperty(name)!;
        Assert.True(property.IsNullable);
        Assert.Equal(maximumLength, property.GetMaxLength());
        Assert.Contains($"\"{name}\" character varying({maximumLength})", db.Database.GenerateCreateScript());
    }

    [Fact]
    public void Existing_databases_get_only_idempotent_nullable_additions_before_any_student_queries()
    {
        var recorder = new SchemaCommandRecorder();
        using var services = new ServiceCollection()
            .AddDbContext<StudentsDbContext>(builder => builder
                .UseNpgsql("Host=localhost;Database=translation_only;Username=test;Password=test")
                .AddInterceptors(recorder))
            .BuildServiceProvider();

        services.EnsureStudentDetailsSchema();
        services.EnsureStudentDetailsSchema();

        Assert.Equal(2, recorder.Commands.Count);
        Assert.Equal(recorder.Commands[0], recorder.Commands[1]);
        var sql = recorder.Commands[0];
        foreach (var (name, length) in new[]
                 {
                     (nameof(Student.FullNameBangla), 256), (nameof(Student.EducationSession), 64),
                     (nameof(Student.PresentAddress), 1000), (nameof(Student.PermanentAddress), 1000),
                 })
        {
            Assert.Contains($"ADD COLUMN IF NOT EXISTS \"{name}\" character varying({length}) NULL", sql);
        }
        Assert.DoesNotContain("DROP", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DELETE", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("UPDATE", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Web_response_exposes_camelcase_details_and_legacy_records_return_null()
    {
        var student = new Student
        {
            StudentNo = "ST-JSON", FullName = "Amina Rahman", GuardianPhone = "+8801712345678", ClassLevel = 8,
            FullNameBangla = "আমিনা রহমান", EducationSession = "2026–2027",
            PresentAddress = "ঢাকা\nবাংলাদেশ", PermanentAddress = "সিলেট",
        };
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(StudentResponse.From(student), JsonSerializerOptions.Web));
        Assert.Equal(student.FullNameBangla, json.RootElement.GetProperty("fullNameBangla").GetString());
        Assert.Equal(student.EducationSession, json.RootElement.GetProperty("educationSession").GetString());
        Assert.Equal(student.PresentAddress, json.RootElement.GetProperty("presentAddress").GetString());
        Assert.Equal(student.PermanentAddress, json.RootElement.GetProperty("permanentAddress").GetString());

        var legacy = StudentResponse.From(new Student());
        Assert.Null(legacy.FullNameBangla);
        Assert.Null(legacy.EducationSession);
        Assert.Null(legacy.PresentAddress);
        Assert.Null(legacy.PermanentAddress);
    }

    private static DbContextOptions<StudentsDbContext> Options() => new DbContextOptionsBuilder<StudentsDbContext>()
        .UseNpgsql("Host=localhost;Database=translation_only;Username=test;Password=test").Options;

    // Prevent network/database access while capturing the exact startup compatibility DDL.
    private sealed class SchemaCommandRecorder : DbConnectionInterceptor, IDbCommandInterceptor
    {
        public List<string> Commands { get; } = [];

        public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
            => InterceptionResult.Suppress();

        public InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        {
            Commands.Add(command.CommandText);
            return InterceptionResult<int>.SuppressWithResult(0);
        }
    }
}
