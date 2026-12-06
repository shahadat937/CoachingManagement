using Coaching.BuildingBlocks.Messaging.Auditing;
using Coaching.Academic.Application.Features;
using Coaching.BuildingBlocks;
using Coaching.BuildingBlocks.Messaging;
using Coaching.BuildingBlocks.Persistence;
using Coaching.Academic.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Coaching.Academic.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        services.AddAuditOutbox<AcademicDbContext>("academic");
        services.AddDbContext<AcademicDbContext>((provider, options) => options.UseNpgsql(config.GetConnectionString("Default"))
            .AddInterceptors(provider.GetRequiredService<AuditOutboxInterceptor<AcademicDbContext>>()));
        services.AddScoped<DbContext>(sp => sp.GetRequiredService<AcademicDbContext>());
        services.AddScoped(typeof(IRepository<>), typeof(EfRepository<>));
        services.AddScoped<IAcademicStore, AcademicStore>();
        services.AddScoped<IWorkspaceSearchStore, WorkspaceSearchStore>();
        services.AddRabbitMqMessaging(config, queuePrefix: "academic");
        return services;
    }
}
