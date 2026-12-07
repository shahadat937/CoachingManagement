using System.Data;
using System.Globalization;
using System.Text.Json.Nodes;
using Npgsql;
using NpgsqlTypes;

namespace Coaching.DemoTransfer;

public static class PgExport
{
    public static async Task<PgDatabase> ReadAsync(
        string service,
        string connectionString,
        CancellationToken ct = default)
    {
        if (!Layout.Tables.TryGetValue(service, out var tables))
            throw new ArgumentException("Unknown PostgreSQL service for transfer.", nameof(service));
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new ArgumentException("A PostgreSQL connection is required.", nameof(connectionString));

        var context = "connection";
        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(ct);
            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
            await using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", connection, transaction))
                await readOnly.ExecuteNonQueryAsync(ct);

            var database = new PgDatabase { Service = service };
            foreach (var name in tables)
            {
                context = "metadata for " + name;
                var table = new PgTable { Name = name };
                await ReadColumnsAsync(connection, transaction, table, ct);
                await ReadPrimaryKeyAsync(connection, transaction, table, ct);
                if (table.Columns.Count == 0 || table.PrimaryKey.Count == 0)
                    throw new InvalidOperationException("A required business table or primary key is unavailable.");

                context = "rows for " + name;
                await ReadRowsAsync(connection, transaction, table, ct);
                database.Tables.Add(table);
            }

            if (service == "academic")
            {
                context = "academic class sequence";
                await using var sequence = new NpgsqlCommand(
                    "SELECT last_value::bigint FROM public.\"AcademicClassLevelSequence\"", connection, transaction);
                var lastValue = Convert.ToInt64(await sequence.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
                await using var maximum = new NpgsqlCommand(
                    "SELECT COALESCE(MAX(\"ClassLevel\"), 12)::bigint FROM public.\"AcademicClasses\"", connection, transaction);
                var highestClass = Convert.ToInt64(await maximum.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
                // Sequence reads are not MVCC snapshots. Taking the forward maximum
                // also covers a value allocated concurrently with this read-only export.
                database.Sequences["AcademicClassLevelSequence"] = Math.Max(12, Math.Max(lastValue, highestClass));
            }

            Layout.AssertAllowed(database);
            await transaction.CommitAsync(ct);
            return database;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Provider, JSON, or connection-parser errors may contain input values.
            // Keep their details out of console logs and exported diagnostic messages.
            throw new InvalidOperationException(
                $"Read-only PostgreSQL export failed for {service} ({context}). Check the service schema and database access; connection settings and row values were not displayed.");
        }
    }

    private static async Task ReadColumnsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        PgTable table,
        CancellationToken ct)
    {
        const string sql = """
            SELECT a.attname,
                   pg_catalog.format_type(a.atttypid, a.atttypmod),
                   NOT a.attnotnull,
                   a.attgenerated <> '',
                   a.attidentity <> ''
            FROM pg_catalog.pg_attribute AS a
            JOIN pg_catalog.pg_class AS c ON c.oid = a.attrelid
            JOIN pg_catalog.pg_namespace AS n ON n.oid = c.relnamespace
            WHERE n.nspname = 'public' AND c.relname = @table
              AND c.relkind IN ('r', 'p') AND a.attnum > 0 AND NOT a.attisdropped
            ORDER BY a.attnum
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("table", NpgsqlDbType.Text, table.Name);
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            table.Columns.Add(new PgColumn(reader.GetString(0), reader.GetString(1),
                reader.GetBoolean(2), reader.GetBoolean(3), reader.GetBoolean(4)));
    }

    private static async Task ReadPrimaryKeyAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        PgTable table,
        CancellationToken ct)
    {
        const string sql = """
            SELECT a.attname
            FROM pg_catalog.pg_constraint AS constraint_definition
            JOIN pg_catalog.pg_class AS c ON c.oid = constraint_definition.conrelid
            JOIN pg_catalog.pg_namespace AS n ON n.oid = c.relnamespace
            CROSS JOIN LATERAL unnest(constraint_definition.conkey)
                WITH ORDINALITY AS key_column(attnum, key_order)
            JOIN pg_catalog.pg_attribute AS a
                ON a.attrelid = c.oid AND a.attnum = key_column.attnum
            WHERE n.nspname = 'public' AND c.relname = @table
              AND constraint_definition.contype = 'p'
            ORDER BY key_column.key_order
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("table", NpgsqlDbType.Text, table.Name);
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            table.PrimaryKey.Add(reader.GetString(0));
    }

    private static async Task ReadRowsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        PgTable table,
        CancellationToken ct)
    {
        var omitted = table.Columns.Where(column => column.Generated || column.Identity)
            .Select(column => column.Name).ToArray();
        var order = string.Join(", ", table.PrimaryKey.Select(column => "source_row." + Layout.Quote(column)));
        var sql = $"SELECT to_jsonb(source_row) - @omitted::text[] FROM {Layout.Table(table.Name)} AS source_row ORDER BY {order}";
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("omitted", NpgsqlDbType.Array | NpgsqlDbType.Text, omitted);
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            // Native PostgreSQL JSON retains bytea hex strings, exact numeric tokens,
            // UUIDs, and PostgreSQL date/time representations without CLR coercion.
            var row = JsonNode.Parse(reader.GetString(0)) as JsonObject
                ?? throw new InvalidOperationException("A business row could not be serialized.");
            table.Rows.Add(row);
        }
    }
}
