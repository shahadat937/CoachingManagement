using Coaching.Identity.Domain;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Identity.Infrastructure;

public class IdentityDbContext(DbContextOptions<IdentityDbContext> options) : DbContext(options)
{
    public DbSet<AppUser> AppUsers => Set<AppUser>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<UserAdministrationState> UserAdministrationStates => Set<UserAdministrationState>();
    public DbSet<AccessRole> AccessRoles => Set<AccessRole>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<AppUser>(entity =>
        {
            entity.HasIndex(user => user.Email).IsUnique();
            entity.Property(user => user.Email).HasMaxLength(320).IsRequired();
            entity.Property(user => user.FullName).HasMaxLength(200).IsRequired();
            entity.Property(user => user.Role).HasMaxLength(32).IsRequired();
            entity.Property(user => user.BaseRole).HasMaxLength(32).IsRequired();
            entity.Property(user => user.PasswordHash).HasMaxLength(512).IsRequired();
            entity.Property(user => user.IsActive).HasDefaultValue(true);
            entity.Property(user => user.Revision).HasDefaultValue(0).IsConcurrencyToken();
            entity.Property(user => user.SecurityVersion).HasDefaultValue(0);
            entity.HasIndex(user => user.StudentId).IsUnique().HasFilter("\"StudentId\" IS NOT NULL");
            entity.HasIndex(user => user.StaffId).IsUnique().HasFilter("\"StaffId\" IS NOT NULL");
        });
        modelBuilder.Entity<AccessRole>(entity =>
        {
            entity.HasKey(role => role.Name);
            entity.Property(role => role.Name).HasMaxLength(32);
            entity.Property(role => role.BaseRole).HasMaxLength(32).IsRequired();
            entity.Property(role => role.Permissions).HasColumnType("text[]").IsRequired();
            entity.Property(role => role.Revision).IsConcurrencyToken();
        });
        modelBuilder.Entity<UserAdministrationState>(entity =>
        {
            entity.ToTable("UserAdministrationState");
            entity.Property(state => state.Revision).IsConcurrencyToken();
        });

        modelBuilder.Entity<RefreshToken>(entity =>
        {
            entity.HasIndex(token => token.TokenHash).IsUnique();
            entity.HasIndex(token => new { token.UserId, token.ExpiresAt });
            entity.Property(token => token.TokenHash).HasMaxLength(64).IsRequired();
            entity.Property(token => token.ReplacedByTokenHash).HasMaxLength(64);
            entity.Property(token => token.SecurityVersion).HasDefaultValue(0);
            entity.HasOne<AppUser>()
                .WithMany()
                .HasForeignKey(token => token.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
