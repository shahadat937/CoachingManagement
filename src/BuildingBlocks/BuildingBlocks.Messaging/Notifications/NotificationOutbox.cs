using System.Text.Json;
using Coaching.BuildingBlocks.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Coaching.BuildingBlocks.Messaging.Notifications;

public interface INotificationEventFactory<TContext> where TContext : DbContext
{
    Task<IReadOnlyList<NotificationRaised>> CreateAsync(TContext db, CancellationToken ct);
}

public sealed class NotificationOutboxMessage
{
    public Guid Id { get; set; }
    public string Payload { get; set; } = default!;
    public DateTimeOffset OccurredAt { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? NextAttemptAt { get; set; }
    public string? LastError { get; set; }
}

/// <summary>Stages alerts before the domain save so the record and event commit or roll back together.</summary>
public sealed class NotificationOutboxInterceptor<TContext>(INotificationEventFactory<TContext> factory) : SaveChangesInterceptor
    where TContext : DbContext
{
    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is TContext context) await StageAsync(context, cancellationToken);
        return result;
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (eventData.Context is TContext context) StageAsync(context, CancellationToken.None).GetAwaiter().GetResult();
        return result;
    }

    private async Task StageAsync(TContext context, CancellationToken ct)
    {
        context.ChangeTracker.DetectChanges();
        var events = await factory.CreateAsync(context, ct);
        var tracked = context.ChangeTracker.Entries<NotificationOutboxMessage>().Select(entry => entry.Entity.Id).ToHashSet();
        foreach (var message in events)
        {
            if (message.EventId == Guid.Empty || !tracked.Add(message.EventId)) continue;
            await context.Set<NotificationOutboxMessage>().AddAsync(new NotificationOutboxMessage
            {
                Id = message.EventId,
                OccurredAt = message.OccurredAt,
                Payload = JsonSerializer.Serialize(message),
            }, ct);
        }
    }
}

public static class NotificationOutboxExtensions
{
    public static IServiceCollection AddNotificationOutbox<TContext, TFactory>(this IServiceCollection services)
        where TContext : DbContext where TFactory : class, INotificationEventFactory<TContext>
    {
        services.AddScoped<INotificationEventFactory<TContext>, TFactory>();
        services.AddScoped<NotificationOutboxInterceptor<TContext>>();
        services.AddHostedService<NotificationOutboxDispatcher<TContext>>();
        return services;
    }

    public static void ConfigureNotificationOutbox(this ModelBuilder builder) => builder.Entity<NotificationOutboxMessage>(entity =>
    {
        entity.ToTable("NotificationOutbox");
        entity.HasKey(message => message.Id);
        entity.Property(message => message.Payload).IsRequired();
        entity.Property(message => message.LastError).HasMaxLength(1000);
        entity.HasIndex(message => new { message.PublishedAt, message.NextAttemptAt });
    });

    public static void EnsureNotificationOutboxSchema<TContext>(this IServiceProvider services) where TContext : DbContext
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TContext>();
        db.Database.ExecuteSqlRaw("""
            CREATE TABLE IF NOT EXISTS "NotificationOutbox" (
                "Id" uuid NOT NULL PRIMARY KEY, "Payload" text NOT NULL, "OccurredAt" timestamp with time zone NOT NULL,
                "PublishedAt" timestamp with time zone NULL, "Attempts" integer NOT NULL DEFAULT 0,
                "NextAttemptAt" timestamp with time zone NULL, "LastError" character varying(1000) NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_NotificationOutbox_PublishedAt_NextAttemptAt"
                ON "NotificationOutbox" ("PublishedAt", "NextAttemptAt");
            """);
    }
}

/// <summary>At-least-once broker delivery. Stable event IDs let the inbox deduplicate retries.</summary>
public sealed class NotificationOutboxDispatcher<TContext>(IServiceScopeFactory scopes,
    ILogger<NotificationOutboxDispatcher<TContext>> logger) : BackgroundService where TContext : DbContext
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<TContext>();
                var bus = scope.ServiceProvider.GetRequiredService<IEventBus>();
                var now = DateTimeOffset.UtcNow;
                var pending = await db.Set<NotificationOutboxMessage>()
                    .Where(message => message.PublishedAt == null && (message.NextAttemptAt == null || message.NextAttemptAt <= now))
                    .OrderBy(message => message.OccurredAt).ThenBy(message => message.Id).Take(50).ToListAsync(stoppingToken);
                foreach (var message in pending)
                {
                    try
                    {
                        var payload = JsonSerializer.Deserialize<NotificationRaised>(message.Payload)
                            ?? throw new JsonException("The notification event is missing.");
                        await bus.PublishAsync(payload, stoppingToken);
                        message.PublishedAt = DateTimeOffset.UtcNow;
                        message.LastError = null; message.NextAttemptAt = null;
                        await db.SaveChangesAsync(stoppingToken);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { throw; }
                    catch (Exception exception)
                    {
                        message.Attempts = Math.Min(message.Attempts + 1, 1_000_000);
                        message.LastError = exception.GetType().Name;
                        message.NextAttemptAt = DateTimeOffset.UtcNow.AddSeconds(Math.Min(300, Math.Pow(2, Math.Min(message.Attempts, 8))));
                        await db.SaveChangesAsync(stoppingToken);
                        logger.LogWarning("Notification event {EventId} was not published; it will be retried", message.Id);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception) { logger.LogWarning(exception, "Notification outbox polling will be retried"); }
            try { await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }
}
