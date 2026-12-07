using System.Text.Json.Nodes;

namespace Coaching.DemoTransfer;

public sealed class TransferBundle
{
    public int FormatVersion { get; set; } = 1;
    public Guid PackageId { get; set; } = Guid.NewGuid();
    public DateTimeOffset ExportedAt { get; set; } = DateTimeOffset.UtcNow;
    public Dictionary<string, PgDatabase> Databases { get; set; } = new();
    public List<Guid> AdministratorIds { get; set; } = [];
    public MongoSnapshot Mongo { get; set; } = new();
}

public sealed class PgDatabase
{
    public string Service { get; set; } = "";
    public List<PgTable> Tables { get; set; } = [];
    public Dictionary<string, long> Sequences { get; set; } = new();
}

public sealed class PgTable
{
    public string Name { get; set; } = "";
    public List<PgColumn> Columns { get; set; } = [];
    public List<string> PrimaryKey { get; set; } = [];
    public JsonArray Rows { get; set; } = [];
}

public sealed record PgColumn(string Name, string DataType, bool Nullable, bool Generated, bool Identity);
public sealed record ImportCount(long Added, long Skipped, long Updated);

public sealed class MongoSnapshot
{
    public Dictionary<string, List<string>> Collections { get; set; } = new();
}

public static class Layout
{
    public static readonly Dictionary<string, string[]> Tables = new()
    {
        ["academic"] = ["AcademicClasses", "Subjects", "AcademicBatches", "BatchRoutineSlots"],
        ["students"] = ["Students", "StudentPhotos"],
        ["attendance"] = ["Students", "Sessions", "Records"],
        ["accounts"] = ["LedgerHeads", "StaffMembers", "StaffPayrolls", "StaffPayrollPayments",
            "TeacherClassAssignments", "TeacherBatchAssignments", "TeacherClassSessions", "FeeInvoices",
            "FeePayments", "ExpenseVouchers", "LedgerOpenings", "OrgChartState", "OrgPositions", "OrgChartChanges"],
        ["exams"] = ["Exams", "ExamResults"],
        ["identity"] = ["AccessRoles", "AppUsers", "UserNotifications", "AuditLogs"]
    };
    public static readonly string[] Services = ["academic", "students", "attendance", "accounts", "exams", "identity"];
    public static string Quote(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
    public static string Table(string name) => "public." + Quote(name);
    public static void AssertAllowed(PgDatabase database)
    {
        if (!Tables.TryGetValue(database.Service, out var allowed)
            || database.Tables.Count != allowed.Length
            || !database.Tables.Select(t => t.Name).Order().SequenceEqual(allowed.Order()))
            throw new InvalidOperationException("Unexpected service or business table set in transfer package.");
    }
}
