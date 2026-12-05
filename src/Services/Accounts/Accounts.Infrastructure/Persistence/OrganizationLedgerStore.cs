using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Coaching.Accounts.Application;
using Coaching.Accounts.Application.Features;
using Coaching.Accounts.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Coaching.Accounts.Infrastructure;

public sealed class OrganizationLedgerStore(AccountsDbContext db) : IOrganizationLedgerStore
{
    public async Task<IReadOnlyList<LedgerHead>> HeadsAsync(CancellationToken ct) =>
        await db.LedgerHeads.AsNoTracking().OrderByDescending(item => item.IsSystem).ThenBy(item => item.Name).ToListAsync(ct);
    public Task<LedgerHead?> HeadAsync(Guid id, bool tracked, CancellationToken ct) =>
        (tracked ? db.LedgerHeads : db.LedgerHeads.AsNoTracking()).SingleOrDefaultAsync(item => item.Id == id, ct);
    public Task<LedgerHead?> HeadByRequestAsync(Guid requestId, CancellationToken ct) =>
        db.LedgerHeads.AsNoTracking().SingleOrDefaultAsync(item => item.RequestId == requestId, ct);
    public async Task AddHeadAsync(LedgerHead head, CancellationToken ct) => await db.LedgerHeads.AddAsync(head, ct);
    public Task<ExpenseVoucher?> ExpenseAsync(Guid id, bool tracked, CancellationToken ct) =>
        (tracked ? db.ExpenseVouchers : db.ExpenseVouchers.AsNoTracking()).SingleOrDefaultAsync(item => item.Id == id, ct);
    public Task<ExpenseVoucher?> ExpenseByRequestAsync(Guid requestId, CancellationToken ct) =>
        db.ExpenseVouchers.AsNoTracking().SingleOrDefaultAsync(item => item.RequestId == requestId, ct);
    public async Task AddExpenseAsync(ExpenseVoucher expense, CancellationToken ct) => await db.ExpenseVouchers.AddAsync(expense, ct);
    public async Task<IReadOnlyList<LedgerOpening>> OpeningsAsync(CancellationToken ct) =>
        await db.LedgerOpenings.AsNoTracking().OrderByDescending(item => item.Revision).ToListAsync(ct);
    public Task<LedgerOpening?> OpeningByRequestAsync(Guid requestId, CancellationToken ct) =>
        db.LedgerOpenings.AsNoTracking().SingleOrDefaultAsync(item => item.RequestId == requestId, ct);
    public async Task AddOpeningAsync(LedgerOpening opening, CancellationToken ct) => await db.LedgerOpenings.AddAsync(opening, ct);
    public void ClearChanges() => db.ChangeTracker.Clear();
    public async Task SaveAsync(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new FinanceConflictException("This record changed. Reload it and try again."); }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: "23505" })
        { throw new FinanceConflictException("This head, voucher or opening revision already exists. Reload and check before retrying."); }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: "23514" or "23503" })
        { throw new FinanceConflictException("This ledger change conflicts with its saved records. Reload and check the values."); }
    }

    public async Task<ExpensePage> ExpensesAsync(LedgerFilter filter, bool includeVoided, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var query = db.ExpenseVouchers.AsNoTracking().Where(item => item.PaidOn >= filter.From && item.PaidOn <= filter.To);
        if (filter.HeadId is { } head) query = query.Where(item => item.HeadId == head);
        if (!includeVoided) query = query.Where(item => !item.IsVoided);
        var count = await query.CountAsync(ct);
        var amount = await query.Where(item => !item.IsVoided).SumAsync(item => (decimal?)item.Amount, ct) ?? 0;
        var rows = await query.OrderByDescending(item => item.PaidOn).ThenByDescending(item => item.CreatedAt).ThenBy(item => item.Id)
            .Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize).ToListAsync(ct);
        await transaction.CommitAsync(ct);
        return new(rows.Select(LedgerRules.Expense).ToArray(), count, filter.Page, filter.PageSize,
            (int)Math.Ceiling(count / (double)filter.PageSize), amount);
    }

    public async Task<LedgerReport> ReportAsync(LedgerFilter filter, CancellationToken ct)
    {
        // Every query in this response uses a single PostgreSQL snapshot. All-page
        // exports can additionally send ExpectedVersion to reject intervening edits.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var opening = await db.LedgerOpenings.AsNoTracking().OrderByDescending(item => item.Revision).FirstOrDefaultAsync(ct);
        if (opening is not null && filter.From < opening.AsOf)
            throw new FinanceInputException("from", "The report start date precedes the configured opening balance date. Choose that date or a later period.");
        if (filter.HeadId is { } headId && !await db.LedgerHeads.AsNoTracking().AnyAsync(item => item.Id == headId, ct))
            throw new FinanceInputException("headId", "Select an existing ledger head.");

        var version = await VersionAsync(filter, ct);
        if (filter.ExpectedVersion is { } expected && expected != version)
            throw new FinanceConflictException("The ledger changed while this report was being read. Refresh the report and try again.");
        var start = opening?.AsOf ?? new DateOnly(2000, 1, 1);
        var initial = OpeningAmount(opening, filter.Method);
        var parameters = new Dictionary<string, object?>
        {
            ["start"] = start, ["from"] = filter.From, ["to"] = filter.To,
            ["head"] = filter.HeadId, ["method"] = filter.Method, ["offset"] = (filter.Page - 1) * filter.PageSize, ["take"] = filter.PageSize,
        };
        decimal prior = 0, income = 0, expense = 0; int count = 0;
        await using (var command = Command(Movements + """
            SELECT COALESCE(SUM("Income" - "Expense") FILTER (WHERE "Date" < @from),0),
                COALESCE(SUM("Income") FILTER (WHERE "Date" >= @from),0),
                COALESCE(SUM("Expense") FILTER (WHERE "Date" >= @from),0),
                COUNT(*) FILTER (WHERE "Date" >= @from)
            FROM scoped
            """, parameters))
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            await reader.ReadAsync(ct); prior = reader.GetDecimal(0); income = reader.GetDecimal(1); expense = reader.GetDecimal(2); count = checked((int)reader.GetInt64(3));
        }
        decimal? openingAmount = filter.HeadId is null ? initial + prior : null;
        var rows = new List<LedgerRow>();
        await using (var command = Command(Movements + """
            SELECT "Id","Source","SourceId","Date","CreatedAt","VoucherNo","HeadId","HeadName","HeadCode","Description","Party","Method","Income","Expense",
                SUM("Income"-"Expense") OVER (ORDER BY "Date","CreatedAt","Source","Id" ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) AS "Running"
            FROM scoped WHERE "Date" >= @from
            ORDER BY "Date","CreatedAt","Source","Id" OFFSET @offset LIMIT @take
            """, parameters))
        await using (var reader = await command.ExecuteReaderAsync(ct))
            while (await reader.ReadAsync(ct)) rows.Add(new(reader.GetGuid(0), reader.GetString(1), reader.GetGuid(2),
                reader.GetFieldValue<DateOnly>(3), reader.GetFieldValue<DateTimeOffset>(4), reader.GetString(5), reader.GetGuid(6),
                reader.GetString(7), reader.GetString(8), reader.GetString(9), reader.GetString(10), reader.GetString(11),
                reader.GetDecimal(12), reader.GetDecimal(13), openingAmount is { } balance ? balance + reader.GetDecimal(14) : null));
        var heads = new List<LedgerHeadTotal>();
        await using (var command = Command(Movements + """
            SELECT m."HeadId", h."Name", h."Code", SUM(m."Income"), SUM(m."Expense")
            FROM scoped m JOIN "LedgerHeads" h ON h."Id" = m."HeadId" WHERE m."Date" >= @from
            GROUP BY m."HeadId", h."Name", h."Code" ORDER BY h."Name",m."HeadId"
            """, parameters))
        await using (var reader = await command.ExecuteReaderAsync(ct))
            while (await reader.ReadAsync(ct)) heads.Add(new(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetDecimal(3), reader.GetDecimal(4)));
        var methods = new List<LedgerMethodTotal>();
        await using (var command = Command(Movements + """
            SELECT "Method", SUM("Income"), SUM("Expense") FROM scoped WHERE "Date" >= @from GROUP BY "Method" ORDER BY "Method"
            """, parameters))
        await using (var reader = await command.ExecuteReaderAsync(ct))
            while (await reader.ReadAsync(ct)) methods.Add(new(reader.GetString(0), reader.GetDecimal(1), reader.GetDecimal(2)));
        decimal legacyIncome, legacyExpense;
        await using (var command = Command("""
            SELECT
                COALESCE((SELECT SUM(GREATEST(i."PaidAmount"-COALESCE(p."Paid",0),0)) FROM "FeeInvoices" i
                    LEFT JOIN (SELECT "InvoiceId",SUM("Amount") AS "Paid" FROM "FeePayments" GROUP BY "InvoiceId") p ON p."InvoiceId"=i."Id"),0),
                COALESCE((SELECT SUM(GREATEST(s."PaidAmount"-COALESCE(p."Paid",0),0)) FROM "StaffPayrolls" s
                    LEFT JOIN (SELECT "PayrollId",SUM("Amount") AS "Paid" FROM "StaffPayrollPayments" GROUP BY "PayrollId") p ON p."PayrollId"=s."Id"),0)
            """, new Dictionary<string, object?>()))
        await using (var reader = await command.ExecuteReaderAsync(ct))
        { await reader.ReadAsync(ct); legacyIncome = reader.GetDecimal(0); legacyExpense = reader.GetDecimal(1); }
        await transaction.CommitAsync(ct);
        return new(filter.From, filter.To, filter.HeadId, filter.Method, opening is not null, opening?.AsOf, openingAmount,
            income, expense, income - expense, openingAmount + income - expense, rows, count, filter.Page, filter.PageSize,
            (int)Math.Ceiling(count / (double)filter.PageSize), heads, methods, legacyIncome, legacyExpense, version);
    }

    private async Task<string> VersionAsync(LedgerFilter filter, CancellationToken ct)
    {
        // Every mutable visible source has a monotonic revision. Receipts and
        // payroll payouts are append-only. Conservative global invalidation is
        // intentional, including edits outside the selected period.
        await using var command = Command("""
            SELECT (SELECT COUNT(*) FROM "FeePayments"), (SELECT COUNT(*) FROM "StaffPayrollPayments"),
                (SELECT COUNT(*) FROM "ExpenseVouchers"), (SELECT COALESCE(SUM("Revision"::bigint),0) FROM "ExpenseVouchers"),
                (SELECT COUNT(*) FROM "LedgerHeads"), (SELECT COALESCE(SUM("Revision"::bigint),0) FROM "LedgerHeads"),
                (SELECT COALESCE(MAX("Revision"),0) FROM "LedgerOpenings"),
                (SELECT COALESCE(SUM("PaidAmount"),0) FROM "FeeInvoices"),
                (SELECT COALESCE(SUM("PaidAmount"),0) FROM "StaffPayrolls")
            """, new Dictionary<string, object?>());
        await using var reader = await command.ExecuteReaderAsync(ct); await reader.ReadAsync(ct);
        var state = string.Join('|', Enumerable.Range(0, reader.FieldCount).Select(i => Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture)))
            + $"|{filter.From:yyyy-MM-dd}|{filter.To:yyyy-MM-dd}|{filter.HeadId}|{filter.Method}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(state))).ToLowerInvariant();
    }

    private DbCommand Command(string sql, IReadOnlyDictionary<string, object?> values)
    {
        var command = db.Database.GetDbConnection().CreateCommand(); command.CommandText = sql;
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        foreach (var (key, value) in values)
        {
            var parameter = command.CreateParameter(); parameter.ParameterName = key; parameter.Value = value ?? DBNull.Value;
            parameter.DbType = key switch
            {
                "start" or "from" or "to" => DbType.Date,
                "head" => DbType.Guid,
                "offset" or "take" => DbType.Int32,
                _ => DbType.String,
            };
            command.Parameters.Add(parameter);
        }
        return command;
    }

    private static decimal OpeningAmount(LedgerOpening? opening, string? method) => opening is null ? 0 : method switch
    {
        "Cash" => opening.Cash, "Bank" => opening.Bank, "bKash" => opening.BKash, "Nagad" => opening.Nagad,
        _ => opening.Cash + opening.Bank + opening.BKash + opening.Nagad,
    };

    private const string Movements = """
        WITH movements AS (
            SELECT p."Id", 'StudentPayment'::text AS "Source",p."InvoiceId" AS "SourceId",p."PaidOn" AS "Date",p."CreatedAt",p."ReceiptNo"::text AS "VoucherNo",
                '71ed0000-0000-4000-8000-000000000001'::uuid AS "HeadId",'Student payments'::text AS "HeadName",'StudentPayments'::text AS "HeadCode",
                i."Title"::text AS "Description",(i."StudentNo" || ' · ' || i."StudentName")::text AS "Party",p."Method"::text,p."Amount" AS "Income",0::numeric AS "Expense"
            FROM "FeePayments" p JOIN "FeeInvoices" i ON i."Id"=p."InvoiceId"
            UNION ALL
            SELECT p."Id",'SalaryPayment'::text,p."PayrollId",p."PaidOn",p."CreatedAt",p."VoucherNo"::text,
                CASE WHEN s."StaffType"='Teacher' THEN '71ed0000-0000-4000-8000-000000000002'::uuid ELSE '71ed0000-0000-4000-8000-000000000003'::uuid END,
                CASE WHEN s."StaffType"='Teacher' THEN 'Teacher salary'::text ELSE 'Office staff salary'::text END,
                CASE WHEN s."StaffType"='Teacher' THEN 'TeacherSalary'::text ELSE 'OfficeStaffSalary'::text END,
                ('Salary ' || to_char(s."Month",'YYYY-MM'))::text,(s."StaffNo" || ' · ' || s."StaffName")::text,p."Method"::text,0::numeric,p."Amount"
            FROM "StaffPayrollPayments" p JOIN "StaffPayrolls" s ON s."Id"=p."PayrollId"
            UNION ALL
            SELECT e."Id",'Expense'::text,e."Id",e."PaidOn",e."CreatedAt",e."VoucherNo"::text,e."HeadId",e."HeadName"::text,'Custom'::text,
                e."Description"::text,e."Payee"::text,e."Method"::text,0::numeric,e."Amount"
            FROM "ExpenseVouchers" e WHERE NOT e."IsVoided"
        ), scoped AS (
            SELECT * FROM movements WHERE "Date">=@start AND "Date"<=@to
                AND (@head IS NULL OR "HeadId"=@head) AND (@method IS NULL OR "Method"=@method)
        )
        """;
}
