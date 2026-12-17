using TimeOps.Contracts.Servers;

namespace TimeOps.Application.Features.Settings;

/// <summary>
/// The one place runtime settings are read (`.claude/rules/backend.md` "Settings"): one method per area. Today from
/// appsettings sections, else defaults; later from the database first, without changing callers.
/// </summary>
public interface ISettingsService
{
    UiSettingsResponse GetUiSettings();

    /// <summary>Background health checks of applications (spec 2026-12-05-app-health-monitoring-design).</summary>
    HealthCheckSettings GetHealthCheck();

    /// <summary>Background health checks of Docker applications (phase 2 of the same spec).</summary>
    HealthCheckSettings GetDockerHealthCheck();

    /// <summary>DNS checks of domains and the proxy route sync (spec 2026-12-05-docker-domains-design).</summary>
    DomainSettings GetDomains();

    CertificateSettings GetCertificates();

    /// <summary>The outbox worker (docs/outbox.md).</summary>
    OutboxSettings GetOutbox();

    /// <summary>Builds: how many images TimeOps built each image name keeps on a host (section <c>Builds</c>).</summary>
    Builds.BuildSettings GetBuilds();

    /// <summary>The Files page: sessions, transfers and their limits (section <c>ServerFiles</c>).</summary>
    ServerFiles.ServerFileSettings GetServerFiles();

    /// <summary>Sign-in attempts per client address (section <c>Auth:LoginRateLimit</c>).</summary>
    LoginRateLimitSettings GetLoginRateLimit();
}
