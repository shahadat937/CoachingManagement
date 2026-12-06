using Coaching.Identity.Application.Features;
using Coaching.BuildingBlocks;
using Coaching.BuildingBlocks.Messaging;
using Coaching.BuildingBlocks.Persistence;
using Coaching.Identity.Application;
using Coaching.Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Coaching.BuildingBlocks.Security;
using Coaching.BuildingBlocks.Messaging.Notifications;
using Coaching.Identity.Infrastructure.Messaging;
using Coaching.BuildingBlocks.Messaging.Auditing;

namespace Coaching.Identity.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        services.AddAuditOutbox<IdentityDbContext>("identity");
        services.AddNotificationOutbox<IdentityDbContext, IdentityNotificationEventFactory>();
        services.AddDbContext<IdentityDbContext>((provider, options) => options.UseNpgsql(config.GetConnectionString("Default"))
            .AddInterceptors(provider.GetRequiredService<AuditOutboxInterceptor<IdentityDbContext>>(),
                provider.GetRequiredService<NotificationOutboxInterceptor<IdentityDbContext>>()));
        var refreshTokenOptions = new RefreshTokenOptions();
        config.GetSection(RefreshTokenOptions.SectionName).Bind(refreshTokenOptions);
        refreshTokenOptions.Validate();
        services.Configure<RefreshTokenOptions>(config.GetSection(RefreshTokenOptions.SectionName));
        services.AddScoped<DbContext>(sp => sp.GetRequiredService<IdentityDbContext>());
        services.AddScoped(typeof(IRepository<>), typeof(EfRepository<>));
        services.AddScoped<IAppUserStore, AppUserStore>();
        services.AddScoped<IUserAccessStore, UserAccessStore>();
        services.AddScoped<IRoleAccessStore, RoleAccessStore>();
        services.AddScoped<INotificationStore, NotificationStore>();
        services.AddScoped<IAuditLogStore, AuditLogStore>();
        services.AddScoped<IAccessTokenSessionValidator, LocalAccessTokenSessionValidator>();
        services.AddScoped<IAccountProfileDirectory, HttpAccountProfileDirectory>();
        services.AddHttpContextAccessor();
        services.AddHttpClient(HttpAccountProfileDirectory.StudentsClient, (provider, client) => ConfigureProfileClient(provider, client, config, "Students", 5003, "students-api"));
        services.AddHttpClient(HttpAccountProfileDirectory.AccountsClient, (provider, client) => ConfigureProfileClient(provider, client, config, "Accounts", 5006, "accounts-api"));
        services.AddScoped<IRefreshTokenStore, RefreshTokenStore>();
        services.AddScoped<ITokenIssuer, JwtTokenIssuer>();
        services.AddSingleton<IRefreshTokenFactory, RefreshTokenFactory>();
        services.AddScoped<IWorkspaceSearchStore, WorkspaceSearchStore>();
        services.AddRabbitMqMessaging(config, bus =>
        {
            bus.AddConsumer<NotificationRaisedConsumer>();
            bus.AddConsumer<AuditRecordedConsumer>();
        }, queuePrefix: "identity");
        return services;
    }

    private static void ConfigureProfileClient(IServiceProvider provider, HttpClient client, IConfiguration config,
        string service, int port, string host)
    {
        var environment = provider.GetRequiredService<IHostEnvironment>();
        var fallback = environment.IsDevelopment() ? $"http://localhost:{port}/" : $"http://{host}:8080/";
        var address = config[$"ServiceUrls:{service}"] ?? fallback;
        if (!Uri.TryCreate(address.TrimEnd('/') + "/", UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(uri.UserInfo))
            throw new InvalidOperationException($"ServiceUrls:{service} must be an HTTP or HTTPS service address.");
        client.BaseAddress = uri; client.Timeout = TimeSpan.FromSeconds(12);
    }
}
