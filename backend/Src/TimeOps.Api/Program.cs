using TimeOps.Api;
using TimeOps.Api.Configs;
using TimeOps.Api.Hubs;
using TimeOps.Api.Extensions;
using TimeOps.Api.Workers;
using TimeOps.Application;
using TimeOps.Infra.Extensions;

var builder = WebApplication.CreateBuilder(args);

// Hosted services start in registration order: migrations must run before Data Protection's hosted service
// reads the key ring from the database, so this stays the first registration.
builder.Services.AddHostedService<DatabaseInitializer>();
builder.Services.AddHostedService<ServerMonitorWorker>();
builder.Services.AddHostedService<RunWorker>();
builder.Services.AddHostedService<AppRunWorker>();
builder.Services.AddHostedService<TerminalIdleWorker>();
builder.Services.AddHostedService<SourceCacheWorker>();
builder.Services.AddTimeOpsDatabase(builder.Configuration);
builder.Services.AddTimeOpsServices();
builder.Services.AddTimeOpsAuth(builder.Services.AddTimeOpsIdentity());
builder.Services.AddTimeOpsApplication();
builder.Services.AddTimeOpsMonitoring(builder.Configuration);
builder.Services.AddTimeOpsProvisioningRuns(builder.Configuration);
builder.Services.AddTimeOpsTerminal(builder.Configuration);
builder.Services.AddTimeOpsSources(builder.Configuration);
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
app.MapHub<RunsHub>(RunsHub.Route);
// A shell must not outlive the sign-in: SignalR closes the connection when the cookie it started with expires.
app.MapHub<TerminalHub>(TerminalHub.Route, options => options.CloseOnAuthenticationExpiration = true);

await app.RunAsync();

/// <summary>Entry point type, public so integration tests can host the Api (WebApplicationFactory&lt;Program&gt;).</summary>
public partial class Program;
