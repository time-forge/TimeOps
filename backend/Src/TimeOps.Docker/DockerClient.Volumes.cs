using System.Globalization;
using System.Text.Json;

namespace TimeOps.Docker;

/// <summary>Volumes and mounts through the Docker API (read, remove). Names travel URL-encoded, never in a command line.</summary>
public sealed partial class DockerApiSession
{
    private const string Delete = "DELETE";

    /// <summary>
    /// The volumes compose created for <paramref name="project"/> (label filter), kept ones included; null = every volume
    /// of the host.
    /// </summary>
    public async Task<IReadOnlyList<VolumeInfo>> ListVolumesAsync(string? project, CancellationToken ct)
    {
        if (project is not null && !ComposeProject.IsValidName(project)) throw new ArgumentException("Not a compose project name.", nameof(project));
        var query = project is null ? "" : $"?filters={LabelFilter(DockerLabels.ComposeProject, project)}";
        var response = await _client.SendApiAsync(_connection, Get, $"{DockerApiConnection.ApiPrefix}/volumes{query}", null, ct);
        DockerClient.EnsureApiOk(response, DockerClient.Operations.VolumeList);
        var body = JsonSerializer.Deserialize<VolumeListBody>(response.Body, Json) ?? throw DockerClient.ApiUnreadable(DockerClient.Operations.VolumeList);
        return [.. (body.Volumes ?? []).Where(v => v.Name is { Length: > 0 }).Select(ToVolume).OrderBy(v => v.Name, StringComparer.Ordinal)];
    }

    /// <summary>One volume; null when there is no such volume.</summary>
    public async Task<VolumeInfo?> InspectVolumeAsync(string name, CancellationToken ct)
    {
        if (!VolumeRef.IsValid(name)) throw new ArgumentException("Not a volume name.", nameof(name));
        var response = await _client.SendApiAsync(_connection, Get, $"{DockerApiConnection.ApiPrefix}/volumes/{Uri.EscapeDataString(name)}", null, ct);
        if (response.Status == 404) return null;
        DockerClient.EnsureApiOk(response, DockerClient.Operations.VolumeInspect);
        var body = JsonSerializer.Deserialize<VolumeBody>(response.Body, Json);
        return body?.Name is { Length: > 0 } ? ToVolume(body) : throw DockerClient.ApiUnreadable(DockerClient.Operations.VolumeInspect);
    }

    /// <summary>
    /// The containers of <paramref name="project"/> (running or stopped, label filter) with their mounts: one list call, no
    /// compose file needed. A stopped container still holds its volumes (Docker refuses to remove them).
    /// </summary>
    public Task<IReadOnlyList<ProjectContainerMounts>> ListProjectMountsAsync(string project, CancellationToken ct)
    {
        if (!ComposeProject.IsValidName(project)) throw new ArgumentException("Not a compose project name.", nameof(project));
        return ListContainerMountsAsync(LabelFilter(DockerLabels.ComposeProject, project), ct);
    }

    /// <summary>Every container of the host (running or stopped) with its mounts.</summary>
    public Task<IReadOnlyList<ProjectContainerMounts>> ListAllMountsAsync(CancellationToken ct) => ListContainerMountsAsync(null, ct);

    /// <summary>The containers (running or stopped) that mount volume <paramref name="name"/>.</summary>
    public async Task<IReadOnlyList<string>> ListVolumeUsersAsync(string name, CancellationToken ct)
    {
        if (!VolumeRef.IsValid(name)) throw new ArgumentException("Not a volume name.", nameof(name));
        return [.. (await ListContainerMountsAsync(Filter(VolumeFilter, name), ct)).Select(c => c.Container)];
    }

    /// <summary>Each volume's size in bytes (Docker walks the files: slow on large volumes); null when Docker reports none.</summary>
    public async Task<IReadOnlyDictionary<string, long?>> VolumeSizesAsync(CancellationToken ct)
    {
        var response = await _client.SendApiAsync(_connection, Get, $"{DockerApiConnection.ApiPrefix}/system/df?type=volume", null, ct);
        DockerClient.EnsureApiOk(response, DockerClient.Operations.VolumeSizes);
        var body = JsonSerializer.Deserialize<DiskUsageBody>(response.Body, Json) ?? throw DockerClient.ApiUnreadable(DockerClient.Operations.VolumeSizes);
        var sizes = new Dictionary<string, long?>(StringComparer.Ordinal);
        foreach (var volume in body.Volumes ?? [])
            if (volume.Name is { Length: > 0 } name)
                sizes[name] = volume.UsageData?.Size is >= 0 and var size ? size : null;
        return sizes;
    }

    /// <summary>Removes the volume (its data is gone). In use (any container, running or not) and missing are results, not errors.</summary>
    public async Task<VolumeRemoval> RemoveVolumeAsync(string name, CancellationToken ct)
    {
        if (!VolumeRef.IsValid(name)) throw new ArgumentException("Not a volume name.", nameof(name));
        var response = await _client.SendApiAsync(_connection, Delete, $"{DockerApiConnection.ApiPrefix}/volumes/{Uri.EscapeDataString(name)}", null, ct);
        if (response.Status == 404) return VolumeRemoval.NotFound;
        if (response.Status == 409) return VolumeRemoval.InUse;
        DockerClient.EnsureApiOk(response, DockerClient.Operations.VolumeRemove);
        return VolumeRemoval.Removed;
    }

    private const string LabelKey = "label";
    private const string VolumeFilter = "volume";
    private const char LabelSeparator = '=';

    private static string LabelFilter(string label, string value) => Filter(LabelKey, label + LabelSeparator + value);

    /// <summary>Docker's <c>filters</c> query value: URL-encoded JSON <c>{"key":["value"]}</c>.</summary>
    private static string Filter(string key, string value) =>
        Uri.EscapeDataString(JsonSerializer.Serialize(new Dictionary<string, string[]> { [key] = [value] }));

    private async Task<IReadOnlyList<ProjectContainerMounts>> ListContainerMountsAsync(string? filter, CancellationToken ct)
    {
        var query = filter is null ? "" : $"&filters={filter}";
        var response = await _client.SendApiAsync(_connection, Get, $"{DockerApiConnection.ApiPrefix}/containers/json?all=true{query}", null, ct);
        DockerClient.EnsureApiOk(response, DockerClient.Operations.ContainerList);
        var body = JsonSerializer.Deserialize<List<ContainerListItem>>(response.Body, Json)
            ?? throw DockerClient.ApiUnreadable(DockerClient.Operations.ContainerList);
        return [.. body
            .Select(c => new ProjectContainerMounts(
                (c.Names?.FirstOrDefault() ?? c.Id ?? "").TrimStart('/'),
                c.Labels?.GetValueOrDefault(DockerLabels.ComposeService) ?? "",
                [.. (c.Mounts ?? []).Where(m => m.Destination is { Length: > 0 })
                    .Select(m => new ContainerMount(m.Type ?? "", m.Name, m.Source, m.Destination!, m.RW == false))]))
            .Where(c => c.Container.Length > 0)
            .OrderBy(c => c.Service, StringComparer.Ordinal).ThenBy(c => c.Container, StringComparer.Ordinal)];
    }

    private static VolumeInfo ToVolume(VolumeBody volume) => new(volume.Name!, volume.Driver ?? "", volume.Mountpoint,
        DateTime.TryParse(volume.CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var created)
            ? DateTime.SpecifyKind(created, DateTimeKind.Utc) : null,
        volume.Labels?.GetValueOrDefault(DockerLabels.ComposeProject), volume.Labels?.GetValueOrDefault(DockerLabels.ComposeVolume));

    private sealed record VolumeListBody(List<VolumeBody>? Volumes);

    private sealed record VolumeBody(string? Name, string? Driver, string? Mountpoint, string? CreatedAt, Dictionary<string, string>? Labels);

    private sealed record DiskUsageBody(List<DiskUsageVolume>? Volumes);

    private sealed record DiskUsageVolume(string? Name, DiskUsageData? UsageData);

    private sealed record DiskUsageData(long? Size);

    private sealed record ContainerListItem(string? Id, List<string>? Names, Dictionary<string, string>? Labels, List<MountBody>? Mounts);

    private sealed record MountBody(string? Type, string? Name, string? Source, string? Destination, bool? RW);
}
