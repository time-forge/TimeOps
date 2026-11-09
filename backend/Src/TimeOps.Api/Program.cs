using TimeOps.Api;
using TimeOps.Api.Configs;
using TimeOps.Api.Extensions;
using TimeOps.Api.Workers;
using TimeOps.Application;
using TimeOps.Infra.Extensions;

var builder = WebApplication.CreateBuilder(args);

// Hosted services start in registration order: migrations must run before Data Protection's hosted service
// reads the key ring from the database, so this stays the first registration.
builder.Services.AddHostedService<DatabaseInitializer>();
builder.Services.AddHostedService<ServerMonitorWorker>();
builder.Services.AddTimeOpsDatabase(builder.Configuration);
builder.Services.AddTimeOpsServices();
builder.Services.AddTimeOpsAuth(builder.Services.AddTimeOpsIdentity());
builder.Services.AddTimeOpsApplication();
builder.Services.AddTimeOpsMonitoring(builder.Configuration);
builder.Services.AddTimeOpsJson();
builder.Services.AddEndpoints();
builder.Services.AddOpenApi();
builder.Services.AddApiErrorHandling();

var app = builder.Build();

app.UseApiErrorHandling();
app.UseSameOriginGuard();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
    app.MapOpenApi(ApiRoutes.OpenApiDocument).AllowAnonymous(); // `pnpm gen:api` runs without a session

app.MapEndpoints(app.MapGroup(ApiRoutes.Prefix));

await app.RunAsync();

/// <summary>Entry point type, public so integration tests can host the Api (WebApplicationFactory&lt;Program&gt;).</summary>
public partial class Program;
