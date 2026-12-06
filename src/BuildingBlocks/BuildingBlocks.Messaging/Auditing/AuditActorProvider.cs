using System.Diagnostics;
using System.Security.Claims;
using Coaching.BuildingBlocks.Auditing;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Coaching.BuildingBlocks.Messaging.Auditing;

public sealed record AuditActor(Guid? Id, string Name, string? Role, string CorrelationId);

public interface IAuditActorProvider
{
    AuditActor GetActor();
}

public sealed class HttpAuditActorProvider(IHttpContextAccessor accessor) : IAuditActorProvider
{
    public AuditActor GetActor()
    {
        var context = accessor.HttpContext;
        var user = context?.User;
        string? Claim(string type) => user?.FindFirst(type)?.Value;
        var authenticated = user?.Identity?.IsAuthenticated == true;
        var id = authenticated && Guid.TryParse(Claim("sub") ?? Claim(ClaimTypes.NameIdentifier), out var parsed)
            ? parsed : (Guid?)null;
        var name = id.HasValue ? Claim("name") ?? Claim(ClaimTypes.Name) ?? id.Value.ToString() : "System";
        var role = id.HasValue ? Claim("role") ?? Claim(ClaimTypes.Role) : null;
        var correlation = Activity.Current?.TraceId.ToString() ?? context?.TraceIdentifier ?? Guid.NewGuid().ToString("N");
        return new(id, AuditValuePolicy.Limit(name, 200)!, AuditValuePolicy.Limit(role, 32), AuditValuePolicy.Limit(correlation, 128)!);
    }
}

public static class AuditActorExtensions
{
    public static IServiceCollection AddAuditActor(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.TryAddScoped<IAuditActorProvider, HttpAuditActorProvider>();
        services.TryAddScoped<IAuditEventPublisher, AuditEventPublisher>();
        return services;
    }
}
