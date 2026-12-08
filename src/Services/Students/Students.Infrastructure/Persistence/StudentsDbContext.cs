using Coaching.BuildingBlocks.Messaging.Auditing;
using Coaching.Students.Domain;
using Microsoft.EntityFrameworkCore;
using Coaching.BuildingBlocks.Messaging.Notifications;

namespace Coaching.Students.Infrastructure;

public class StudentsDbContext(DbContextOptions<StudentsDbContext> options) : DbContext(options)
{
    public DbSet<Student> Students => Set<Student>();
    public DbSet<StudentPhoto> StudentPhotos => Set<StudentPhoto>();
    public DbSet<StudentOutboxMessage> StudentOutbox => Set<StudentOutboxMessage>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.ConfigureAuditOutbox();
        b.ConfigureNotificationOutbox();
        b.Entity<Student>(e =>
        {
            e.HasIndex(x => x.StudentNo).IsUnique();
            e.HasIndex(x => x.DeviceUserId).IsUnique();
            e.HasIndex(x => x.BatchId);
            e.Property(x => x.IsActive).HasDefaultValue(true);
            e.Property(x => x.BatchName).HasMaxLength(100);
            e.Property(x => x.FullNameBangla).HasMaxLength(256);
            e.Property(x => x.EducationSession).HasMaxLength(64);
            e.Property(x => x.PresentAddress).HasMaxLength(1000);
            e.Property(x => x.PermanentAddress).HasMaxLength(1000);
        });
        b.Entity<StudentPhoto>(e =>
        {
            e.HasKey(x => x.StudentId);
            e.Property(x => x.ContentType).HasMaxLength(32);
            e.Property(x => x.Content).HasColumnType("bytea");
            e.HasOne<Student>()
                .WithOne()
                .HasForeignKey<StudentPhoto>(x => x.StudentId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<StudentOutboxMessage>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.FullName).HasMaxLength(256);
            e.Property(x => x.GuardianPhone).HasMaxLength(64);
            e.Property(x => x.BatchName).HasMaxLength(100);
            e.Property(x => x.StudentNo).HasMaxLength(64);
            e.Property(x => x.LastError).HasMaxLength(1000);
            e.HasIndex(x => new { x.PublishedAt, x.NextAttemptAt, x.OccurredAt });
        });
    }
}
