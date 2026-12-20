using System.Text.Json;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.Runs;
using TimeOps.Contracts.Docker;
using TimeOps.Docker;
using TimeOps.Domains.Entities;
using ContractKind = TimeOps.Contracts.Docker.DockerHostKind;
using ContractMode = TimeOps.Contracts.Docker.DockerAppRunMode;
using DomainMode = TimeOps.Domains.Entities.DockerAppRunMode;

namespace TimeOps.Application.Features.Docker;

public static class DockerMappings
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Stored snapshots leave null fields out: a container without details costs no more than before.</summary>
    private static readonly JsonSerializerOptions WriteJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };
    private const string TcpProtocol = "tcp";

    /// <summary>Host addresses compose prints for a port published on every interface (empty: older versions).</summary>
    private static readonly string[] AnyAddresses = ["0.0.0.0", "::", ""];

    public static ContractMode ToContract(this DomainMode mode) => mode switch
    {
        DomainMode.Apply => ContractMode.Apply,
        DomainMode.Uninstall => ContractMode.Uninstall,
        _ => ContractMode.Plan,
    };

    public static DomainMode ToDomain(this ContractMode mode) => mode switch
    {
        ContractMode.Apply => DomainMode.Apply,
        ContractMode.Uninstall => DomainMode.Uninstall,
        _ => DomainMode.Plan,
    };

    public static DockerHostResponse ToResponse(this DockerHost host, Server? server, int applicationCount) =>
        new(host.Id, host.Name, ContractKind.Standalone, host.ServerId, server?.Name, server?.Host, host.DockerVersion, host.ComposeVersion,
            host.UsesSudo, host.CheckedAt, host.CheckError, applicationCount, host.CreatedAt);

    public static DockerLastRunResponse ToLastRun(this DockerAppRun run) =>
        new(run.Id, run.Mode.ToContract(), run.Status.ToContract(), run.FinishedAt ?? run.StartedAt ?? run.QueuedAt);

    /// <param name="lastRun">The run of <see cref="DockerApp.LastRunId"/>; null when none.</param>
    /// <param name="environment">The environment of <see cref="DockerApp.EnvironmentId"/>; null when none.</param>
    public static DockerAppSummaryResponse ToSummary(this DockerApp app, string? hostName, DockerAppRun? lastRun, AppEnvironment? environment)
    {
        var containers = ReadContainers(app.ContainersJson);
        return new DockerAppSummaryResponse(app.Id, app.Name, app.DockerHostId, hostName, app.Deployed, app.Revision, app.LastAppliedAt,
            app.LastRunId, containers.Count, containers.Count(c => c.State == ContainerStates.Running), app.CreatedAt, app.Template,
            lastRun?.ToLastRun(), app.NeedsApply, environment.ToAppEnvironment());
    }

    /// <summary>The application's resource limits (both null for compose applications and unlimited ones).</summary>
    public static DockerResourceLimits Limits(this DockerApp app) =>
        new(app.MemoryLimitMib, app.CpuLimitMillicores, app.MemoryReservationMib, app.MemorySwapMib, app.CpuShares, app.Cpuset);

    /// <param name="compose">The decrypted compose file; null when it does not decrypt.</param>
    /// <param name="template">The application's template (from the catalog); null for a pasted compose file.</param>
    /// <param name="serverHost">The address of the Docker host's server; null when it is gone.</param>
    /// <param name="lastRun">The run of <see cref="DockerApp.LastRunId"/>; null when none.</param>
    /// <param name="environment">The environment of <see cref="DockerApp.EnvironmentId"/>; null when none.</param>
    public static DockerAppResponse ToResponse(this DockerApp app, string? hostName, string? compose, Templates.DockerTemplate? template,
        string? serverHost, DockerAppRun? lastRun, AppEnvironment? environment, bool variablesChanged)
    {
        var containers = ReadContainers(app.ContainersJson);
        var inputs = ReadMap(app.InputsJson);
        var templateSecrets = ReadMap(app.TemplateSecretsJson);
        var connection = template?.Connection is { } c ? Connection(c, app.Name, containers, inputs, templateSecrets, serverHost) : null;
        return new DockerAppResponse(app.Id, app.Name, app.ComposeProject, app.DockerHostId, hostName, compose, compose is null, app.TimeoutSeconds, app.Deployed,
            app.Revision, app.LastAppliedAt, app.LastRunId, containers, app.ContainersAt, app.CreatedAt, app.CreatedBy, app.UpdatedAt,
            app.VariableGroupIds(), app.SecretRefs(), app.Template, app.TemplateVersion, inputs, templateSecrets, connection,
            lastRun?.ToLastRun(), app.NeedsApply || variablesChanged, app.Limits(), app.VariableRefs(), variablesChanged, environment.ToAppEnvironment());
    }

    /// <summary>
    /// The connection block of a template application. Inside the project network the service name resolves (compose DNS).
    /// From outside: the published host port of the service's port in the last container state; a port published on every
    /// address (<c>0.0.0.0</c>, <c>::</c>) is reached at the server's address, one bound to a single address at that address.
    /// The password is named (stored input or workspace secret), never included. Other applications on the host reach it on
    /// the shared network by <paramref name="appName"/> (the alias the apply's join step gives it), reported only when the
    /// stored containers show the attachment.
    /// </summary>
    public static DockerConnectionResponse Connection(Templates.TemplateConnection connection, string appName, IReadOnlyList<DockerContainerResponse> containers,
        IReadOnlyDictionary<string, string> inputs, IReadOnlyDictionary<string, string> templateSecrets, string? serverHost)
    {
        var published = containers.Where(c => c.Service == connection.Service)
            .SelectMany(c => c.Ports)
            .Where(p => p.ContainerPort == connection.Port && p.HostPort is not null && p.Protocol == TcpProtocol)
            .OrderBy(p => AnyAddresses.Contains(p.HostIp) ? 0 : 1)
            .FirstOrDefault();
        var externalHost = published is null ? null : AnyAddresses.Contains(published.HostIp) ? serverHost : published.HostIp;
        string? Input(string? name) => name is not null && inputs.TryGetValue(name, out var value) && value.Length > 0 ? value : null;
        var password = connection.Password;
        var secret = password is not null ? templateSecrets.GetValueOrDefault(password) : null;
        var shared = containers.Any(c => c.Service == connection.Service && c.Networks?.Contains(DockerNetworks.Shared) == true);
        return new DockerConnectionResponse(connection.Scheme, connection.Service, connection.Service, connection.Port, externalHost,
            externalHost is null ? null : published!.HostPort, Input(connection.Database), Input(connection.User),
            password is not null && secret is null ? password : null, secret, connection.Url,
            shared ? DockerNetworks.Shared : null, shared ? appName : null);
    }

    public static IReadOnlyDictionary<string, string> ReadMap(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new Dictionary<string, string>();

    public static string WriteMap(IReadOnlyDictionary<string, string> map) =>
        JsonSerializer.Serialize(map.OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(p => p.Key, p => p.Value));

    public static DockerTemplateResponse ToResponse(this Templates.DockerTemplate template) =>
        new(template.Name, template.Title, template.Description, template.Version, template.Category, template.Icon,
            [.. template.Inputs.Select(i => new DockerTemplateInputResponse(i.Name, i.Label, Enum.Parse<DockerTemplateInputType>(i.Type.ToString()),
                i.Description, i.Default, i.Required, i.Pattern, i.Min, i.Max, i.Options, i.Generate))]);

    public static DockerAppRunResponse ToResponse(this DockerAppRun run) =>
        new(run.Id, run.AppId, run.DockerHostId, run.AppName, run.Mode.ToContract(), run.Status.ToContract(), run.Revision, run.TriggeredBy,
            run.QueuedAt, run.StartedAt, run.FinishedAt, run.ErrorMessage, run.LastSeq, run.LogTruncated);

    /// <summary>Containers recorded before ports were stored have none.</summary>
    public static IReadOnlyList<DockerContainerResponse> ReadContainers(string? json) =>
        json is null
            ? []
            : (JsonSerializer.Deserialize<List<DockerContainerResponse>>(json, Json) ?? []).Select(c => c with { Ports = c.Ports ?? [] }).ToList();

    /// <summary>
    /// JSON of the containers for a <see cref="DockerApp.ContainersJsonMaxLength"/> column, with each container's inspect
    /// <paramref name="details"/> (by name) when given. Too long: the details are dropped first (every container keeps what
    /// compose ps reports, which domains and the proxy read), then the last containers until it fits.
    /// </summary>
    public static string WriteContainers(IReadOnlyList<ContainerInfo> containers, IReadOnlyDictionary<string, ContainerDetails>? details = null)
    {
        var plain = containers.Select(c => new DockerContainerResponse(c.Service, c.Name, c.Image, c.State, c.Health, c.Status,
            [.. c.Ports.Select(p => new DockerPortResponse(p.HostIp, p.HostPort, p.ContainerPort, p.Protocol))], c.Networks)).ToList();
        if (details is { Count: > 0 })
        {
            var full = plain.Select(c => details.TryGetValue(c.Name, out var d) ? WithDetails(c, d) : c).ToList();
            var fullJson = JsonSerializer.Serialize(full, WriteJson);
            if (fullJson.Length <= DockerApp.ContainersJsonMaxLength) return fullJson;
        }
        var json = JsonSerializer.Serialize(plain, WriteJson);
        while (json.Length > DockerApp.ContainersJsonMaxLength && plain.Count > 0)
        {
            plain.RemoveAt(plain.Count - 1);
            json = JsonSerializer.Serialize(plain, WriteJson);
        }
        return json;
    }

    private static DockerContainerResponse WithDetails(DockerContainerResponse c, ContainerDetails d) =>
        c with
        {
            Id = d.Id,
            ImageId = d.ImageId,
            RestartCount = d.RestartCount,
            ExitCode = d.ExitCode,
            StartedAt = d.StartedAt,
            FinishedAt = d.FinishedAt,
            Mounts = [.. d.Mounts.Select(m => new DockerContainerMountResponse(m.Type, m.Name, m.Source, m.Destination, m.ReadOnly))],
        };

    public static IReadOnlyList<DockerPlannedChangeResponse> ReadChanges(string? json) =>
        json is null ? [] : JsonSerializer.Deserialize<List<DockerPlannedChangeResponse>>(json, ChangesJson) ?? [];

    /// <summary>JSON of the changes for <see cref="DockerAppRun.ChangesJsonMaxLength"/>: keeps the first ones that fit.</summary>
    public static string WriteChanges(IReadOnlyList<PlannedChange> changes)
    {
        var kept = changes.Select(c => new DockerPlannedChangeResponse(Enum.Parse<DockerPlannedKind>(c.Kind.ToString()), c.Name, c.Service,
            Enum.Parse<DockerPlannedAction>(c.Action.ToString()))).ToList();
        var json = JsonSerializer.Serialize(kept, ChangesJson);
        while (json.Length > DockerAppRun.ChangesJsonMaxLength && kept.Count > 0)
        {
            kept.RemoveAt(kept.Count - 1);
            json = JsonSerializer.Serialize(kept, ChangesJson);
        }
        return json;
    }

    /// <summary>Enums as snake_case names (like the API), so stored rows read the same after a rename of the C# member.</summary>
    private static readonly JsonSerializerOptions ChangesJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    /// <summary>The compose file, or null when it does not decrypt (the encryption keys changed).</summary>
    public static string? RevealCompose(this ISecretProtector secrets, Guid workspaceId, string ciphertext)
    {
        try
        {
            return secrets.Decrypt(ciphertext, new SecretScope(workspaceId, SecretPurposes.DockerCompose));
        }
        catch (Exception)
        {
            // The exception says nothing useful to a user and could name internals: null is enough.
            return null;
        }
    }

    /// <summary>
    /// A template application's (or run's) stored secret input values: empty when there are none, null when they do not
    /// decrypt (the encryption keys changed).
    /// </summary>
    public static IReadOnlyDictionary<string, string>? RevealTemplateValues(this ISecretProtector secrets, Guid workspaceId, string? ciphertext)
    {
        if (ciphertext is null) return new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            return secrets.DecryptJson<Dictionary<string, string>>(ciphertext, new SecretScope(workspaceId, SecretPurposes.DockerTemplateValues));
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Byte for byte: no trimming, no newline changes.</summary>
    public static string ProtectCompose(this ISecretProtector secrets, Guid workspaceId, string compose) =>
        secrets.Encrypt(compose, new SecretScope(workspaceId, SecretPurposes.DockerCompose));
}

/// <summary>Container states as <c>docker compose ps</c> writes them.</summary>
public static class ContainerStates
{
    public const string Running = "running";
}

/// <summary>Steps of a Docker application run (names shown in the UI and the log).</summary>
public static class DockerAppRunSteps
{
    public const string Connect = "Connect";
    public const string CheckDocker = "Check Docker";
    public const string Validate = "Validate";
    public const string Plan = "Plan changes";
    public const string Write = "Write compose file";
    public const string Pull = "Pull images";
    public const string Up = "Start services";

    /// <summary>Template applications with a connection: the service's container joins the host's shared network.</summary>
    public const string JoinNetwork = "Join " + DockerNetworks.Shared;
    public const string Down = "Stop services";
    public const string Status = "Status";
}
