using FluentResults;
using TimeOps.Contracts.Health;
using DomainKind = TimeOps.Domains.Entities.AppHealthKind;

namespace TimeOps.Application.Features.Health;

/// <summary>
/// The shared health of every application kind (spec 2026-12-05-app-health-monitoring-design): the services that check an
/// application report here (whoever triggered the check), the list pages read here. One row per application
/// (<c>app_health</c>).
/// </summary>
public interface IAppHealthService
{
    /// <summary>
    /// Records a check (insert or update). Never fails the caller's own work: a storage error is logged and swallowed.
    /// </summary>
    Task ReportAsync(AppHealthReport report, CancellationToken ct);

    /// <summary>The application was deleted (there is no foreign key to it). Never fails the caller (logged).</summary>
    Task RemoveAsync(Guid workspaceId, DomainKind kind, Guid appId, CancellationToken ct);

    /// <summary>Removes records of a kind whose application is not in <paramref name="existing"/> (all workspaces; the worker).</summary>
    Task PruneAsync(DomainKind kind, IReadOnlyCollection<(Guid WorkspaceId, Guid AppId)> existing, CancellationToken ct);

    Task<Result<IReadOnlyList<AppHealthResponse>>> ListAsync(Guid workspaceId, AppHealthListRequest request, CancellationToken ct);
}
