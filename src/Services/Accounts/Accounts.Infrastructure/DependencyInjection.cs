using Coaching.BuildingBlocks.Messaging.Auditing;
using Coaching.BuildingBlocks;
using Coaching.Accounts.Application;
using Coaching.Accounts.Application.Features;
using Coaching.Accounts.Infrastructure.Integration;
using Coaching.BuildingBlocks.Messaging;
using Coaching.BuildingBlocks.Messaging.Notifications;
using Coaching.Accounts.Infrastructure.Messaging;
using Coaching.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Coaching.Accounts.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        services.AddNotificationOutbox<AccountsDbContext, AccountsNotificationEventFactory>();
        services.AddAuditOutbox<AccountsDbContext>("accounts");
        services.AddDbContext<AccountsDbContext>((provider, options) => options
            .UseNpgsql(config.GetConnectionString("Default"))
            .AddInterceptors(provider.GetRequiredService<NotificationOutboxInterceptor<AccountsDbContext>>(),
                provider.GetRequiredService<AuditOutboxInterceptor<AccountsDbContext>>()));
        services.AddScoped<DbContext>(sp => sp.GetRequiredService<AccountsDbContext>());
        services.AddScoped(typeof(IRepository<>), typeof(EfRepository<>));
        services.AddScoped<IFinanceStore, FinanceStore>();
        services.AddScoped<IStudentFinanceStore, StudentFinanceStore>();
        services.AddScoped<IStaffStore, StaffStore>();
        services.AddScoped<ITeacherAssignmentStore, TeacherAssignmentStore>();
        services.AddScoped<ITeacherClassStore, TeacherClassStore>();
        services.AddScoped<IOrganizationLedgerStore, OrganizationLedgerStore>();
        services.AddScoped<IOrganogramStore, OrganogramStore>();
        services.AddScoped<IStaffAccountLookupStore, StaffAccountLookupStore>();
        services.AddHttpContextAccessor();
        services.AddScoped<IFinanceStudentDirectory, HttpFinanceStudentDirectory>();
        services.AddScoped<ITeacherAcademicDirectory, HttpTeacherAcademicDirectory>();
        services.AddScoped<ITeacherClassAcademicDirectory, HttpTeacherClassAcademicDirectory>();
        services.AddHttpClient(HttpTeacherAcademicDirectory.ClientName, (provider, client) =>
        {
            var environment = provider.GetRequiredService<IHostEnvironment>();
            var fallback = environment.IsDevelopment() ? "http://localhost:5002/" : "http://academic-api:8080/";
            var address = config["ServiceUrls:Academic"] ?? fallback;
            if (!Uri.TryCreate(address.TrimEnd('/') + "/", UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                || !string.IsNullOrEmpty(uri.UserInfo))
                throw new InvalidOperationException("ServiceUrls:Academic must be an HTTP or HTTPS service address.");
            client.BaseAddress = uri;
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        services.AddHttpClient(HttpFinanceStudentDirectory.ClientName, (provider, client) =>
        {
            var environment = provider.GetRequiredService<IHostEnvironment>();
            var fallback = environment.IsDevelopment() ? "http://localhost:5003/" : "http://students-api:8080/";
            var address = config["ServiceUrls:Students"] ?? fallback;
            if (!Uri.TryCreate(address.TrimEnd('/') + "/", UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                || !string.IsNullOrEmpty(uri.UserInfo))
                throw new InvalidOperationException("ServiceUrls:Students must be an HTTP or HTTPS service address.");
            client.BaseAddress = uri;
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<IWorkspaceSearchStore, WorkspaceSearchStore>();
        services.AddRabbitMqMessaging(config, queuePrefix: "accounts");
        return services;
    }
}
