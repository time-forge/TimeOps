using FluentResults;
using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Docker;
using TimeOps.Contracts.Docker;
using TimeOps.Docker;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Docker;

namespace TimeOps.Infra.Services.Docker;

/// <summary>Container reads on a Docker host over its SSH session (<see cref="DockerHostSessions"/>). Log text is never logged.</summary>
public sealed class DockerContainerService(
    IDockerHostRepository hosts,
    DockerHostSessions sessions,
    IValidator<DockerContainerLogRequest> logValidator) : IDockerContainerService
{
    public const int DefaultTailLines = 500;

    public async Task<Result<DockerContainerLogResponse>> GetLogsAsync(Guid workspaceId, Guid dockerHostId, DockerContainerLogRequest request,
        CancellationToken ct)
    {
        var validation = await logValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var host = await hosts.FindAsync(workspaceId, dockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(dockerHostId);
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            var log = await session.Client.ContainerLogsAsync(request.Container,
                new ContainerLogOptions(request.TailLines ?? DefaultTailLines, request.SinceSeconds, request.Timestamps ?? false), ct);
            return new DockerContainerLogResponse(log.Text, log.Truncated);
        }
        catch (DockerCommandException error) when (error.Failure == DockerFailure.ContainerMissing)
        {
            return DockerContainerErrors.NotFound(request.Container, host.Name);
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }
    }
}
