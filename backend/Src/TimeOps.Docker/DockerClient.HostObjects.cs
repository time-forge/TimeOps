using System.Globalization;
using System.Text.Json;

namespace TimeOps.Docker;

/// <summary>
/// Containers and images of the whole host through the Docker API: list, start / stop / restart, remove, prune. Names and
/// ids are checked and travel URL-encoded in the path, never in a command line. 404 / 409 / 304 are results.
/// </summary>
public sealed partial class DockerApiSession
{
    /// <summary>Seconds Docker gives a container's process to stop before killing it (stop, restart).</summary>
    public const int StopGraceSeconds = 10;

    private const string ForceQuery = "?force=true";
    private const string ContainersPath = "/containers";
    private const string ListAllQuery = "/json?all=true";
    private const string ImagesPath = "/images";
    private const string ImageListQuery = "/json";
    private const string PruneQuery = "/prune?filters=";
    private const string StartVerb = "start";
    private const string StopVerb = "stop";
    private const string RestartVerb = "restart";
    private const string GraceQuery = "?t=";
    private const string DanglingValue = "false";

    /// <summary>Every container of the host, running or stopped, by name.</summary>
    public async Task<IReadOnlyList<HostContainer>> ListContainersAsync(CancellationToken ct)
    {
        var response = await _client.SendApiAsync(_connection, Get, $"{DockerApiConnection.ApiPrefix}{ContainersPath}{ListAllQuery}", null, ct);
        DockerClient.EnsureApiOk(response, DockerClient.Operations.ContainerList);
        var body = JsonSerializer.Deserialize<List<HostContainerBody>>(response.Body, Json)
            ?? throw DockerClient.ApiUnreadable(DockerClient.Operations.ContainerList);
        return [.. body
            .Select(c => new HostContainer(
                c.Id ?? "",
                (c.Names?.FirstOrDefault() ?? c.Id ?? "").TrimStart('/'),
                c.Image ?? "",
                c.ImageID ?? "",
                c.State ?? "",
                c.Status ?? "",
                c.Created is { } created ? DateTimeOffset.FromUnixTimeSeconds(created).UtcDateTime : null,
                c.Labels?.GetValueOrDefault(DockerLabels.ComposeProject),
                c.Labels?.GetValueOrDefault(DockerLabels.ComposeService),
                [.. (c.Ports ?? []).Where(p => p.PrivatePort is > 0)
                    .Select(p => new PortInfo(p.IP ?? "", p.PublicPort is > 0 ? p.PublicPort : null, p.PrivatePort!.Value, p.Type ?? ""))]))
            .Where(c => c.Name.Length > 0)
            .OrderBy(c => c.Name, StringComparer.Ordinal)];
    }

    /// <summary>Starts, stops or restarts a container (stop and restart wait <see cref="StopGraceSeconds"/> before a kill).</summary>
    public async Task<ContainerActionResult> ContainerActionAsync(string container, ContainerAction action, CancellationToken ct)
    {
        if (!ContainerRef.IsValid(container)) throw new ArgumentException("Not a container name or id.", nameof(container));
        var grace = GraceQuery + StopGraceSeconds.ToString(CultureInfo.InvariantCulture);
        var (verb, operation) = action switch
        {
            ContainerAction.Start => (StartVerb, DockerClient.Operations.ContainerStart),
            ContainerAction.Stop => (StopVerb + grace, DockerClient.Operations.ContainerStop),
            ContainerAction.Restart => (RestartVerb + grace, DockerClient.Operations.ContainerRestart),
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };
        var response = await _client.SendApiAsync(_connection, Post,
            $"{DockerApiConnection.ApiPrefix}{ContainersPath}/{Uri.EscapeDataString(container)}/{verb}", null, ct);
        if (response.Status == 404) return ContainerActionResult.NotFound;
        if (response.Status == 304) return ContainerActionResult.AlreadyDone;
        DockerClient.EnsureApiOk(response, operation);
        return ContainerActionResult.Done;
    }

    /// <summary>Removes a container, running or not; its named volumes stay.</summary>
    public async Task<ContainerRemoval> RemoveContainerAsync(string container, CancellationToken ct)
    {
        if (!ContainerRef.IsValid(container)) throw new ArgumentException("Not a container name or id.", nameof(container));
        var response = await _client.SendApiAsync(_connection, Delete,
            $"{DockerApiConnection.ApiPrefix}{ContainersPath}/{Uri.EscapeDataString(container)}{ForceQuery}", null, ct);
        if (response.Status == 404) return ContainerRemoval.NotFound;
        DockerClient.EnsureApiOk(response, DockerClient.Operations.ContainerRemove);
        return ContainerRemoval.Removed;
    }

    /// <summary>Every image of the host (intermediate layers left out).</summary>
    public async Task<IReadOnlyList<HostImage>> ListImagesAsync(CancellationToken ct)
    {
        var response = await _client.SendApiAsync(_connection, Get, $"{DockerApiConnection.ApiPrefix}{ImagesPath}{ImageListQuery}", null, ct);
        DockerClient.EnsureApiOk(response, DockerClient.Operations.ImageList);
        var body = JsonSerializer.Deserialize<List<ImageBody>>(response.Body, Json) ?? throw DockerClient.ApiUnreadable(DockerClient.Operations.ImageList);
        return [.. body.Where(i => i.Id is { Length: > 0 })
            .Select(i => new HostImage(i.Id!, [.. (i.RepoTags ?? []).Where(t => t != NoTag).Order(StringComparer.Ordinal)], i.Size ?? 0,
                i.Created is { } created ? DateTimeOffset.FromUnixTimeSeconds(created).UtcDateTime : null,
                i.Labels ?? new Dictionary<string, string>()))
            .OrderBy(i => i.Tags.Count == 0).ThenBy(i => i.Tags.FirstOrDefault(), StringComparer.Ordinal)];
    }

    /// <summary>
    /// Removes an image by id with every tag of it (<c>force</c>: an image with several tags is otherwise refused). The
    /// caller checks first that no container uses it: forced, Docker would untag an image a stopped container uses.
    /// A running container's image still answers 409 (<see cref="ImageRemoval.InUse"/>).
    /// </summary>
    public async Task<ImageRemoval> RemoveImageAsync(string id, CancellationToken ct)
    {
        if (!ImageRef.IsValid(id)) throw new ArgumentException("Not an image id.", nameof(id));
        var response = await _client.SendApiAsync(_connection, Delete, $"{DockerApiConnection.ApiPrefix}{ImagesPath}/{Uri.EscapeDataString(id)}{ForceQuery}", null, ct);
        if (response.Status == 404) return ImageRemoval.NotFound;
        if (response.Status == 409) return ImageRemoval.InUse;
        DockerClient.EnsureApiOk(response, DockerClient.Operations.ImageRemove);
        return ImageRemoval.Removed;
    }

    /// <summary>Removes every image no container uses (tagged ones too), as <c>docker image prune -a</c>.</summary>
    public async Task<ImagePrune> PruneImagesAsync(CancellationToken ct)
    {
        var response = await _client.SendApiAsync(_connection, Post,
            $"{DockerApiConnection.ApiPrefix}{ImagesPath}{PruneQuery}{Filter(DanglingKey, DanglingValue)}", null, ct);
        DockerClient.EnsureApiOk(response, DockerClient.Operations.ImagePrune);
        var body = JsonSerializer.Deserialize<PruneBody>(response.Body, Json) ?? throw DockerClient.ApiUnreadable(DockerClient.Operations.ImagePrune);
        return new ImagePrune((body.ImagesDeleted ?? []).Count(d => d.Deleted is { Length: > 0 }), body.SpaceReclaimed ?? 0);
    }

    private const string NoTag = "<none>:<none>";
    private const string DanglingKey = "dangling";

    private sealed record HostContainerBody(string? Id, List<string>? Names, string? Image, string? ImageID, string? State, string? Status, long? Created,
        Dictionary<string, string>? Labels, List<PortBody>? Ports);

    private sealed record PortBody(string? IP, int? PrivatePort, int? PublicPort, string? Type);

    private sealed record ImageBody(string? Id, List<string>? RepoTags, long? Size, long? Created, Dictionary<string, string>? Labels);

    private sealed record PruneBody(List<PruneDeleted>? ImagesDeleted, long? SpaceReclaimed);

    private sealed record PruneDeleted(string? Deleted, string? Untagged);
}
