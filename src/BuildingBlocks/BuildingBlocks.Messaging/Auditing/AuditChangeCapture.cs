using Coaching.BuildingBlocks.Auditing;
using Coaching.BuildingBlocks.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Coaching.BuildingBlocks.Messaging.Auditing;

/// <summary>Only authoritative business entities are audited; projections and delivery/session state are excluded.</summary>
public static class AuditChangeCapture
{
    private static readonly IReadOnlyDictionary<string, string> Modules = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Coaching.Academic.Domain.AcademicClass"] = "academics",
        ["Coaching.Academic.Domain.AcademicBatch"] = "academics",
        ["Coaching.Academic.Domain.Subject"] = "academics",
        ["Coaching.Academic.Domain.BatchRoutineSlot"] = "academics",
        ["Coaching.Students.Domain.Student"] = "students",
        ["Coaching.Students.Domain.StudentPhoto"] = "students",
        ["Coaching.Attendance.Domain.ClassSession"] = "student-attendance",
        ["Coaching.Attendance.Domain.AttendanceRecord"] = "student-attendance",
        ["Coaching.Exams.Domain.Exam"] = "exams",
        ["Coaching.Exams.Domain.ExamResult"] = "exams",
        ["Coaching.Accounts.Domain.FeeInvoice"] = "fee-collections",
        ["Coaching.Accounts.Domain.FeePayment"] = "fee-collections",
        ["Coaching.Accounts.Domain.StaffMember"] = "employees",
        ["Coaching.Accounts.Domain.TeacherClassAssignment"] = "employees",
        ["Coaching.Accounts.Domain.TeacherBatchAssignment"] = "employees",
        ["Coaching.Accounts.Domain.StaffPayroll"] = "payroll",
        ["Coaching.Accounts.Domain.StaffPayrollPayment"] = "payroll",
        ["Coaching.Accounts.Domain.TeacherClassSession"] = "teacher-attendance",
        ["Coaching.Accounts.Domain.OrgPosition"] = "organogram",
        ["Coaching.Accounts.Domain.LedgerHead"] = "expense-heads",
        ["Coaching.Accounts.Domain.ExpenseVoucher"] = "expenses",
        ["Coaching.Accounts.Domain.LedgerOpening"] = "ledger",
        ["Coaching.Identity.Domain.AppUser"] = "user-accounts",
        ["Coaching.Identity.Domain.AccessRole"] = "access-control",
    };
    private static readonly HashSet<string> TechnicalFields = new(StringComparer.Ordinal)
        { "Revision", "SecurityVersion", "RequestId", "NormalizedName" };

    public static AuditRecorded? Capture(EntityEntry entry, string service, AuditActor actor, Guid eventId, DateTimeOffset occurredAt)
    {
        if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)
            || !Modules.TryGetValue(entry.Metadata.ClrType.FullName ?? "", out var module)) return null;
        var key = entry.Metadata.FindPrimaryKey();
        if (key is null) return null;
        var recordId = string.Join(":", key.Properties.Select(property => AuditValuePolicy.Format(
            entry.State == EntityState.Deleted ? entry.Property(property.Name).OriginalValue : entry.Property(property.Name).CurrentValue)));
        var changes = new List<AuditFieldChange>();
        foreach (var property in entry.Properties.OrderBy(property => property.Metadata.Name, StringComparer.Ordinal))
        {
            var field = property.Metadata.Name;
            if (TechnicalFields.Contains(field)) continue;
            if (entry.State == EntityState.Modified && (!property.IsModified || Equal(property))) continue;
            var before = entry.State == EntityState.Added ? null : property.OriginalValue;
            var after = entry.State == EntityState.Deleted ? null : property.CurrentValue;
            var sensitive = AuditValuePolicy.IsSensitiveField(field) || before is byte[] || after is byte[];
            changes.Add(new(field,
                sensitive && before is not null ? AuditValuePolicy.RedactedValue : AuditValuePolicy.Format(before),
                sensitive && after is not null ? AuditValuePolicy.RedactedValue : AuditValuePolicy.Format(after), sensitive));
        }
        if (changes.Count == 0) return null;
        var action = entry.State switch { EntityState.Added => "Create", EntityState.Deleted => "Delete", _ => "Update" };
        if (entry.State == EntityState.Modified && entry.Properties.FirstOrDefault(property => property.Metadata.Name == "IsActive") is { IsModified: true } active
            && active.OriginalValue is bool wasActive && active.CurrentValue is bool isActive && wasActive != isActive)
            action = isActive ? "Activate" : "Deactivate";
        var referenceNames = new[] { "StudentNo", "StaffNo", "InvoiceNo", "ReceiptNo", "VoucherNo", "Title", "FullName", "Name", "Code" };
        var reference = referenceNames.Select(name => entry.Properties.FirstOrDefault(property => property.Metadata.Name == name))
            .Where(property => property is not null).Select(property => AuditValuePolicy.Format(entry.State == EntityState.Deleted
                ? property!.OriginalValue : property!.CurrentValue)).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        return new(eventId, service, module, entry.Metadata.ClrType.Name, AuditValuePolicy.Limit(recordId, 128)!,
            AuditValuePolicy.Limit(reference, 256), action, occurredAt, actor.Id, actor.Name, actor.Role, actor.CorrelationId, changes);
    }

    private static bool Equal(PropertyEntry property) => property.Metadata.GetValueComparer()?.Equals(property.OriginalValue, property.CurrentValue)
        ?? Equals(property.OriginalValue, property.CurrentValue);
}
