using Coaching.Accounts.Domain;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Accounts.Infrastructure;

public partial class AccountsDbContext
{
    public DbSet<TeacherClassAssignment> TeacherClassAssignments => Set<TeacherClassAssignment>();
    public DbSet<TeacherBatchAssignment> TeacherBatchAssignments => Set<TeacherBatchAssignment>();

    private static void ConfigureTeacherAssignments(ModelBuilder builder)
    {
        builder.Entity<TeacherClassAssignment>(entity =>
        {
            entity.Property(item => item.ClassName).HasMaxLength(100).IsRequired();
            entity.HasIndex(item => new { item.StaffId, item.ClassLevel }).IsUnique();
            entity.HasOne<StaffMember>().WithMany(staff => staff.TeachingAssignments)
                .HasForeignKey(item => item.StaffId).OnDelete(DeleteBehavior.Restrict);
            entity.HasMany(item => item.Batches).WithOne().HasForeignKey(item => item.ClassAssignmentId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.ToTable(table => table.HasCheckConstraint("CK_TeacherClassAssignments_ClassLevel", "\"ClassLevel\" > 0"));
        });
        builder.Entity<TeacherBatchAssignment>(entity =>
        {
            entity.Property(item => item.BatchName).HasMaxLength(100).IsRequired();
            entity.HasIndex(item => new { item.ClassAssignmentId, item.BatchId }).IsUnique();
        });
    }
}
