using Coaching.BuildingBlocks.Messaging.Auditing;
using Coaching.BuildingBlocks.Messaging;
using Coaching.BuildingBlocks.Messaging.Notifications;
using Coaching.Exams.Infrastructure.Notifications;
using Coaching.Exams.Application;
using Coaching.Exams.Application.Features;
using Coaching.Exams.Infrastructure.Integration;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Coaching.Exams.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        services.AddNotificationOutbox<ExamsDbContext, ExamNotificationEventFactory>();
        services.AddAuditOutbox<ExamsDbContext>("exams");
        services.AddDbContext<ExamsDbContext>((provider, options) => options.UseNpgsql(config.GetConnectionString("Default"))
            .AddInterceptors(provider.GetRequiredService<NotificationOutboxInterceptor<ExamsDbContext>>(),
                provider.GetRequiredService<AuditOutboxInterceptor<ExamsDbContext>>()));
        services.AddScoped<IExamStore, ExamStore>();
        services.AddScoped<IStudentExamStore, StudentExamStore>();
        services.AddSingleton(TimeProvider.System);
        services.AddHttpContextAccessor();
        services.AddScoped<IExamSetupDirectory, HttpExamSetupDirectory>();
        services.AddHttpClient(HttpExamSetupDirectory.AcademicClient, (provider, client) =>
        {
            var environment = provider.GetRequiredService<IHostEnvironment>();
            client.BaseAddress = ServiceAddress(config, "Academic", environment.IsDevelopment() ? "http://localhost:5002/" : "http://academic-api:8080/");
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        services.AddHttpClient(HttpExamSetupDirectory.StudentsClient, (provider, client) =>
        {
            var environment = provider.GetRequiredService<IHostEnvironment>();
            client.BaseAddress = ServiceAddress(config, "Students", environment.IsDevelopment() ? "http://localhost:5003/" : "http://students-api:8080/");
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        services.AddScoped<IWorkspaceSearchStore, WorkspaceSearchStore>();
        services.AddRabbitMqMessaging(config, queuePrefix: "exams");
        return services;
    }

    private static Uri ServiceAddress(IConfiguration configuration, string service, string fallback)
    {
        var address = configuration[$"ServiceUrls:{service}"] ?? fallback;
        if (!Uri.TryCreate(address.TrimEnd('/') + "/", UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(uri.UserInfo))
            throw new InvalidOperationException($"ServiceUrls:{service} must be an HTTP or HTTPS service address.");
        return uri;
    }
}
