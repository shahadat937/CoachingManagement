using System.Text;
using System.Text.Json;
using Coaching.BuildingBlocks.Auditing;
using Coaching.BuildingBlocks.Contracts;
using Coaching.Identity.Application;
using Coaching.Identity.Domain;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Identity.Infrastructure.Messaging;

public sealed class AuditRecordedConsumer(IdentityDbContext db) : IConsumer<AuditRecorded>
{
    public async Task Consume(ConsumeContext<AuditRecorded> context)
    {
        var command = BuildInsert(Normalize(context.Message));
        await db.Database.ExecuteSqlRawAsync(command.Sql, command.Parameters, context.CancellationToken);
    }

    private static readonly IReadOnlyDictionary<string, (string Service, string Module)> Records =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["AcademicClass"] = ("academic", "academics"), ["AcademicBatch"] = ("academic", "academics"),
            ["Subject"] = ("academic", "academics"), ["BatchRoutineSlot"] = ("academic", "academics"),
            ["Student"] = ("students", "students"), ["StudentPhoto"] = ("students", "students"),
            ["ClassSession"] = ("attendance", "student-attendance"), ["AttendanceRecord"] = ("attendance", "student-attendance"),
            ["Exam"] = ("exams", "exams"), ["ExamResult"] = ("exams", "exams"),
            ["FeeInvoice"] = ("accounts", "fee-collections"), ["FeePayment"] = ("accounts", "fee-collections"),
            ["StaffMember"] = ("accounts", "employees"), ["TeacherClassAssignment"] = ("accounts", "employees"),
            ["TeacherBatchAssignment"] = ("accounts", "employees"), ["StaffPayroll"] = ("accounts", "payroll"),
            ["StaffPayrollPayment"] = ("accounts", "payroll"), ["TeacherClassSession"] = ("accounts", "teacher-attendance"),
            ["OrgPosition"] = ("accounts", "organogram"), ["LedgerHead"] = ("accounts", "expense-heads"),
            ["ExpenseVoucher"] = ("accounts", "expenses"), ["LedgerOpening"] = ("accounts", "ledger"),
            ["Device"] = ("devices", "devices"), ["AppUser"] = ("identity", "user-accounts"),
            ["AccessRole"] = ("identity", "access-control"),
        };

    internal static AuditLog Normalize(AuditRecorded message)
    {
        if (message.EventId == Guid.Empty || string.IsNullOrWhiteSpace(message.RecordId) || message.RecordId.Length > 128
            || !Records.TryGetValue(message.EntityType ?? "", out var record)
            || record.Service != message.Service || record.Module != message.Module
            || !AuditLogInput.Actions.Contains(message.Action, StringComparer.Ordinal)
            || message.OccurredAt == default || message.Changes is null || message.Changes.Count is < 1 or > 512)
            throw new ArgumentException("The audit event contains invalid record metadata.");

        var changes = message.Changes.Select(change =>
        {
            if (change is null || string.IsNullOrWhiteSpace(change.Field) || change.Field.Length > 128 || change.Field.Any(char.IsControl))
                throw new ArgumentException("The audit event contains an invalid field.");
            var redacted = change.Redacted || AuditValuePolicy.IsSensitiveField(change.Field);
            return new AuditFieldChange(change.Field, redacted ? null : Limit(change.Before, 2000),
                redacted ? null : Limit(change.After, 2000), redacted);
        }).ToArray();

        return new AuditLog
        {
            Id = message.EventId, Service = record.Service, Module = record.Module, EntityType = message.EntityType!,
            RecordId = message.RecordId, Reference = Limit(message.Reference, 256), Action = message.Action,
            OccurredAt = message.OccurredAt.ToUniversalTime(), ActorId = message.ActorId == Guid.Empty ? null : message.ActorId,
            ActorName = Limit(message.ActorName, 200) is { Length: > 0 } name ? name : "System",
            ActorRole = Limit(message.ActorRole, 32), CorrelationId = Limit(message.CorrelationId, 128) ?? "",
            ChangesJson = JsonSerializer.Serialize(changes),
        };
    }

    private static string? Limit(string? value, int length) => value is null ? null : value.Length <= length ? value : value[..length];

    internal static AuditInsert BuildInsert(AuditLog row)
    {
        var sql = new StringBuilder("INSERT INTO \"AuditLogs\" (\"Id\",\"Service\",\"Module\",\"EntityType\",\"RecordId\",\"Reference\",\"Action\",\"OccurredAt\",\"ActorId\",\"ActorName\",\"ActorRole\",\"CorrelationId\",\"ChangesJson\") VALUES (");
        var parameters = new List<object>();
        object?[] values = [row.Id, row.Service, row.Module, row.EntityType, row.RecordId, row.Reference,
            row.Action, row.OccurredAt, row.ActorId, row.ActorName, row.ActorRole, row.CorrelationId, row.ChangesJson];
        for (var index = 0; index < values.Length; index++)
        {
            if (index > 0) sql.Append(',');
            if (values[index] is { } value) { sql.Append('{').Append(parameters.Count).Append('}'); parameters.Add(value); }
            else sql.Append("NULL");
        }
        sql.Append(") ON CONFLICT (\"Id\") DO NOTHING;");
        return new(sql.ToString(), parameters.ToArray());
    }
}

internal sealed record AuditInsert(string Sql, object[] Parameters);
