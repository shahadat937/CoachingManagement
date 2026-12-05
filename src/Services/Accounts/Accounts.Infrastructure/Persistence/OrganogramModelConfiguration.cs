using Coaching.Accounts.Domain;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Accounts.Infrastructure;

public partial class AccountsDbContext
{
    public DbSet<OrgChartState> OrgChartStates => Set<OrgChartState>();
    public DbSet<OrgPosition> OrgPositions => Set<OrgPosition>();
    public DbSet<OrgChartChange> OrgChartChanges => Set<OrgChartChange>();

    private static void ConfigureOrganogram(ModelBuilder builder)
    {
        builder.Entity<OrgChartState>(entity =>
        {
            entity.Property(item => item.Revision).IsConcurrencyToken();
            entity.Property(item => item.UpdatedByName).HasMaxLength(256);
            entity.ToTable("OrgChartState", table => table.HasCheckConstraint("CK_OrgChartState_Singleton",
                "\"Id\" = '0a6a0000-0000-4000-8000-000000000001'::uuid AND \"Revision\" >= 0"));
        });
        builder.Entity<OrgPosition>(entity =>
        {
            entity.Property(item => item.Title).HasMaxLength(120).IsRequired();
            entity.Property(item => item.Department).HasMaxLength(100);
            entity.Property(item => item.Notes).HasMaxLength(500);
            entity.HasOne<OrgPosition>().WithMany().HasForeignKey(item => item.ParentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.StaffId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(item => item.ParentId);
            entity.HasIndex(item => item.StaffId);
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_OrgPositions_Parent", "\"ParentId\" IS NULL OR \"ParentId\" <> \"Id\"");
                table.HasCheckConstraint("CK_OrgPositions_Title", "length(trim(\"Title\")) BETWEEN 2 AND 120");
                table.HasCheckConstraint("CK_OrgPositions_Order", "\"SortOrder\" BETWEEN 0 AND 10000");
            });
        });
        builder.Entity<OrgChartChange>(entity =>
        {
            entity.Property(item => item.PayloadHash).HasMaxLength(64).IsRequired();
            entity.Property(item => item.CreatedByName).HasMaxLength(256).IsRequired();
            entity.HasIndex(item => item.RequestId).IsUnique();
            entity.HasIndex(item => item.Revision).IsUnique();
            entity.ToTable(table => table.HasCheckConstraint("CK_OrgChartChanges_Revision", "\"Revision\" > 0"));
        });
    }
}
