using Coaching.BuildingBlocks.Messaging.Auditing;
using Coaching.Attendance.Application;
using Coaching.Attendance.Infrastructure.Messaging;
using Coaching.BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Coaching.Attendance.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        services.AddAuditOutbox<AttendanceDbContext>("attendance");
        services.AddDbContext<AttendanceDbContext>((provider, options) => options.UseNpgsql(config.GetConnectionString("Default"))
            .AddInterceptors(provider.GetRequiredService<AuditOutboxInterceptor<AttendanceDbContext>>()));
        services.AddScoped<IAttendanceStore, AttendanceStore>();
        services.AddRabbitMqMessaging(config, x =>
        {
            x.AddConsumer<DevicePunchReceivedConsumer>();
            x.AddConsumer<StudentEnrolledConsumer>();
        }, queuePrefix: "attendance");
        return services;
    }
}
