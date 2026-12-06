using Coaching.ApiGateway.Search;
using Coaching.BuildingBlocks.Security;

var builder = WebApplication.CreateBuilder(args);
if (builder.Configuration["ReverseProxy:Routes:audit-log:ClusterId"] is null)
    builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["ReverseProxy:Routes:audit-log:ClusterId"] = "identity",
        ["ReverseProxy:Routes:audit-log:Match:Path"] = "/api/audit-logs/{**rest}",
    });
if (builder.Configuration["ReverseProxy:Routes:notifications:ClusterId"] is null)
    builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["ReverseProxy:Routes:notifications:ClusterId"] = "identity",
        ["ReverseProxy:Routes:notifications:Match:Path"] = "/api/notifications/{**rest}",
    });
if (builder.Configuration["ReverseProxy:Routes:access-control:ClusterId"] is null)
    builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["ReverseProxy:Routes:access-control:ClusterId"] = "identity",
        ["ReverseProxy:Routes:access-control:Match:Path"] = "/api/access/{**rest}",
    });
// Payroll belongs to Accounts; reuse its configured local or Docker destination.
if (builder.Configuration["ReverseProxy:Routes:staff:ClusterId"] is null)
    builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["ReverseProxy:Routes:staff:ClusterId"] = "accounts",
        ["ReverseProxy:Routes:staff:Match:Path"] = "/api/staff/{**rest}",
    });
if (builder.Configuration["ReverseProxy:Routes:ledger:ClusterId"] is null)
    builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["ReverseProxy:Routes:ledger:ClusterId"] = "accounts",
        ["ReverseProxy:Routes:ledger:Match:Path"] = "/api/ledger/{**rest}",
    });
builder.Services.AddReverseProxy().LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));
builder.Services.AddCoachingJwtAuthenticationAndAuthorization(builder.Configuration, builder.Environment);
builder.Services.AddHttpClient(GlobalSearchAggregator.ClientName, client => client.Timeout = TimeSpan.FromSeconds(5));
builder.Services.AddScoped<GlobalSearchAggregator>();
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins("http://localhost:4200").AllowAnyHeader().AllowAnyMethod().AllowCredentials()));
var app = builder.Build();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.MapGet("/api/search", async (string? q, int? limit, HttpContext context, GlobalSearchAggregator search) =>
{
    var query = q?.Trim() ?? string.Empty;
    var maximum = limit ?? 5;
    if (query.Length is < 2 or > 100)
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["q"] = ["Enter 2 to 100 characters to search."] });
    if (maximum is < 1 or > 5)
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["limit"] = ["Use a result limit between 1 and 5 per module."] });
    context.Response.Headers.CacheControl = "private, no-store";
    context.Response.Headers.XContentTypeOptions = "nosniff";
    var authorization = context.Request.Headers.Authorization.ToString();
    return Results.Ok(await search.SearchAsync(context.User, authorization, query, maximum, context.RequestAborted));
}).RequireAuthorization();
app.MapReverseProxy();
app.MapGet("/health", () => Results.Ok());
app.Run();
