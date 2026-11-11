using TimeOps.EfCore.Extensions.Entities;

namespace TimeOps.Domains.Entities;

/// <summary>A chunk of an application run's log lines (<see cref="SeqFrom"/>..<see cref="SeqTo"/>), like <see cref="ProvisionRunLog"/>.</summary>
public sealed class AppRunLog : Entity<Guid>
{
    public const int ContentMaxLength = ProvisionRunLog.ContentMaxLength;

    public AppRunLog(Guid workspaceId, Guid runId, Guid? stepId, long seqFrom, long seqTo, string content, DateTime now)
        : base(Guid.CreateVersion7())
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(content.Length, ContentMaxLength, nameof(content));
        WorkspaceId = workspaceId;
        RunId = runId;
        StepId = stepId;
        SeqFrom = seqFrom;
        SeqTo = seqTo;
        Content = content;
        CreatedAt = now;
    }

    private AppRunLog()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid RunId { get; private set; }

    /// <summary>Id of the step (in <see cref="AppRun.StepsJson"/>) the lines belong to; null before the first step.</summary>
    public Guid? StepId { get; private set; }

    public long SeqFrom { get; private set; }

    public long SeqTo { get; private set; }

    public string Content { get; private set; } = null!;

    public DateTime CreatedAt { get; private set; }
}
