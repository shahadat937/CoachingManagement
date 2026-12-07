using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using NpgsqlTypes;

namespace Coaching.DemoTransfer;

public static class PgImport
{
    private const string ClassSequence = "AcademicClassLevelSequence";
    private static readonly HashSet<Guid> SystemLedgerHeads =
    [
        Guid.Parse("71ed0000-0000-4000-8000-000000000001"),
        Guid.Parse("71ed0000-0000-4000-8000-000000000002"),
        Guid.Parse("71ed0000-0000-4000-8000-000000000003")
    ];

    public static async Task<PgImportSession> StageAsync(PgDatabase snapshot, string connectionString,
        CancellationToken ct = default)
    {
        Layout.AssertAllowed(snapshot);
        var connection = new NpgsqlConnection(connectionString);
        NpgsqlTransaction? transaction = null;
        string? currentTable = null;
        var operation = "validating_sequences";
        try
        {
            ValidateSequences(snapshot);
            operation = "opening_connection";
            await connection.OpenAsync(ct);
            operation = "starting_transaction";
            transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
            operation = "setting_transaction_options";
            await ExecuteAsync(connection, transaction,
                "SET LOCAL lock_timeout = '10s'; SET LOCAL statement_timeout = '120s'; SET LOCAL TIME ZONE 'UTC';", ct);
            if (snapshot.Service == "academic")
            {
                // The application's class allocator and startup repair use this same lock.
                operation = "acquiring_class_allocator_lock";
                await ExecuteAsync(connection, transaction, "SELECT pg_advisory_xact_lock(81039321);", ct);
            }
            var tableNames = Layout.Tables[snapshot.Service];
            operation = "locking_business_tables";
            await ExecuteAsync(connection, transaction,
                "LOCK TABLE " + string.Join(", ", tableNames.Select(Layout.Table)) + " IN SHARE ROW EXCLUSIVE MODE;", ct);

            var byName = snapshot.Tables.ToDictionary(t => t.Name, StringComparer.Ordinal);
            foreach (var name in tableNames)
            {
                currentTable = name;
                operation = "validating_metadata";
                await ValidateMetadataAsync(connection, transaction, byName[name], ct);
            }
            var counts = new Dictionary<string, ImportCount>(StringComparer.Ordinal);
            foreach (var name in tableNames)
            {
                currentTable = name;
                var table = byName[name];
                var writable = table.Columns.Where(c => !c.Generated && !c.Identity).Select(c => c.Name).ToArray();
                var ignored = table.Columns.Where(c => c.Generated || c.Identity).Select(c => c.Name).ToArray();
                operation = "ordering_rows";
                var rows = name == "OrgPositions" ? ParentFirst(table.Rows) : ObjectRows(table.Rows);
                long added = 0, skipped = 0, updated = 0;
                foreach (var row in rows)
                {
                    operation = "validating_row";
                    ValidateRow(table, row);
                    operation = "comparing_existing_row";
                    var same = await ExistingEqualsAsync(connection, transaction, table, row, ignored, ct);
                    if (same == true)
                    {
                        skipped++;
                        continue;
                    }
                    if (same == false)
                    {
                        operation = "checking_existing_baseline";
                        if (await PreserveBaselineAsync(connection, transaction, table, row, ignored, ct))
                        {
                            skipped++;
                            continue;
                        }
                        operation = "checking_organization_chart_baseline";
                        if (table.Name == "OrgChartState" &&
                            await ReplaceEmptyChartBaselineAsync(connection, transaction, table, row, writable, ct))
                        {
                            updated++;
                            continue;
                        }
                        throw ValidationFailure("existing_primary_key_conflict");
                    }
                    operation = "checking_organization_chart_baseline";
                    if (table.Name == "OrgChartState" && !await EmptyChartAsync(connection, transaction, ct))
                        throw ValidationFailure("existing_organization_chart_conflict");

                    var columns = string.Join(", ", writable.Select(Layout.Quote));
                    var sql = $"INSERT INTO {Layout.Table(name)} ({columns}) SELECT {columns} " +
                              $"FROM jsonb_populate_record(NULL::{Layout.Table(name)}, @row);";
                    operation = "inserting_row";
                    await using var insert = RowCommand(sql, connection, transaction, row);
                    if (await insert.ExecuteNonQueryAsync(ct) != 1)
                        throw ValidationFailure("unexpected_insert_count");
                    added++;
                }
                counts[name] = new(added, skipped, updated);
            }
            currentTable = null;
            var sourceClassSequence = snapshot.Service == "academic" ? snapshot.Sequences[ClassSequence] : (long?)null;
            operation = "validating_class_sequence";
            if (sourceClassSequence is not null)
                await ValidateClassSequenceAsync(connection, transaction, sourceClassSequence.Value, ct);
            return new PgImportSession(snapshot.Service, connection, transaction, counts, sourceClassSequence);
        }
        catch (Exception exception)
        {
            var rollbackConfirmed = transaction is null;
            if (transaction is not null)
            {
                try
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    rollbackConfirmed = true;
                }
                catch { }
                try { await transaction.DisposeAsync(); } catch { }
            }
            try { await connection.DisposeAsync(); } catch { }
            // PostgreSQL constraint details can contain complete rows, including user data.
            var failure = new InvalidOperationException($"PostgreSQL staging failed for {snapshot.Service}" +
                (currentTable is null ? "." : $" / {currentTable}.") +
                (rollbackConfirmed ? " The database transaction was rolled back;" :
                    " Rollback could not be confirmed; verify database state before retrying;") +
                " check metadata or conflicting business records without displaying row values.");
            failure.Data["TransferService"] = snapshot.Service;
            failure.Data["TransferTable"] = currentTable ?? "";
            failure.Data["TransferOperation"] = operation;
            failure.Data["TransferReason"] = exception.Data["TransferReason"] as string ??
                (exception is PostgresException ? "postgresql_error" : "operation_failed");
            failure.Data["TransferSqlState"] = exception.Data["TransferSqlState"] as string ??
                (exception as PostgresException)?.SqlState ?? "";
            failure.Data["TransferRollbackConfirmed"] = rollbackConfirmed;
            if (exception.Data["TransferColumn"] is string column)
                failure.Data["TransferColumn"] = column;
            throw failure;
        }
    }

    private static InvalidOperationException ValidationFailure(string reason, string? column = null)
    {
        var exception = new InvalidOperationException("Business-data transfer validation failed.");
        exception.Data["TransferReason"] = reason;
        if (column is not null && column.Length <= 63 &&
            column.All(character => char.IsAsciiLetterOrDigit(character) || character == '_'))
            exception.Data["TransferColumn"] = column;
        return exception;
    }

    private static void ValidateSequences(PgDatabase snapshot)
    {
        if (snapshot.Service == "academic")
        {
            if (snapshot.Sequences.Count != 1 || !snapshot.Sequences.TryGetValue(ClassSequence, out var value) || value < 13)
                throw ValidationFailure("invalid_source_class_sequence");
        }
        else if (snapshot.Sequences.Count != 0)
            throw ValidationFailure("unexpected_source_sequence");
    }

    private static async Task ValidateMetadataAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        PgTable table, CancellationToken ct)
    {
        const string columnsSql = """
            SELECT a.attname, format_type(a.atttypid, a.atttypmod), NOT a.attnotnull,
                   a.attgenerated <> '', a.attidentity <> ''
            FROM pg_attribute a
            JOIN pg_class c ON c.oid = a.attrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'public' AND c.relname = @table
              AND c.relkind = 'r' AND a.attnum > 0 AND NOT a.attisdropped
            ORDER BY a.attnum;
            """;
        var target = new List<PgColumn>();
        await using (var command = new NpgsqlCommand(columnsSql, connection, transaction))
        {
            command.Parameters.AddWithValue("table", table.Name);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                target.Add(new(reader.GetString(0), reader.GetString(1), reader.GetBoolean(2),
                    reader.GetBoolean(3), reader.GetBoolean(4)));
        }
        if (target.Count == 0) throw ValidationFailure("target_table_missing");
        if (table.Columns.Select(c => c.Name).Distinct(StringComparer.Ordinal).Count() != table.Columns.Count)
            throw ValidationFailure("duplicate_source_column");
        var sourceByName = table.Columns.ToDictionary(column => column.Name, StringComparer.Ordinal);
        var targetByName = target.ToDictionary(column => column.Name, StringComparer.Ordinal);
        foreach (var column in table.Columns)
        {
            if (!targetByName.TryGetValue(column.Name, out var actual))
                throw ValidationFailure("target_column_missing", column.Name);
            if (!TextTypesCompatible(table, column, actual) &&
                !await NumericTypesCompatibleAsync(connection, transaction, table, column, actual, ct) &&
                column.DataType != actual.DataType)
                throw ValidationFailure("column_type_mismatch", column.Name);
            if (column.Nullable != actual.Nullable) throw ValidationFailure("column_nullability_mismatch", column.Name);
            if (column.Generated != actual.Generated) throw ValidationFailure("column_generated_mismatch", column.Name);
            if (column.Identity != actual.Identity) throw ValidationFailure("column_identity_mismatch", column.Name);
        }
        foreach (var column in target)
            if (!sourceByName.ContainsKey(column.Name)) throw ValidationFailure("unexpected_target_column", column.Name);

        const string keysSql = """
            SELECT a.attname
            FROM pg_index i
            JOIN pg_class c ON c.oid = i.indrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            CROSS JOIN LATERAL unnest(i.indkey) WITH ORDINALITY AS k(attnum, ordinal)
            JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum = k.attnum
            WHERE n.nspname = 'public' AND c.relname = @table AND i.indisprimary
            ORDER BY k.ordinal;
            """;
        var keys = new List<string>();
        await using (var command = new NpgsqlCommand(keysSql, connection, transaction))
        {
            command.Parameters.AddWithValue("table", table.Name);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) keys.Add(reader.GetString(0));
        }
        if (keys.Count == 0 || !keys.SequenceEqual(table.PrimaryKey, StringComparer.Ordinal) ||
            table.Columns.Any(c => keys.Contains(c.Name, StringComparer.Ordinal) && (c.Generated || c.Identity)))
            throw ValidationFailure("primary_key_metadata_mismatch");
    }

    private static bool TextTypesCompatible(PgTable table, PgColumn source, PgColumn target)
    {
        if (!TryTextLimit(source.DataType, out _) || !TryTextLimit(target.DataType, out var targetLimit))
            return false;
        if (source.Generated || source.Identity) return true;
        foreach (var row in ObjectRows(table.Rows))
        {
            if (!row.TryGetPropertyValue(source.Name, out var node))
                throw ValidationFailure("row_column_set_or_primary_key_invalid", source.Name);
            if (node is null) continue;
            if (node is not JsonValue value || !value.TryGetValue<string>(out var text))
                throw ValidationFailure("text_column_contains_non_string", source.Name);
            if (targetLimit is { } limit)
            {
                // PostgreSQL varchar limits count Unicode scalar values, not UTF-16 code units.
                var length = 0;
                foreach (var rune in text.EnumerateRunes())
                    if (++length > limit)
                        throw ValidationFailure("text_value_exceeds_target_character_limit", source.Name);
            }
        }
        return true;
    }

    private static bool TryTextLimit(string dataType, out int? limit)
    {
        limit = null;
        if (dataType is "text" or "character varying") return true;
        const string prefix = "character varying(";
        if (!dataType.StartsWith(prefix, StringComparison.Ordinal) || !dataType.EndsWith(')')) return false;
        var digits = dataType.AsSpan(prefix.Length, dataType.Length - prefix.Length - 1);
        if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value <= 0)
            return false;
        limit = value;
        return true;
    }

    private static async Task<bool> NumericTypesCompatibleAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, PgTable table, PgColumn source, PgColumn target, CancellationToken ct)
    {
        if (!IsBuiltinNumeric(source.DataType) || !IsBuiltinNumeric(target.DataType)) return false;
        if (source.Generated || source.Identity) return source.DataType == target.DataType;
        var values = new JsonArray();
        foreach (var row in ObjectRows(table.Rows))
        {
            if (!row.TryGetPropertyValue(source.Name, out var node))
                throw ValidationFailure("row_column_set_or_primary_key_invalid", source.Name);
            if (node is null) continue;
            if (node is not JsonValue || node.GetValueKind() != JsonValueKind.Number)
                throw ValidationFailure("numeric_column_contains_non_number", source.Name);
            // Preserve the original JSON number token; never round-trip through double or CLR decimal.
            values.Add(node.DeepClone());
        }
        if (values.Count == 0) return true;
        // The target type is accepted only by the strict builtin-numeric parser below.
        // PostgreSQL performs both arbitrary-precision parsing and the exact target cast.
        var sql = $"SELECT COALESCE(bool_and(raw = CAST(raw AS {target.DataType})), true) " +
            "FROM (SELECT value::text::numeric AS raw FROM jsonb_array_elements(@values) AS items(value)) AS source_values;";
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("values", NpgsqlDbType.Jsonb, values.ToJsonString());
        try
        {
            if (await command.ExecuteScalarAsync(ct) is not true)
                throw ValidationFailure("numeric_value_would_change", source.Name);
        }
        catch (PostgresException exception) when (exception.SqlState == "22003")
        {
            var failure = ValidationFailure("numeric_value_exceeds_target_precision", source.Name);
            failure.Data["TransferSqlState"] = exception.SqlState;
            throw failure;
        }
        return true;
    }

    private static bool IsBuiltinNumeric(string dataType)
    {
        if (dataType == "numeric") return true;
        const string prefix = "numeric(";
        if (!dataType.StartsWith(prefix, StringComparison.Ordinal) || !dataType.EndsWith(')')) return false;
        var parts = dataType.AsSpan(prefix.Length, dataType.Length - prefix.Length - 1);
        var comma = parts.IndexOf(',');
        if (comma <= 0 || parts[(comma + 1)..].Contains(',')) return false;
        return int.TryParse(parts[..comma], NumberStyles.None, CultureInfo.InvariantCulture, out var precision) &&
            precision is >= 1 and <= 1000 &&
            int.TryParse(parts[(comma + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var scale) &&
            scale is >= -1000 and <= 1000;
    }

    private static void ValidateRow(PgTable table, JsonObject row)
    {
        var writable = table.Columns.Where(c => !c.Generated && !c.Identity).ToArray();
        if (row.Count != writable.Length || writable.Any(c => !row.ContainsKey(c.Name)) ||
            table.PrimaryKey.Any(key => row[key] is null))
            throw ValidationFailure("row_column_set_or_primary_key_invalid");
    }

    private static IEnumerable<JsonObject> ObjectRows(JsonArray rows)
    {
        foreach (var row in rows)
            yield return row as JsonObject ?? throw ValidationFailure("row_is_not_object");
    }

    private static IEnumerable<JsonObject> ParentFirst(JsonArray rows)
    {
        var objects = ObjectRows(rows).ToArray();
        var byId = new Dictionary<Guid, JsonObject>();
        foreach (var row in objects)
        {
            if (!Guid.TryParse(row["Id"]?.ToString(), out var id) || id == Guid.Empty || !byId.TryAdd(id, row))
                throw ValidationFailure("organization_identifier_invalid_or_duplicate");
        }
        var ordered = new List<JsonObject>();
        var states = new Dictionary<Guid, int>();
        foreach (var id in byId.Keys) Visit(id);
        return ordered;

        void Visit(Guid id)
        {
            if (states.TryGetValue(id, out var state))
            {
                if (state == 1) throw ValidationFailure("organization_parent_cycle");
                return;
            }
            states[id] = 1;
            var row = byId[id];
            if (row["ParentId"] is not null)
            {
                if (!Guid.TryParse(row["ParentId"]!.ToString(), out var parent) || parent == Guid.Empty)
                    throw ValidationFailure("organization_parent_identifier_invalid");
                if (byId.ContainsKey(parent)) Visit(parent);
            }
            states[id] = 2;
            ordered.Add(row);
        }
    }

    private static string KeyPredicate(PgTable table) => string.Join(" AND ",
        table.PrimaryKey.Select(k => $"t.{Layout.Quote(k)} IS NOT DISTINCT FROM i.{Layout.Quote(k)}"));

    private static NpgsqlCommand RowCommand(string sql, NpgsqlConnection connection,
        NpgsqlTransaction transaction, JsonObject row)
    {
        var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("row", NpgsqlDbType.Jsonb, row.ToJsonString());
        return command;
    }

    private static async Task<bool?> ExistingEqualsAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        PgTable table, JsonObject row, string[] ignored, CancellationToken ct)
    {
        var sql = $"SELECT (to_jsonb(t) - @ignored) = (to_jsonb(i) - @ignored) FROM {Layout.Table(table.Name)} t " +
                  $"CROSS JOIN jsonb_populate_record(NULL::{Layout.Table(table.Name)}, @row) i WHERE {KeyPredicate(table)};";
        await using var command = RowCommand(sql, connection, transaction, row);
        command.Parameters.AddWithValue("ignored", NpgsqlDbType.Array | NpgsqlDbType.Text, ignored);
        var result = await command.ExecuteScalarAsync(ct);
        return result is null || result is DBNull ? null : (bool)result;
    }

    private static async Task<bool> PreserveBaselineAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        PgTable table, JsonObject row, string[] ignored, CancellationToken ct)
    {
        string? condition = null;
        if (table.Name == "AccessRoles")
            condition = "t.\"IsSystem\" AND i.\"IsSystem\" AND t.\"Name\" = i.\"Name\" AND t.\"BaseRole\" = i.\"BaseRole\"";
        else if (table.Name == "LedgerHeads" && Guid.TryParse(row["Id"]?.ToString(), out var id) && SystemLedgerHeads.Contains(id))
            condition = "t.\"IsSystem\" AND i.\"IsSystem\" AND (to_jsonb(t) - @ignored) = (to_jsonb(i) - @ignored)";
        if (condition is null) return false;
        var sql = $"SELECT {condition} FROM {Layout.Table(table.Name)} t " +
                  $"CROSS JOIN jsonb_populate_record(NULL::{Layout.Table(table.Name)}, @row) i WHERE {KeyPredicate(table)};";
        await using var command = RowCommand(sql, connection, transaction, row);
        if (table.Name == "LedgerHeads")
            command.Parameters.AddWithValue("ignored", NpgsqlDbType.Array | NpgsqlDbType.Text,
                ignored.Append("CreatedAt").Distinct(StringComparer.Ordinal).ToArray());
        return await command.ExecuteScalarAsync(ct) is true;
    }

    private static async Task<bool> EmptyChartAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            SELECT NOT EXISTS (SELECT 1 FROM public."OrgPositions")
               AND NOT EXISTS (SELECT 1 FROM public."OrgChartChanges");
            """, connection, transaction);
        return await command.ExecuteScalarAsync(ct) is true;
    }

    private static async Task<bool> ReplaceEmptyChartBaselineAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, PgTable table, JsonObject row, string[] writable, CancellationToken ct)
    {
        if (row["Id"]?.ToString() != "0a6a0000-0000-4000-8000-000000000001" ||
            !await EmptyChartAsync(connection, transaction, ct)) return false;
        var assignments = string.Join(", ", writable.Where(c => !table.PrimaryKey.Contains(c, StringComparer.Ordinal))
            .Select(c => $"{Layout.Quote(c)} = i.{Layout.Quote(c)}"));
        var sql = $"UPDATE {Layout.Table(table.Name)} t SET {assignments} " +
                  $"FROM jsonb_populate_record(NULL::{Layout.Table(table.Name)}, @row) i " +
                  $"WHERE {KeyPredicate(table)} AND t.\"Revision\" = 0;";
        await using var command = RowCommand(sql, connection, transaction, row);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    internal static async Task ValidateClassSequenceAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        long sourceLastValue, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            SELECT s.seqincrement, s.seqmin, s.seqmax, s.seqcycle,
                   q.last_value, COALESCE((SELECT max("ClassLevel")::bigint FROM public."AcademicClasses"), 12)
            FROM pg_sequence s
            JOIN pg_class c ON c.oid = s.seqrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            CROSS JOIN public."AcademicClassLevelSequence" q
            WHERE n.nspname = 'public' AND c.relname = 'AcademicClassLevelSequence';
            """, connection, transaction);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct) || reader.GetInt64(0) != 1 || reader.GetInt64(1) != 13 || reader.GetBoolean(3) ||
            Math.Max(sourceLastValue, Math.Max(reader.GetInt64(4), reader.GetInt64(5))) >= reader.GetInt64(2))
            throw ValidationFailure("target_class_sequence_configuration_or_range_invalid");
    }

    internal static async Task ExecuteAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string sql, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync(ct);
    }
}

public sealed class PgImportSession : IAsyncDisposable
{
    private readonly string service;
    private readonly NpgsqlConnection connection;
    private readonly NpgsqlTransaction transaction;
    private readonly long? sourceClassSequence;
    private bool completed;
    private bool committed;
    private bool disposed;

    internal PgImportSession(string service, NpgsqlConnection connection, NpgsqlTransaction transaction,
        Dictionary<string, ImportCount> counts, long? sourceClassSequence)
    {
        this.service = service;
        this.connection = connection;
        this.transaction = transaction;
        this.sourceClassSequence = sourceClassSequence;
        Counts = counts;
    }

    public Dictionary<string, ImportCount> Counts { get; }

    public async Task CommitAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (committed) return;
        if (completed) throw new InvalidOperationException("The PostgreSQL import transaction was already rolled back.");
        try
        {
            if (sourceClassSequence is { } sourceLast)
            {
                await PgImport.ValidateClassSequenceAsync(connection, transaction, sourceLast, ct);
                await using var command = new NpgsqlCommand("""
                    SELECT GREATEST(@source, q.last_value,
                        COALESCE((SELECT max("ClassLevel")::bigint FROM public."AcademicClasses"), 12)) + 1
                    FROM public."AcademicClassLevelSequence" q;
                    """, connection, transaction);
                command.Parameters.AddWithValue("source", sourceLast);
                var next = (long)(await command.ExecuteScalarAsync(ct)
                    ?? throw new InvalidOperationException("The academic allocation sequence is missing."));
                // Unlike setval, RESTART is transactional and is rolled back with the staged rows.
                await PgImport.ExecuteAsync(connection, transaction,
                    "ALTER SEQUENCE public.\"AcademicClassLevelSequence\" RESTART WITH " +
                    next.ToString(CultureInfo.InvariantCulture) + ";", ct);
            }
            await transaction.CommitAsync(ct);
            committed = true;
            completed = true;
        }
        catch
        {
            throw new InvalidOperationException($"Commit did not finish normally for {service}. Verify the recorded database state before retrying.");
        }
    }

    public async Task RollbackAsync(CancellationToken ct = default)
    {
        if (disposed || completed) return;
        try
        {
            await transaction.RollbackAsync(ct);
            completed = true;
        }
        catch
        {
            throw new InvalidOperationException($"Rollback could not be confirmed for the staged {service} import.");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        try { if (!completed) await RollbackAsync(CancellationToken.None); }
        finally
        {
            disposed = true;
            try { await transaction.DisposeAsync(); }
            finally { await connection.DisposeAsync(); }
        }
    }
}
