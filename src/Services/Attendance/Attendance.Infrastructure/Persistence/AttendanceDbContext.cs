using Coaching.BuildingBlocks.Messaging.Auditing;
using Coaching.Attendance.Domain;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Attendance.Infrastructure;

public class AttendanceDbContext(DbContextOptions<AttendanceDbContext> options) : DbContext(options)
{
    public DbSet<ClassSession> Sessions => Set<ClassSession>();
    public DbSet<AttendanceRecord> Records => Set<AttendanceRecord>();
    public DbSet<StudentRef> Students => Set<StudentRef>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.ConfigureAuditOutbox();
        b.Entity<ClassSession>(e =>
        {
            e.HasIndex(x => new { x.ClassLevel, x.RoomCode, x.StartsAt });
            e.HasIndex(x => new { x.ClassLevel, x.BatchId, x.RoomCode, x.StartsAt });
            e.Property(x => x.BatchName).HasMaxLength(100);
            e.Property(x => x.SessionKind).HasDefaultValue(AttendanceSessionKind.Subject);
        });
        b.Entity<AttendanceRecord>(e =>
        {
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Source).HasConversion<string>().HasMaxLength(16);
            e.HasIndex(x => new { x.SessionId, x.StudentId }).IsUnique(); // one record per student per session
        });
        b.Entity<StudentRef>(e =>
        {
            e.HasKey(x => x.StudentId);
            e.HasIndex(x => x.DeviceUserId);
            e.HasIndex(x => x.StudentNo);
            e.HasIndex(x => new { x.ClassLevel, x.BatchId });
            e.Property(x => x.BatchName).HasMaxLength(100);
            e.Property(x => x.StudentNo).HasMaxLength(64);
            e.Property(x => x.IsActive).HasDefaultValue(true);
        });
    }
}
