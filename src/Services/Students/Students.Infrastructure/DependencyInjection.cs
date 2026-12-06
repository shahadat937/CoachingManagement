using Coaching.BuildingBlocks.Messaging.Auditing;
using Coaching.Students.Application.Features;
using Coaching.BuildingBlocks;
using Coaching.BuildingBlocks.Messaging;
using Coaching.BuildingBlocks.Persistence;
using Coaching.Students.Application;
using Coaching.Students.Infrastructure.Messaging;
using Coaching.Students.Infrastructure.Persistence;
using Coaching.BuildingBlocks.Messaging.Notifications;
using Coaching.Students.Infrastructure.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Coaching.Students.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        services.AddNotificationOutbox<StudentsDbContext, StudentNotificationEventFactory>();
        services.AddAuditOutbox<StudentsDbContext>("students");
        services.AddDbContext<StudentsDbContext>((provider, options) => options.UseNpgsql(config.GetConnectionString("Default"))
            .AddInterceptors(provider.GetRequiredService<NotificationOutboxInterceptor<StudentsDbContext>>(),
                provider.GetRequiredService<AuditOutboxInterceptor<StudentsDbContext>>()));
        services.AddScoped<DbContext>(sp => sp.GetRequiredService<StudentsDbContext>());
        services.AddScoped(typeof(IRepository<>), typeof(EfRepository<>));
        services.AddScoped<IStudentStore, StudentStore>();
        services.AddScoped<IStudentFinanceLookupStore, StudentStore>();
        services.AddScoped<IStudentEventOutbox, StudentEventOutbox>();
        services.AddHostedService<StudentEventOutboxDispatcher>();
        services.AddScoped<IWorkspaceSearchStore, WorkspaceSearchStore>();
        services.AddRabbitMqMessaging(config, queuePrefix: "students");
        return services;
    }
}
