using Coaching.BuildingBlocks.Security;
using Coaching.Identity.Application;
using Coaching.Identity.Infrastructure;
using Coaching.Identity.Infrastructure.Persistence;
using Coaching.BuildingBlocks.Messaging.Notifications;
using Coaching.BuildingBlocks.Messaging.Auditing;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Paste a JWT access token. Swagger adds the Bearer prefix automatically.",
    });
    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer",
                },
            },
            Array.Empty<string>()
        },
    });
});
builder.Services.AddHealthChecks();
builder.Services.AddCoachingJwtAuthenticationAndAuthorization(builder.Configuration, builder.Environment);
builder.Services.AddApplication().AddInfrastructure(builder.Configuration);

var app = builder.Build();
app.UseSwagger();
app.UseSwaggerUI();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapHealthChecks("/health");

// Dev convenience. Replace with EF Core migrations before production.
using (var scope = app.Services.CreateScope())
    scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Database.EnsureCreated();

app.Services.EnsureRefreshTokenSchema();
app.Services.EnsureUserAccessSchema();
app.Services.EnsureAuditOutboxSchema<IdentityDbContext>();
app.Services.EnsureNotificationOutboxSchema<IdentityDbContext>();
app.Services.EnsureRoleAccessSchema();
app.Services.EnsureNotificationSchema();
app.Services.EnsureAuditLogSchema();

await app.Services.SeedBootstrapAdminAsync(builder.Configuration);

app.Run();
