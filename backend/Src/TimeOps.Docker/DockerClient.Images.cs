using System.Text.Json;

namespace TimeOps.Docker;

/// <summary>
/// One image's details and its tags through the Docker API. The inspect body is read into records without the image's
/// environment, command or entrypoint (a Dockerfile <c>ENV</c> may hold a value): those are never deserialized.
/// </summary>
public sealed partial class DockerApiSession
{
    private const string TagSuffix = "/tag";
    private const string RepoQuery = "?repo=";
    private const string TagQuery = "&tag=";

    /// <summary>The image's details; null when there is no such image.</summary>
    public async Task<HostImageDetail?> InspectImageAsync(string id, CancellationToken ct)
    {
        if (!ImageRef.IsValid(id)) throw new ArgumentException("Not an image id.", nameof(id));
        var response = await _client.SendApiAsync(_connection, Get,
            $"{DockerApiConnection.ApiPrefix}{ImagesPath}/{Uri.EscapeDataString(id)}{InspectSuffix}", null, ct);
        if (response.Status == 404) return null;
        DockerClient.EnsureApiOk(response, DockerClient.Operations.ImageInspect);
        var body = JsonSerializer.Deserialize<ImageDetailBody>(response.Body, Json);
        if (body?.Id is not { Length: > 0 } imageId) throw DockerClient.ApiUnreadable(DockerClient.Operations.ImageInspect);
        return new HostImageDetail(
            imageId,
            [.. (body.RepoTags ?? []).Order(StringComparer.Ordinal)],
            [.. (body.RepoDigests ?? []).Order(StringComparer.Ordinal)],
            ParseTime(body.Created),
            body.Architecture ?? "",
            body.Variant,
            body.Os ?? "",
            body.Size ?? 0,
            body.RootFS?.Layers?.Count ?? 0,
            [.. (body.Config?.ExposedPorts?.Keys.AsEnumerable() ?? []).Order(StringComparer.Ordinal)],
            body.Config?.User is { Length: > 0 } user ? user : null,
            body.Config?.WorkingDir is { Length: > 0 } dir ? dir : null,
            body.Config?.Labels ?? new Dictionary<string, string>());
    }

    /// <summary>
    /// Gives image <paramref name="id"/> the tag <paramref name="reference"/> (<c>name:tag</c>). Docker moves a tag another
    /// image had. False when there is no such image.
    /// </summary>
    public async Task<bool> TagImageAsync(string id, string reference, CancellationToken ct)
    {
        if (!ImageRef.IsValid(id)) throw new ArgumentException("Not an image id.", nameof(id));
        if (!ImageTagRef.IsValid(reference)) throw new ArgumentException("Not an image reference with a tag.", nameof(reference));
        var (repository, tag) = ImageTagRef.Split(reference);
        var response = await _client.SendApiAsync(_connection, Post,
            $"{DockerApiConnection.ApiPrefix}{ImagesPath}/{Uri.EscapeDataString(id)}{TagSuffix}{RepoQuery}{Uri.EscapeDataString(repository)}{TagQuery}{Uri.EscapeDataString(tag)}",
            null, ct);
        if (response.Status == 404) return false;
        DockerClient.EnsureApiOk(response, DockerClient.Operations.ImageTag);
        return true;
    }

    /// <summary>
    /// Removes the tag <paramref name="reference"/> without force: an image with other tags only loses this one; the last
    /// tag of an image removes the image, which Docker refuses while a container uses it.
    /// </summary>
    public async Task<ImageRemoval> UntagImageAsync(string reference, CancellationToken ct)
    {
        if (!ImageTagRef.IsValid(reference)) throw new ArgumentException("Not an image reference with a tag.", nameof(reference));
        var response = await _client.SendApiAsync(_connection, Delete,
            $"{DockerApiConnection.ApiPrefix}{ImagesPath}/{Uri.EscapeDataString(reference)}", null, ct);
        if (response.Status == 404) return ImageRemoval.NotFound;
        if (response.Status == 409) return ImageRemoval.InUse;
        DockerClient.EnsureApiOk(response, DockerClient.Operations.ImageUntag);
        return ImageRemoval.Removed;
    }

    // No Env, Cmd, Entrypoint, Shell or Healthcheck properties: never read (see the class summary).
    private sealed record ImageDetailBody(string? Id, List<string>? RepoTags, List<string>? RepoDigests, string? Created, string? Architecture,
        string? Variant, string? Os, long? Size, ImageConfigBody? Config, RootFsBody? RootFS);

    private sealed record ImageConfigBody(Dictionary<string, JsonElement>? ExposedPorts, string? User, string? WorkingDir, Dictionary<string, string>? Labels);

    private sealed record RootFsBody(List<string>? Layers);
}
