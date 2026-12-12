using TimeOps.Application.Features.Runs;
using TimeOps.Contracts.Builds;
using TimeOps.Domains.Entities;
using ContractKind = TimeOps.Contracts.Builds.BuildSourceKind;
using ContractMethod = TimeOps.Contracts.Builds.BuildMethod;
using DomainKind = TimeOps.Domains.Entities.BuildSourceKind;
using DomainMethod = TimeOps.Domains.Entities.BuildMethod;

namespace TimeOps.Application.Features.Builds;

public static class BuildMappings
{
    private const char TagSeparator = ':';

    public static BuildRunResponse ToResponse(this BuildRun r) =>
        new(r.Id, r.SourceKind.ToContract(), r.BuildMethod.ToContract(), r.RepositoryId, r.RepositoryName, r.Revision, r.SourcePath, r.CommitSha,
            r.DockerHostId, r.DockerHostName, r.DockerfilePath, r.ContextPath, r.ImageName, r.ImageTag,
            (r.BuiltTag ?? r.ImageTag) is { } tag ? r.ImageName + TagSeparator + tag : null, r.ImageId, r.ContextBytes, r.NoCache, r.TimeoutSeconds, r.RebuildOfId,
            r.Status.ToContract(), r.TriggeredBy, r.QueuedAt, r.StartedAt, r.FinishedAt, r.ErrorMessage, r.LastSeq, r.LogTruncated);

    public static ContractKind ToContract(this DomainKind kind) => kind switch
    {
        DomainKind.Repository => ContractKind.Repository,
        DomainKind.Path => ContractKind.Path,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    public static DomainKind ToDomain(this ContractKind kind) => kind switch
    {
        ContractKind.Repository => DomainKind.Repository,
        ContractKind.Path => DomainKind.Path,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    public static ContractMethod ToContract(this DomainMethod method) => method switch
    {
        DomainMethod.Dockerfile => ContractMethod.Dockerfile,
        _ => throw new ArgumentOutOfRangeException(nameof(method), method, null),
    };

    public static DomainMethod ToDomain(this ContractMethod method) => method switch
    {
        ContractMethod.Dockerfile => DomainMethod.Dockerfile,
        _ => throw new ArgumentOutOfRangeException(nameof(method), method, null),
    };

    /// <summary>The build's source as the ports take it.</summary>
    public static BuildSource Source(this BuildRun r) => r.SourceKind switch
    {
        DomainKind.Repository => new BuildSource.Repository(r.RepositoryId!.Value, r.Revision!),
        DomainKind.Path => new BuildSource.Path(r.SourcePath!),
        _ => throw new ArgumentOutOfRangeException(nameof(r), r.SourceKind, null),
    };
}

/// <summary>Steps a build opens.</summary>
public static class BuildRunSteps
{
    public const string FetchSource = "Fetch source";
    public const string Connect = "Connect";
    public const string BuildImage = "Build image";
    public const string CleanUpImages = "Clean up images";
}

/// <summary>The source cache's owner kind of a build's checkout (the cache worker asks the build whether it is still active).</summary>
public static class BuildSourceOwners
{
    public const string Build = "build";
}
