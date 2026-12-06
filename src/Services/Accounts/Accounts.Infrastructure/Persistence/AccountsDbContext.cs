using Coaching.BuildingBlocks.Messaging.Auditing;
using Coaching.Accounts.Domain;
using Coaching.BuildingBlocks.Messaging.Notifications;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Accounts.Infrastructure;

public partial class AccountsDbContext(DbContextOptions<AccountsDbContext> options) : DbContext(options)
{
    public DbSet<FeeInvoice> FeeInvoices => Set<FeeInvoice>();
    public DbSet<FeePayment> FeePayments => Set<FeePayment>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.ConfigureAuditOutbox();
        builder.ConfigureNotificationOutbox();
        ConfigureStaff(builder);
        ConfigureTeacherAssignments(builder);
        ConfigureTeacherClasses(builder);
        ConfigureLedger(builder);
        ConfigureOrganogram(builder);
        builder.Entity<FeeInvoice>(entity =>
        {
            entity.Property(invoice => invoice.InvoiceNo).HasMaxLength(64).IsRequired();
            entity.Property(invoice => invoice.StudentNo).HasMaxLength(64).IsRequired();
            entity.Property(invoice => invoice.StudentName).HasMaxLength(256).IsRequired();
            entity.Property(invoice => invoice.BatchName).HasMaxLength(100);
            entity.Property(invoice => invoice.Title).HasMaxLength(200).IsRequired();
            entity.Property(invoice => invoice.Amount).HasPrecision(12, 2);
            entity.Property(invoice => invoice.PaidAmount).HasPrecision(12, 2);
            entity.Property(invoice => invoice.CancelReason).HasMaxLength(500);
            entity.Property(invoice => invoice.Revision).IsConcurrencyToken();
            entity.HasIndex(invoice => invoice.InvoiceNo).IsUnique();
            entity.HasIndex(invoice => new { invoice.StudentId, invoice.DueDate });
            entity.ToTable(table => table.HasCheckConstraint("CK_FeeInvoices_Balance",
                "\"Amount\" > 0 AND \"PaidAmount\" >= 0 AND \"PaidAmount\" <= \"Amount\""));
        });
        builder.Entity<FeePayment>(entity =>
        {
            entity.Property(payment => payment.ReceiptNo).HasMaxLength(64).IsRequired();
            entity.Property(payment => payment.Amount).HasPrecision(12, 2);
            entity.Property(payment => payment.Method).HasMaxLength(20).IsRequired();
            entity.Property(payment => payment.Reference).HasMaxLength(100);
            entity.Property(payment => payment.Notes).HasMaxLength(500);
            entity.HasIndex(payment => payment.RequestId).IsUnique();
            entity.HasIndex(payment => payment.ReceiptNo).IsUnique();
            entity.HasIndex(payment => payment.InvoiceId);
            entity.HasOne<FeeInvoice>().WithMany().HasForeignKey(payment => payment.InvoiceId).OnDelete(DeleteBehavior.Restrict);
            entity.ToTable(table => table.HasCheckConstraint("CK_FeePayments_Amount", "\"Amount\" > 0"));
        });
    }
}
