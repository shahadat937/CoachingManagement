using Coaching.Accounts.Domain;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Accounts.Infrastructure;

public partial class AccountsDbContext
{
    public DbSet<StaffMember> StaffMembers => Set<StaffMember>();
    public DbSet<StaffPayroll> StaffPayrolls => Set<StaffPayroll>();
    public DbSet<StaffPayrollPayment> StaffPayrollPayments => Set<StaffPayrollPayment>();

    private static void ConfigureStaff(ModelBuilder builder)
    {
        builder.Entity<StaffMember>(entity =>
        {
            entity.Property(staff => staff.StaffNo).HasMaxLength(32).IsRequired();
            entity.Property(staff => staff.FullName).HasMaxLength(256).IsRequired();
            entity.Property(staff => staff.StaffType).HasMaxLength(20).IsRequired();
            entity.Property(staff => staff.EmploymentType).HasMaxLength(20).IsRequired();
            entity.Property(staff => staff.PaymentType).HasMaxLength(20).IsRequired();
            entity.Property(staff => staff.Phone).HasMaxLength(32);
            entity.Property(staff => staff.Designation).HasMaxLength(100);
            entity.Property(staff => staff.Rate).HasPrecision(12, 2);
            entity.Property(staff => staff.Revision).IsConcurrencyToken();
            entity.HasIndex(staff => staff.StaffNo).IsUnique();
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_StaffMembers_Rate", "\"Rate\" > 0 AND \"Rate\" <= 10000000");
                table.HasCheckConstraint("CK_StaffMembers_Types", "\"StaffType\" IN ('Teacher','OfficeStaff') AND \"EmploymentType\" IN ('FullTime','PartTime') AND \"PaymentType\" IN ('FixedSalary','PerClass')");
            });
        });
        builder.Entity<StaffPayroll>(entity =>
        {
            entity.Property(payroll => payroll.StaffNo).HasMaxLength(32).IsRequired();
            entity.Property(payroll => payroll.StaffName).HasMaxLength(256).IsRequired();
            entity.Property(payroll => payroll.StaffType).HasMaxLength(20).IsRequired();
            entity.Property(payroll => payroll.EmploymentType).HasMaxLength(20).IsRequired();
            entity.Property(payroll => payroll.PaymentType).HasMaxLength(20).IsRequired();
            entity.Property(payroll => payroll.Rate).HasPrecision(12, 2);
            entity.Property(payroll => payroll.Amount).HasPrecision(12, 2);
            entity.Property(payroll => payroll.PaidAmount).HasPrecision(12, 2);
            entity.Property(payroll => payroll.AdjustmentReason).HasMaxLength(500);
            entity.Property(payroll => payroll.Revision).IsConcurrencyToken();
            entity.HasIndex(payroll => new { payroll.StaffId, payroll.Month }).IsUnique();
            entity.HasIndex(payroll => payroll.RequestId).IsUnique();
            entity.HasOne<StaffMember>().WithMany().HasForeignKey(payroll => payroll.StaffId).OnDelete(DeleteBehavior.Restrict);
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_StaffPayrolls_Balance", "\"Rate\" > 0 AND \"Amount\" = \"Rate\" * \"Units\" AND \"Amount\" <= 10000000 AND \"PaidAmount\" >= 0 AND \"PaidAmount\" <= \"Amount\"");
                table.HasCheckConstraint("CK_StaffPayrolls_Units", "\"Units\" BETWEEN 1 AND 1000 AND \"OriginalUnits\" BETWEEN 0 AND 1000 AND (\"IsAttendanceBased\" OR \"OriginalUnits\" >= 1) AND (\"PaymentType\" <> 'FixedSalary' OR \"Units\" = 1) AND (NOT \"IsAttendanceBased\" OR (\"StaffType\" = 'Teacher' AND \"PaymentType\" = 'PerClass'))");
                table.HasCheckConstraint("CK_StaffPayrolls_Month", "EXTRACT(DAY FROM \"Month\") = 1");
            });
        });
        builder.Entity<StaffPayrollPayment>(entity =>
        {
            entity.Property(payment => payment.VoucherNo).HasMaxLength(64).IsRequired();
            entity.Property(payment => payment.Amount).HasPrecision(12, 2);
            entity.Property(payment => payment.Method).HasMaxLength(20).IsRequired();
            entity.Property(payment => payment.Reference).HasMaxLength(100);
            entity.Property(payment => payment.Notes).HasMaxLength(500);
            entity.HasIndex(payment => payment.RequestId).IsUnique();
            entity.HasIndex(payment => payment.VoucherNo).IsUnique();
            entity.HasIndex(payment => payment.PayrollId);
            entity.HasOne<StaffPayroll>().WithMany().HasForeignKey(payment => payment.PayrollId).OnDelete(DeleteBehavior.Restrict);
            entity.ToTable(table => table.HasCheckConstraint("CK_StaffPayrollPayments_Amount", "\"Amount\" > 0"));
        });
    }
}
