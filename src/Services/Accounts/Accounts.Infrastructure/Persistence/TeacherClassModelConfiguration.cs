using Coaching.Accounts.Domain;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Accounts.Infrastructure;

public partial class AccountsDbContext
{
    public DbSet<TeacherClassSession> TeacherClassSessions => Set<TeacherClassSession>();

    private static void ConfigureTeacherClasses(ModelBuilder builder)
    {
        builder.Entity<TeacherClassSession>(entity =>
        {
            entity.Property(item => item.TeacherNo).HasMaxLength(32).IsRequired();
            entity.Property(item => item.TeacherName).HasMaxLength(256).IsRequired();
            entity.Property(item => item.ClassName).HasMaxLength(100).IsRequired();
            entity.Property(item => item.BatchName).HasMaxLength(100).IsRequired();
            entity.Property(item => item.SubjectName).HasMaxLength(120).IsRequired();
            entity.Property(item => item.Status).HasMaxLength(20).IsRequired();
            entity.Property(item => item.CreatedByName).HasMaxLength(256).IsRequired();
            entity.Property(item => item.MarkedByName).HasMaxLength(256);
            entity.Property(item => item.VerifiedByName).HasMaxLength(256);
            entity.Property(item => item.ReopenedByName).HasMaxLength(256);
            entity.Property(item => item.Notes).HasMaxLength(500);
            entity.Property(item => item.OriginalNotes).HasMaxLength(500);
            entity.Property(item => item.ReopenReason).HasMaxLength(500);
            entity.Property(item => item.Revision).IsConcurrencyToken();
            entity.HasIndex(item => item.RequestId).IsUnique();
            entity.HasIndex(item => new { item.TeacherId, item.ClassDate, item.StartsAt }).IsUnique().HasFilter("\"Status\" <> 'Cancelled'");
            entity.HasIndex(item => new { item.BatchId, item.ClassDate });
            entity.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.TeacherId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffPayroll>().WithMany().HasForeignKey(item => item.PayrollId).OnDelete(DeleteBehavior.Restrict);
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_TeacherClassSessions_Time", "\"EndsAt\" > \"StartsAt\"");
                table.HasCheckConstraint("CK_TeacherClassSessions_Status", "\"Status\" IN ('Scheduled','Present','Late','Absent','Cancelled')");
                table.HasCheckConstraint("CK_TeacherClassSessions_Completed", "NOT \"IsCompleted\" OR (\"Status\" IN ('Present','Late') AND \"VerifiedAt\" IS NOT NULL AND \"VerifiedById\" IS NOT NULL AND \"VerifiedById\" <> '00000000-0000-0000-0000-000000000000'::uuid)");
                table.HasCheckConstraint("CK_TeacherClassSessions_Payroll", "\"PayrollId\" IS NULL OR \"IsCompleted\"");
            });
        });
    }
}
