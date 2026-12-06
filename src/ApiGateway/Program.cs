var builder = WebApplication.CreateBuilder(args);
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
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins("http://localhost:4200").AllowAnyHeader().AllowAnyMethod().AllowCredentials()));
var app = builder.Build();
app.UseCors();
app.MapReverseProxy();
app.MapGet("/health", () => Results.Ok());
app.Run();
