using System.Runtime.CompilerServices;
using System.Text.Json;
using Coaching.BuildingBlocks.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Coaching.BuildingBlocks.Messaging.Auditing;

public sealed class AuditOutboxMessage
{
    public Guid Id { get; set; }
    public string Payload { get; set; } = default!;
    public DateTimeOffset OccurredAt { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? NextAttemptAt { get; set; }
    public string? LastError { get; set; }
}

public sealed class AuditOutboxInterceptor<TContext>(IAuditActorProvider actors, AuditServiceName<TContext> source) : SaveChangesInterceptor
    where TContext : DbContext
{
    private sealed class Pending
    {
        public Dictionary<object, Guid> Ids { get; } = new(ReferenceEqualityComparer.Instance);
        public List<AuditOutboxMessage> Messages { get; } = [];
    }
    private readonly ConditionalWeakTable<DbContext, Pending> pending = new();

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    { if (eventData.Context is TContext db) Stage(db); return result; }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    { if (eventData.Context is TContext db) Stage(db); return ValueTask.FromResult(result); }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    { if (eventData.Context is { } db) pending.Remove(db); return result; }

    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    { if (eventData.Context is { } db) pending.Remove(db); return ValueTask.FromResult(result); }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    { if (eventData.Context is { } db) RemoveStaged(db); }

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    { if (eventData.Context is { } db) RemoveStaged(db); return Task.CompletedTask; }

    public override void SaveChangesCanceled(DbContextEventData eventData)
    { if (eventData.Context is { } db) RemoveStaged(db); }

    public override Task SaveChangesCanceledAsync(DbContextEventData eventData, CancellationToken cancellationToken = default)
    { if (eventData.Context is { } db) RemoveStaged(db); return Task.CompletedTask; }

    private void RemoveStaged(DbContext db)
    {
        if (!pending.TryGetValue(db, out var state)) return;
        foreach (var message in state.Messages)
            if (db.Entry(message).State == EntityState.Added) db.Entry(message).State = EntityState.Detached;
        state.Messages.Clear();
    }

    private void Stage(TContext db)
    {
        RemoveStaged(db);
        db.ChangeTracker.DetectChanges();
        var state = pending.GetOrCreateValue(db);
        var actor = actors.GetActor();
        var now = DateTimeOffset.UtcNow;
        foreach (var entry in db.ChangeTracker.Entries().ToArray())
        {
            if (!state.Ids.TryGetValue(entry.Entity, out var id)) state.Ids[entry.Entity] = id = Guid.NewGuid();
            if (AuditChangeCapture.Capture(entry, source.Value, actor, id, now) is not { } audit) continue;
            var row = new AuditOutboxMessage { Id = audit.EventId, OccurredAt = audit.OccurredAt, Payload = JsonSerializer.Serialize(audit) };
            db.Set<AuditOutboxMessage>().Add(row);
            state.Messages.Add(row);
        }
    }
}

public sealed record AuditServiceName<TContext>(string Value) where TContext : DbContext;

public static class AuditOutboxExtensions
{
    public static IServiceCollection AddAuditOutbox<TContext>(this IServiceCollection services, string service) where TContext : DbContext
    {
        if (service is not ("identity" or "academic" or "students" or "attendance" or "accounts" or "exams"))
            throw new ArgumentException("Choose an authoritative service.", nameof(service));
        services.AddAuditActor();
        services.AddSingleton(new AuditServiceName<TContext>(service));
        services.AddScoped<AuditOutboxInterceptor<TContext>>();
        services.AddHostedService<AuditOutboxDispatcher<TContext>>();
        return services;
    }

    public static void ConfigureAuditOutbox(this ModelBuilder builder) => builder.Entity<AuditOutboxMessage>(entity =>
    {
        entity.ToTable("AuditOutbox"); entity.HasKey(row => row.Id);
        entity.Property(row => row.Payload).IsRequired();
        entity.Property(row => row.LastError).HasMaxLength(256);
        entity.HasIndex(row => new { row.PublishedAt, row.NextAttemptAt });
    });

    public static void EnsureAuditOutboxSchema<TContext>(this IServiceProvider services) where TContext : DbContext
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TContext>();
        db.Database.ExecuteSqlRaw("""
            CREATE TABLE IF NOT EXISTS "AuditOutbox" (
                "Id" uuid NOT NULL PRIMARY KEY, "Payload" text NOT NULL, "OccurredAt" timestamp with time zone NOT NULL,
                "PublishedAt" timestamp with time zone NULL, "Attempts" integer NOT NULL DEFAULT 0,
                "NextAttemptAt" timestamp with time zone NULL, "LastError" character varying(256) NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_AuditOutbox_PublishedAt_NextAttemptAt" ON "AuditOutbox" ("PublishedAt", "NextAttemptAt");
            """);
    }
}

/// <summary>Audit delivery can retry safely: the central store deduplicates the immutable event ID.</summary>
public sealed class AuditOutboxDispatcher<TContext>(IServiceScopeFactory scopes, ILogger<AuditOutboxDispatcher<TContext>> logger)
    : BackgroundService where TContext : DbContext
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<TContext>();
                var bus = scope.ServiceProvider.GetRequiredService<IAuditEventPublisher>();
                var now = DateTimeOffset.UtcNow;
                var rows = await db.Set<AuditOutboxMessage>().Where(row => row.PublishedAt == null && (row.NextAttemptAt == null || row.NextAttemptAt <= now))
                    .OrderBy(row => row.OccurredAt).ThenBy(row => row.Id).Take(50).ToListAsync(stoppingToken);
                foreach (var row in rows)
                {
                    try
                    {
                        var audit = JsonSerializer.Deserialize<AuditRecorded>(row.Payload) ?? throw new JsonException("Missing audit event.");
                        await bus.PublishAsync(audit, stoppingToken);
                        row.PublishedAt = DateTimeOffset.UtcNow; row.NextAttemptAt = null; row.LastError = null;
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { throw; }
                    catch (Exception exception)
                    {
                        row.Attempts = Math.Min(row.Attempts + 1, 1_000_000);
                        row.LastError = exception.GetType().Name;
                        row.NextAttemptAt = DateTimeOffset.UtcNow.AddSeconds(Math.Min(300, Math.Pow(2, Math.Min(row.Attempts, 8))));
                        logger.LogWarning("Audit event {EventId} delivery will be retried", row.Id);
                    }
                    await db.SaveChangesAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception) { logger.LogWarning("Audit outbox polling will be retried ({ErrorType})", exception.GetType().Name); }
            try { await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }
}
