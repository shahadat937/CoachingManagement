using Coaching.BuildingBlocks.Messaging.Auditing;
using Coaching.Exams.Domain;
using Microsoft.EntityFrameworkCore;
using Coaching.BuildingBlocks.Messaging.Notifications;

namespace Coaching.Exams.Infrastructure;

public class ExamsDbContext(DbContextOptions<ExamsDbContext> options) : DbContext(options)
{
    public DbSet<Exam> Exams => Set<Exam>();
    public DbSet<ExamResult> ExamResults => Set<ExamResult>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.ConfigureAuditOutbox();
        builder.ConfigureNotificationOutbox();
        builder.Entity<Exam>(entity =>
        {
            entity.Property(exam => exam.Title).HasMaxLength(200);
            entity.Property(exam => exam.ClassName).HasMaxLength(100);
            entity.Property(exam => exam.BatchName).HasMaxLength(100);
            entity.Property(exam => exam.SubjectName).HasMaxLength(120);
            entity.Property(exam => exam.TotalMarks).HasPrecision(8, 2);
            entity.Property(exam => exam.PassMarks).HasPrecision(8, 2);
            entity.Property(exam => exam.Revision).IsConcurrencyToken();
            entity.HasIndex(exam => new { exam.ClassLevel, exam.BatchId, exam.ExamDate });
        });
        builder.Entity<ExamResult>(entity =>
        {
            entity.Property(result => result.StudentNo).HasMaxLength(64).IsRequired();
            entity.Property(result => result.FullName).HasMaxLength(256).IsRequired();
            entity.Property(result => result.Score).HasPrecision(8, 2);
            entity.HasIndex(result => new { result.ExamId, result.StudentId }).IsUnique();
            entity.HasOne<Exam>().WithMany().HasForeignKey(result => result.ExamId).OnDelete(DeleteBehavior.Cascade);
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_ExamResults_Score", "\"Score\" IS NULL OR \"Score\" >= 0");
                table.HasCheckConstraint("CK_ExamResults_Absent", "NOT \"IsAbsent\" OR \"Score\" IS NULL");
            });
        });
    }
}
