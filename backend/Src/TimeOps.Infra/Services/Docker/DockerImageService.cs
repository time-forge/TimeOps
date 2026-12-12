using FluentResults;
using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Services;
using TimeOps.Contracts.Docker;
using TimeOps.Docker;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Docker;

namespace TimeOps.Infra.Services.Docker;

/// <summary>Images of a Docker host over its SSH session (Docker API): list with their containers, details, tags, delete, prune unused.</summary>
public sealed class DockerImageService(
    IDockerHostRepository hosts,
    DockerHostSessions sessions,
    IValidator<DeleteDockerImageRequest> deleteValidator,
    IValidator<GetDockerImageRequest> getValidator,
    IValidator<DockerImageTagRequest> tagValidator,
    IAuditService audit) : IDockerImageService
{
    public async Task<Result<DockerImageListResponse>> ListAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct)
    {
        var host = await hosts.FindAsync(workspaceId, dockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(dockerHostId);
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            await using var api = await session.Client.OpenApiSessionAsync(ct);
            var images = await api.ListImagesAsync(ct);
            var containers = await api.ListContainersAsync(ct);
            return new DockerImageListResponse([.. images.Select(i => new DockerImageResponse(i.Id, i.Tags, i.SizeBytes, i.CreatedAt,
                [.. containers.Where(c => c.ImageId == i.Id).Select(c => c.Name)], i.Labels))]);
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }
    }

    public async Task<Result> DeleteAsync(Guid workspaceId, Guid dockerHostId, DeleteDockerImageRequest request, CancellationToken ct)
    {
        var validation = await deleteValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var host = await hosts.FindAsync(workspaceId, dockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(dockerHostId);
        IReadOnlyList<string> tags;
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            await using var api = await session.Client.OpenApiSessionAsync(ct);
            var image = (await api.ListImagesAsync(ct)).FirstOrDefault(i => i.Id == request.Id);
            if (image is null) return DockerImageErrors.NotFound(request.Id, host.Name);
            tags = image.Tags;
            // Removal is forced (every tag goes), so a stopped container's image must be refused here.
            var users = (await api.ListContainersAsync(ct)).Where(c => c.ImageId == request.Id).Select(c => c.Name).ToList();
            if (users.Count > 0) return DockerImageErrors.InUse(Display(image), users);
            switch (await api.RemoveImageAsync(request.Id, ct))
            {
                case ImageRemoval.NotFound:
                    return DockerImageErrors.NotFound(request.Id, host.Name);
                case ImageRemoval.InUse:
                    return DockerImageErrors.InUse(Display(image), []);
            }
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }
        await audit.RecordAsync(DockerAudit.ImageDelete(workspaceId, dockerHostId, request.Id, tags), ct);
        return Result.Ok();
    }

    public async Task<Result<DockerImagePruneResponse>> PruneAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct)
    {
        var host = await hosts.FindAsync(workspaceId, dockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(dockerHostId);
        ImagePrune pruned;
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            await using var api = await session.Client.OpenApiSessionAsync(ct);
            pruned = await api.PruneImagesAsync(ct);
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }
        await audit.RecordAsync(DockerAudit.ImagePrune(workspaceId, dockerHostId, host.Name, pruned.Deleted, pruned.ReclaimedBytes), ct);
        return new DockerImagePruneResponse(pruned.Deleted, pruned.ReclaimedBytes);
    }

    public async Task<Result<DockerImageDetailResponse>> GetAsync(Guid workspaceId, Guid dockerHostId, GetDockerImageRequest request,
        CancellationToken ct)
    {
        var validation = await getValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var host = await hosts.FindAsync(workspaceId, dockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(dockerHostId);
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            await using var api = await session.Client.OpenApiSessionAsync(ct);
            return await DetailAsync(api, request.Id, host.Name, ct);
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }
    }

    public async Task<Result<DockerImageDetailResponse>> AddTagAsync(Guid workspaceId, Guid dockerHostId, string id, DockerImageTagRequest request,
        CancellationToken ct)
    {
        var validation = await getValidator.ValidateAsync(new GetDockerImageRequest(id), ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        validation = await tagValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var host = await hosts.FindAsync(workspaceId, dockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(dockerHostId);
        Result<DockerImageDetailResponse> detail;
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            await using var api = await session.Client.OpenApiSessionAsync(ct);
            if (!await api.TagImageAsync(id, request.Reference, ct)) return DockerImageErrors.NotFound(id, host.Name);
            detail = await DetailAsync(api, id, host.Name, ct);
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }
        await audit.RecordAsync(DockerAudit.ImageTag(workspaceId, dockerHostId, id, request.Reference), ct);
        return detail;
    }

    public async Task<Result<DockerImageDetailResponse>> RemoveTagAsync(Guid workspaceId, Guid dockerHostId, string id, DockerImageTagRequest request,
        CancellationToken ct)
    {
        var validation = await getValidator.ValidateAsync(new GetDockerImageRequest(id), ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        validation = await tagValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var host = await hosts.FindAsync(workspaceId, dockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(dockerHostId);
        Result<DockerImageDetailResponse> detail;
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            await using var api = await session.Client.OpenApiSessionAsync(ct);
            var image = await api.InspectImageAsync(id, ct);
            if (image is null) return DockerImageErrors.NotFound(id, host.Name);
            if (!image.Tags.Contains(request.Reference, StringComparer.Ordinal)) return DockerImageErrors.TagNotFound(request.Reference, Display(image));
            // Without other tags, Docker would remove the image itself: that is Delete image (with its in-use check).
            if (image.Tags.Count == 1) return DockerImageErrors.LastTag(request.Reference);
            switch (await api.UntagImageAsync(request.Reference, ct))
            {
                case ImageRemoval.NotFound:
                    return DockerImageErrors.TagNotFound(request.Reference, Display(image));
                case ImageRemoval.InUse:
                    return DockerImageErrors.InUse(Display(image), []);
            }
            detail = await DetailAsync(api, id, host.Name, ct);
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }
        await audit.RecordAsync(DockerAudit.ImageUntag(workspaceId, dockerHostId, id, request.Reference), ct);
        return detail;
    }

    private static async Task<Result<DockerImageDetailResponse>> DetailAsync(DockerApiSession api, string id, string hostName, CancellationToken ct)
    {
        var image = await api.InspectImageAsync(id, ct);
        if (image is null) return DockerImageErrors.NotFound(id, hostName);
        var containers = await api.ListContainersAsync(ct);
        return new DockerImageDetailResponse(image.Id, image.Tags, image.Digests, image.CreatedAt, image.Architecture, image.Variant, image.Os,
            image.SizeBytes, image.Layers, image.ExposedPorts, image.User, image.WorkingDirectory, image.Labels,
            [.. containers.Where(c => c.ImageId == image.Id).Select(c => c.Name)]);
    }

    private static string Display(HostImage image) => image.Tags.FirstOrDefault() ?? image.Id;

    private static string Display(HostImageDetail image) => image.Tags.FirstOrDefault() ?? image.Id;
}
