using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;

namespace Coaching.DemoTransfer;

public static class Program
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static string? statusPath;
    private static string? lastPhase;
    private static readonly List<string> committed = [];

    public static async Task<int> Main(string[] args)
    {
        try
        {
            if (args.Length == 0) throw new InvalidOperationException("Specify export or import.");
            var options = Parse(args.Skip(1).ToArray());
            var configRoot = Required(options, "config-root");
            if (args[0] == "export") await ExportAsync(configRoot, Required(options, "output"));
            else if (args[0] == "import")
                await ImportAsync(configRoot, Required(options, "package-root"), Required(options, "backup-root"), options.ContainsKey("apply"));
            else throw new InvalidOperationException("Unknown transfer operation.");
            return 0;
        }
        catch (Exception exception)
        {
            var code = exception is PostgresException pg ? ", SQLSTATE " + pg.SqlState : "";
            Console.Error.WriteLine($"Transfer stopped ({exception.GetType().Name}{code}). Existing backups and the protected status report were retained.");
            var diagnostic = new Dictionary<string, object?>();
            foreach (var key in new[] { "TransferService", "TransferTable", "TransferColumn", "TransferOperation", "TransferReason", "TransferSqlState", "TransferRollbackConfirmed" })
                if (exception.Data.Contains(key)) diagnostic[key] = exception.Data[key];
            if (diagnostic.Count > 0) Console.Error.WriteLine(JsonSerializer.Serialize(diagnostic, Json));
            if (statusPath is not null)
                await SaveStatusAsync("Failed", new { errorType = exception.GetType().Name, sqlState = (exception as PostgresException)?.SqlState,
                    failedDuring = lastPhase, diagnostic, stack = exception.StackTrace, committedDatabases = committed });
            return 1;
        }
    }

    private static Dictionary<string, string> Parse(string[] args)
    {
        var result = new Dictionary<string, string>();
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--")) throw new InvalidOperationException("Invalid option.");
            var name = args[i][2..];
            var value = i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[++i] : "true";
            if (!result.TryAdd(name, value)) throw new InvalidOperationException("Repeated option.");
        }
        return result;
    }

    private static string Required(Dictionary<string, string> options, string name)
        => options.TryGetValue(name, out var value) && value != "true" ? Path.GetFullPath(value)
            : throw new InvalidOperationException("A required path option is missing.");

    private static JsonObject ReadSettings(string root, string service)
    {
        var path = Path.Combine(root, service, "appsettings.json");
        AssertNoLinks(path);
        return JsonNode.Parse(File.ReadAllText(path))?.AsObject()
            ?? throw new InvalidOperationException("A service configuration is missing.");
    }

    private static string PgConnection(string root, string service)
    {
        var raw = ReadSettings(root, service)["ConnectionStrings"]?["Default"]?.GetValue<string>();
        var builder = new NpgsqlConnectionStringBuilder(raw)
        {
            IncludeErrorDetail = false, Timeout = 10, CommandTimeout = 120,
            ApplicationName = "CareAcademyDemoTransfer", Pooling = false
        };
        if (builder.Host is not ("localhost" or "127.0.0.1" or "::1") || builder.Database != service + "_db")
            throw new InvalidOperationException("Transfer connections must use the dedicated local application databases.");
        return builder.ConnectionString;
    }

    private static (string Uri, string Database) MongoConnection(string root)
    {
        var settings = ReadSettings(root, "devices");
        return (settings["ConnectionStrings"]?["Mongo"]?.GetValue<string>()
                    ?? throw new InvalidOperationException("Mongo configuration is missing."),
            settings["Mongo"]?["Database"]?.GetValue<string>() ?? "devices_db");
    }

    private static async Task ExportAsync(string configRoot, string output)
    {
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
            throw new InvalidOperationException("Choose a new empty private output directory.");
        ProtectDirectory(output);
        statusPath = Path.Combine(output, "export-status.json");
        var bundle = new TransferBundle();
        foreach (var service in Layout.Services)
        {
            await SaveStatusAsync("Reading " + service, new { bundle.PackageId });
            var database = await PgExport.ReadAsync(service, PgConnection(configRoot, service));
            bundle.Databases.Add(service, database);
            Console.WriteLine($"Read {service}: {database.Tables.Sum(table => table.Rows.Count)} business rows.");
        }
        var users = bundle.Databases["identity"].Tables.Single(t => t.Name == "AppUsers");
        foreach (var user in users.Rows.OfType<JsonObject>().Where(IsAdministrator).ToArray())
        {
            bundle.AdministratorIds.Add(Guid.Parse(user["Id"]!.GetValue<string>()));
            users.Rows.Remove(user);
        }
        var repaired = NormalizeStudentProjections(bundle);
        var mongo = MongoConnection(configRoot);
        bundle.Mongo = await MongoTransfer.ExportAsync(mongo.Uri, mongo.Database);
        var payload = Path.Combine(output, "business-data.json");
        await File.WriteAllTextAsync(payload, JsonSerializer.Serialize(bundle, Json));
        var manifest = new
        {
            bundle.FormatVersion, bundle.PackageId, bundle.ExportedAt,
            sha256 = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(payload))),
            tables = bundle.Databases.ToDictionary(d => d.Key, d => d.Value.Tables.ToDictionary(t => t.Name, t => t.Rows.Count)),
            mongo = bundle.Mongo.Collections.ToDictionary(c => c.Key, c => c.Value.Count),
            localAdministratorsPreservedOnSource = bundle.AdministratorIds.Count,
            projectedStudentFieldsReconciled = repaired,
            excludesLoginSessionsAndMessageTransport = true
        };
        await File.WriteAllTextAsync(Path.Combine(output, "manifest.json"), JsonSerializer.Serialize(manifest, Json));
        await SaveStatusAsync("Complete", manifest);
        Console.WriteLine(JsonSerializer.Serialize(manifest, Json));
    }

    private static bool IsAdministrator(JsonObject row)
        => string.Equals(row["BaseRole"]?.GetValue<string>(), "Admin", StringComparison.OrdinalIgnoreCase)
            || string.Equals(row["Role"]?.GetValue<string>(), "Admin", StringComparison.OrdinalIgnoreCase);

    private static int NormalizeStudentProjections(TransferBundle bundle)
    {
        var authoritative = bundle.Databases["students"].Tables.Single(t => t.Name == "Students").Rows.OfType<JsonObject>()
            .ToDictionary(r => r["Id"]!.GetValue<string>(), StringComparer.OrdinalIgnoreCase);
        var count = 0;
        foreach (var projection in bundle.Databases["attendance"].Tables.Single(t => t.Name == "Students").Rows.OfType<JsonObject>())
        {
            if (!authoritative.TryGetValue(projection["StudentId"]!.GetValue<string>(), out var student)) continue;
            foreach (var field in new[] { "StudentNo", "FullName", "ClassLevel", "DeviceUserId", "GuardianPhone", "IsActive", "BatchId", "BatchName" })
            {
                if (!projection.ContainsKey(field) || !student.ContainsKey(field) || JsonNode.DeepEquals(projection[field], student[field])) continue;
                projection[field] = student[field]?.DeepClone();
                count++;
            }
        }
        return count;
    }

    private static async Task ImportAsync(string configRoot, string packageRoot, string backupRoot, bool apply)
    {
        ProtectDirectory(packageRoot);
        var payload = Path.Combine(packageRoot, "business-data.json");
        var manifest = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(packageRoot, "manifest.json")))!.AsObject();
        var bytes = await File.ReadAllBytesAsync(payload);
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        if (!string.Equals(hash, manifest["sha256"]?.GetValue<string>(), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Transfer package integrity check failed.");
        var bundle = JsonSerializer.Deserialize<TransferBundle>(bytes, Json)
            ?? throw new InvalidOperationException("The transfer package is missing.");
        if (bundle.FormatVersion != 1 || bundle.PackageId == Guid.Empty || bundle.Databases.Count != Layout.Services.Length)
            throw new InvalidOperationException("Unsupported transfer package.");
        foreach (var service in Layout.Services)
        {
            if (!bundle.Databases.TryGetValue(service, out var snapshot) || snapshot.Service != service)
                throw new InvalidOperationException("Incomplete service data package.");
            Layout.AssertAllowed(snapshot);
        }
        ProtectDirectory(backupRoot);
        statusPath = Path.Combine(backupRoot, "transfer-status.json");
        var targetAdmin = await GetTargetAdministratorAsync(PgConnection(configRoot, "identity"));
        var replacements = bundle.AdministratorIds.ToDictionary(id => id.ToString("D"), _ => targetAdmin.ToString("D"), StringComparer.OrdinalIgnoreCase);
        foreach (var database in bundle.Databases.Values)
            foreach (var table in database.Tables)
                RemapGuidReferences(table.Rows, replacements);
        var mongo = MongoConnection(configRoot);
        await MongoTransfer.CheckAsync(bundle.Mongo, mongo.Uri, mongo.Database);
        await SaveStatusAsync("Preflight complete", new { bundle.PackageId, apply });
        if (apply)
        {
            var backupSet = Path.Combine(backupRoot, "before-" + DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6]);
            ProtectDirectory(backupSet);
            foreach (var service in Layout.Services)
            {
                await SaveStatusAsync("Backing up " + service, new { bundle.PackageId, backupSet });
                await BackupPostgresAsync(PgConnection(configRoot, service), Path.Combine(backupSet, service + ".dump"));
            }
            await MongoTransfer.BackupAsync(mongo.Uri, mongo.Database, Path.Combine(backupSet, "mongo-before.json"));
            Console.WriteLine("All six PostgreSQL databases and MongoDB were backed up in the protected transfer directory.");
        }
        var sessions = new List<(string Service, PgImportSession Session)>();
        try
        {
            foreach (var service in Layout.Services)
            {
                await SaveStatusAsync("Staging " + service, new { bundle.PackageId, committedDatabases = committed });
                var session = await PgImport.StageAsync(bundle.Databases[service], PgConnection(configRoot, service));
                sessions.Add((service, session));
                Console.WriteLine($"Validated {service}: {session.Counts.Values.Sum(c => c.Added)} additions, {session.Counts.Values.Sum(c => c.Skipped)} existing rows, {session.Counts.Values.Sum(c => c.Updated)} baseline updates.");
            }
            if (!apply)
            {
                foreach (var item in sessions) await item.Session.RollbackAsync();
                await SaveStatusAsync("Validated without retaining business changes", new { bundle.PackageId });
                Console.WriteLine("All PostgreSQL business rows validated in rolled-back transactions; MongoDB conflicts checked.");
                return;
            }
            await SaveStatusAsync("Applying MongoDB", new { bundle.PackageId, committedDatabases = committed });
            var mongoCounts = await MongoTransfer.ApplyAsync(bundle.Mongo, mongo.Uri, mongo.Database);
            foreach (var item in sessions)
            {
                await SaveStatusAsync("Committing " + item.Service, new { bundle.PackageId, committedDatabases = committed });
                await item.Session.CommitAsync();
                committed.Add(item.Service);
                await SaveStatusAsync("Committed " + item.Service, new { bundle.PackageId, committedDatabases = committed });
            }
            var summary = new
            {
                bundle.PackageId, completedAt = DateTimeOffset.UtcNow, serverAdministratorPreserved = true,
                postgres = sessions.ToDictionary(i => i.Service, i => i.Session.Counts), mongo = mongoCounts,
                committedDatabases = committed
            };
            await SaveStatusAsync("Complete", summary);
            Console.WriteLine(JsonSerializer.Serialize(summary, Json));
        }
        finally
        {
            foreach (var item in sessions) await item.Session.DisposeAsync();
        }
    }

    private static async Task<Guid> GetTargetAdministratorAsync(string connection)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT \"Id\" FROM public.\"AppUsers\" WHERE \"IsActive\" AND (\"Role\"='Admin' OR \"BaseRole\"='Admin') LIMIT 2", db);
        await using var reader = await command.ExecuteReaderAsync();
        var ids = new List<Guid>();
        while (await reader.ReadAsync()) ids.Add(reader.GetGuid(0));
        return ids.Count == 1 ? ids[0] : throw new InvalidOperationException("Finish the server's administrator setup before importing data; exactly one active server administrator is required.");
    }

    private static void RemapGuidReferences(JsonNode? node, Dictionary<string, string> replacements)
    {
        if (node is JsonObject obj)
            foreach (var key in obj.Select(p => p.Key).ToArray())
            {
                if (obj[key] is JsonValue value && value.TryGetValue<string>(out var text) && replacements.TryGetValue(text, out var replacement)) obj[key] = replacement;
                else RemapGuidReferences(obj[key], replacements);
            }
        else if (node is JsonArray array)
            for (var i = 0; i < array.Count; i++)
            {
                if (array[i] is JsonValue value && value.TryGetValue<string>(out var text) && replacements.TryGetValue(text, out var replacement)) array[i] = replacement;
                else RemapGuidReferences(array[i], replacements);
            }
    }

    private static async Task BackupPostgresAsync(string connection, string output)
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PostgreSQL");
        var binary = Directory.GetDirectories(root).OrderByDescending(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .Select(p => Path.Combine(p, "bin", "pg_dump.exe")).FirstOrDefault(File.Exists)
            ?? throw new InvalidOperationException("PostgreSQL backup tools are missing.");
        var settings = new NpgsqlConnectionStringBuilder(connection);
        var start = new ProcessStartInfo(binary) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var argument in new[] { "--format=custom", "--no-owner", "--no-acl", "--host=" + settings.Host, "--port=" + settings.Port,
            "--username=" + settings.Username, "--dbname=" + settings.Database, "--file=" + output }) start.ArgumentList.Add(argument);
        start.Environment["PGPASSWORD"] = settings.Password;
        start.Environment["PGCONNECT_TIMEOUT"] = "10";
        start.Environment["PGOPTIONS"] = "-c default_transaction_read_only=on";
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start database backup.");
        var error = process.StandardError.ReadToEndAsync();
        var standard = process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        await Task.WhenAll(error, standard);
        if (process.ExitCode != 0 || !File.Exists(output) || new FileInfo(output).Length == 0)
            throw new InvalidOperationException("A PostgreSQL backup did not complete; import was not started.");
    }

    private static async Task SaveStatusAsync(string phase, object details)
    {
        if (statusPath is null) return;
        await File.WriteAllTextAsync(statusPath, JsonSerializer.Serialize(new { phase, at = DateTimeOffset.UtcNow, details }, Json));
        lastPhase = phase;
    }

    public static void AssertNoLinks(string path)
    {
        var full = Path.GetFullPath(path);
        for (var item = new DirectoryInfo(full); item is not null; item = item.Parent)
            if ((Directory.Exists(item.FullName) || File.Exists(item.FullName)) && (File.GetAttributes(item.FullName) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Transfer paths cannot contain reparse points.");
    }

    public static void ProtectDirectory(string path)
    {
        AssertNoLinks(path);
        var full = Path.GetFullPath(path);
        if (full.TrimEnd(Path.DirectorySeparatorChar) == Path.GetPathRoot(full)?.TrimEnd(Path.DirectorySeparatorChar))
            throw new InvalidOperationException("Choose a dedicated private directory.");
        Directory.CreateDirectory(full);
        var acl = new DirectorySecurity();
        acl.SetAccessRuleProtection(true, false);
        foreach (var sid in new[] { "S-1-5-18", "S-1-5-32-544", WindowsIdentity.GetCurrent().User!.Value }.Distinct())
            acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid), FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(full).SetAccessControl(acl);
    }
}
