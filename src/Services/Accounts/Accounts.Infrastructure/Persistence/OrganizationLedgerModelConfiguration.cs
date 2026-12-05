using Coaching.Accounts.Domain;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Accounts.Infrastructure;

public partial class AccountsDbContext
{
    public DbSet<LedgerHead> LedgerHeads => Set<LedgerHead>();
    public DbSet<ExpenseVoucher> ExpenseVouchers => Set<ExpenseVoucher>();
    public DbSet<LedgerOpening> LedgerOpenings => Set<LedgerOpening>();

    private static void ConfigureLedger(ModelBuilder builder)
    {
        builder.Entity<LedgerHead>(entity =>
        {
            entity.Property(item => item.Name).HasMaxLength(100).IsRequired();
            entity.Property(item => item.OriginalName).HasMaxLength(100).IsRequired();
            entity.Property(item => item.NormalizedName).HasMaxLength(100).IsRequired();
            entity.Property(item => item.Kind).HasMaxLength(10).IsRequired();
            entity.Property(item => item.Code).HasMaxLength(30).IsRequired();
            entity.Property(item => item.Revision).IsConcurrencyToken();
            entity.HasIndex(item => item.RequestId).IsUnique();
            entity.HasIndex(item => item.NormalizedName).IsUnique();
            entity.ToTable(table => table.HasCheckConstraint("CK_LedgerHeads_Type", "(\"IsSystem\" AND ((\"Kind\" = 'Income' AND \"Code\" = 'StudentPayments') OR (\"Kind\" = 'Expense' AND \"Code\" IN ('TeacherSalary','OfficeStaffSalary')))) OR (NOT \"IsSystem\" AND \"Kind\" = 'Expense' AND \"Code\" = 'Custom')"));
        });
        builder.Entity<ExpenseVoucher>(entity =>
        {
            entity.Property(item => item.VoucherNo).HasMaxLength(64).IsRequired();
            entity.Property(item => item.HeadName).HasMaxLength(100).IsRequired();
            entity.Property(item => item.Amount).HasPrecision(12, 2);
            entity.Property(item => item.Method).HasMaxLength(20).IsRequired();
            entity.Property(item => item.Payee).HasMaxLength(200).IsRequired();
            entity.Property(item => item.Description).HasMaxLength(300).IsRequired();
            entity.Property(item => item.Reference).HasMaxLength(100);
            entity.Property(item => item.Notes).HasMaxLength(500);
            entity.Property(item => item.CreatedByName).HasMaxLength(256).IsRequired();
            entity.Property(item => item.VoidReason).HasMaxLength(500);
            entity.Property(item => item.VoidedByName).HasMaxLength(256);
            entity.Property(item => item.Revision).IsConcurrencyToken();
            entity.HasIndex(item => item.RequestId).IsUnique();
            entity.HasIndex(item => item.VoucherNo).IsUnique();
            entity.HasIndex(item => new { item.PaidOn, item.HeadId });
            entity.HasOne<LedgerHead>().WithMany().HasForeignKey(item => item.HeadId).OnDelete(DeleteBehavior.Restrict);
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_ExpenseVouchers_Amount", "\"Amount\" > 0 AND \"Amount\" <= 10000000");
                table.HasCheckConstraint("CK_ExpenseVouchers_Method", "\"Method\" IN ('Cash','Bank','bKash','Nagad')");
                table.HasCheckConstraint("CK_ExpenseVouchers_Void", "NOT \"IsVoided\" OR (\"VoidReason\" IS NOT NULL AND \"VoidedAt\" IS NOT NULL AND \"VoidedById\" IS NOT NULL)");
            });
        });
        builder.Entity<LedgerOpening>(entity =>
        {
            entity.Property(item => item.Cash).HasPrecision(14, 2);
            entity.Property(item => item.Bank).HasPrecision(14, 2);
            entity.Property(item => item.BKash).HasPrecision(14, 2);
            entity.Property(item => item.Nagad).HasPrecision(14, 2);
            entity.Property(item => item.Reason).HasMaxLength(500).IsRequired();
            entity.Property(item => item.CreatedByName).HasMaxLength(256).IsRequired();
            entity.HasIndex(item => item.RequestId).IsUnique();
            entity.HasIndex(item => item.Revision).IsUnique();
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_LedgerOpenings_Revision", "\"Revision\" > 0");
                table.HasCheckConstraint("CK_LedgerOpenings_Amounts", "abs(\"Cash\") <= 1000000000 AND abs(\"Bank\") <= 1000000000 AND abs(\"BKash\") <= 1000000000 AND abs(\"Nagad\") <= 1000000000");
            });
        });
    }
}
