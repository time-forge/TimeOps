using TimeOps.Api;
using TimeOps.Api.Commands;
using TimeOps.Api.Configs;
using TimeOps.Api.Hubs;
using TimeOps.Api.Extensions;
using TimeOps.Api.Workers;
using TimeOps.Application;
using TimeOps.Infra.Extensions;
using TimeOps.Mcp;
using TimeOps.Security.AspNetCore.Rules;

// `TimeOps.Api reset-password ...` / `disable-security-rules` run a host command against the Api's configuration and
// database, then exit: no web server, no hosted services. Their arguments are not configuration, so the builder does not see them.
var command = args.Length > 0 ? HostCommands.Find(args[0]) : null;
var builder = WebApplication.CreateBuilder(command is null ? args : []);
// The configuration holds the master key now: child processes (helm, git) must not inherit it from the environment.
EncryptionConfig.ScrubProcessEnvironment();
// Commands print their own short errors; framework logs (EF stack traces) would only bury them.
if (command is not null) builder.Logging.ClearProviders();
// Remote text in a log value is shown, never run by the terminal reading the log (SEC-53).
else builder.Logging.AddSafeConsoleFormatter();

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
builder.Services.AddHostedService<PipelineRunWorker>();
builder.Services.AddHostedService<OutboxWorker>();
builder.Services.AddHostedService<DockerRouteSyncWorker>();
builder.Services.AddHostedService<DockerCertificateWorker>();
builder.Services.AddHostedService<TerminalIdleWorker>();
builder.Services.AddHostedService<ServerFileIdleWorker>();
builder.Services.AddHostedService<SourceCacheWorker>();
builder.Services.AddTimeOpsDatabase(builder.Configuration);
builder.Services.AddTimeOpsEncryption(builder.Configuration);
builder.Services.AddTimeOpsForwardedHeaders(builder.Configuration);
builder.Services.AddTimeOpsSecurityRules(builder.Configuration);
builder.Services.AddTimeOpsCache(builder.Configuration);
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
builder.Services.AddTimeOpsRequestLimits();
builder.Services.AddEndpoints();
builder.Services.AddOpenApi();
builder.Services.AddApiErrorHandling();
builder.Services.AddWebUi();
builder.Services.AddTimeOpsHealth();

var app = builder.Build();

if (command is not null)
    return await command(app.Services, args[1..], CommandConsole.System(), CancellationToken.None);

// First: everything after it sees the client's address and scheme, not the proxy's.
app.UseForwardedHeaders();
// Before the error handling: every API response, an error envelope too, is never sniffed nor cached (SEC-54).
app.UseApiResponseHeaders();
app.UseApiErrorHandling();
app.UseSameOriginGuard();
// Before anything that costs work: the rules of the installation (who may come in, how often), the sign-in limit among them.
app.UseSecurityRules();
// The React UI (GET outside /api, /hubs, /openapi), before authentication: it shows the sign-in page itself.
app.UseWebUi();
app.UseAuthentication();
app.UseTwoFactorRequirement();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
    app.MapOpenApi(ApiRoutes.OpenApiDocument).AllowAnonymous(); // `pnpm gen:api` runs without a session

// Probes (anonymous; the UI fallback skips their paths).
app.MapTimeOpsHealth();
app.MapEndpoints(app.MapGroup(ApiRoutes.Prefix).RequireWorkspaceAccess());
app.MapHub<RunsHub>(RunsHub.Route);
app.MapHub<BuildsHub>(BuildsHub.Route);
app.MapHub<PipelinesHub>(PipelinesHub.Route);
// A shell must not outlive the sign-in: SignalR closes the connection when the cookie it started with expires.
app.MapHub<TerminalHub>(TerminalHub.Route, options => options.CloseOnAuthenticationExpiration = true);
// MCP for AI agents (Mcp:Enabled, personal access tokens); not mapped when off.
app.MapTimeOpsMcp();

await app.RunAsync();
return ExitCodes.Ok;

/// <summary>Entry point type, public so integration tests can host the Api (WebApplicationFactory&lt;Program&gt;).</summary>
public partial class Program;
