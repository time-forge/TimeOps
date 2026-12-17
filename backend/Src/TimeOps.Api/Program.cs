using TimeOps.Api;
using TimeOps.Api.Commands;
using TimeOps.Api.Configs;
using TimeOps.Api.Hubs;
using TimeOps.Api.Extensions;
using TimeOps.Api.Workers;
using TimeOps.Application;
using TimeOps.Infra.Extensions;
using TimeOps.Mcp;

// `TimeOps.Api reset-password ...` runs a host command against the Api's configuration and database, then exits: no
// web server, no hosted services. Its arguments are not configuration, so the builder does not see them.
var commandArgs = args.Length > 0 && args[0] == ResetPasswordCommand.Name ? args[1..] : null;
var builder = WebApplication.CreateBuilder(commandArgs is null ? args : []);
// The configuration holds the master key now: child processes (helm, git) must not inherit it from the environment.
EncryptionConfig.ScrubProcessEnvironment();
// Commands print their own short errors; framework logs (EF stack traces) would only bury them.
if (commandArgs is not null) builder.Logging.ClearProviders();

// Hosted services start in registration order: migrations must run before Data Protection's hosted service
// reads the key ring from the database, so this stays the first registration.
builder.Services.AddHostedService<DatabaseInitializer>();
builder.Services.AddHostedService<ServerMonitorWorker>();
builder.Services.AddHostedService<ClusterAppHealthWorker>();
builder.Services.AddHostedService<DockerAppHealthWorker>();
builder.Services.AddHostedService<RunWorker>();
builder.Services.AddHostedService<AppRunWorker>();
builder.Services.AddHostedService<DockerAppRunWorker>();
builder.Services.AddHostedService<BuildRunWorker>();
builder.Services.AddHostedService<OutboxWorker>();
builder.Services.AddHostedService<DockerRouteSyncWorker>();
builder.Services.AddHostedService<DockerCertificateWorker>();
builder.Services.AddHostedService<TerminalIdleWorker>();
builder.Services.AddHostedService<ServerFileIdleWorker>();
builder.Services.AddHostedService<SourceCacheWorker>();
builder.Services.AddTimeOpsDatabase(builder.Configuration);
builder.Services.AddTimeOpsEncryption(builder.Configuration);
builder.Services.AddTimeOpsForwardedHeaders(builder.Configuration);
builder.Services.AddTimeOpsRateLimits(builder.Configuration);
builder.Services.AddTimeOpsServices();
builder.Services.AddTimeOpsAuth(builder.Services.AddTimeOpsIdentity());
builder.Services.AddTimeOpsApplication();
builder.Services.AddTimeOpsMonitoring(builder.Configuration);
builder.Services.AddTimeOpsHealthCheck(builder.Configuration);
builder.Services.AddTimeOpsProvisioningRuns(builder.Configuration);
builder.Services.AddTimeOpsTerminal(builder.Configuration);
builder.Services.AddTimeOpsServerFiles(builder.Configuration);
builder.Services.AddTimeOpsSources(builder.Configuration);
builder.Services.AddTimeOpsBuilds(builder.Configuration);
builder.Services.AddTimeOpsMcp(builder.Configuration);
builder.Services.AddTimeOpsJson();
builder.Services.AddEndpoints();
builder.Services.AddOpenApi();
builder.Services.AddApiErrorHandling();
builder.Services.AddWebUi();
builder.Services.AddTimeOpsHealth();

var app = builder.Build();

if (commandArgs is not null)
    return await ResetPasswordCommand.RunAsync(app.Services, commandArgs, CommandConsole.System(), CancellationToken.None);

// First: everything after it sees the client's address and scheme, not the proxy's.
app.UseForwardedHeaders();
app.UseApiErrorHandling();
app.UseSameOriginGuard();
app.UseRateLimiter();
// The React UI (GET outside /api, /hubs, /openapi), before authentication: it shows the sign-in page itself.
app.UseWebUi();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
    app.MapOpenApi(ApiRoutes.OpenApiDocument).AllowAnonymous(); // `pnpm gen:api` runs without a session

// Probes (anonymous; the UI fallback skips their paths).
app.MapTimeOpsHealth();
app.MapEndpoints(app.MapGroup(ApiRoutes.Prefix).RequireWorkspaceAccess());
app.MapHub<RunsHub>(RunsHub.Route);
app.MapHub<BuildsHub>(BuildsHub.Route);
// A shell must not outlive the sign-in: SignalR closes the connection when the cookie it started with expires.
app.MapHub<TerminalHub>(TerminalHub.Route, options => options.CloseOnAuthenticationExpiration = true);
// MCP for AI agents (Mcp:Enabled, personal access tokens); not mapped when off.
app.MapTimeOpsMcp();

await app.RunAsync();
return ExitCodes.Ok;

/// <summary>Entry point type, public so integration tests can host the Api (WebApplicationFactory&lt;Program&gt;).</summary>
public partial class Program;
