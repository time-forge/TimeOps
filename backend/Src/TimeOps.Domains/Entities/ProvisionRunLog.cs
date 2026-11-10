using TimeOps.EfCore.Extensions.Entities;

namespace TimeOps.Domains.Entities;

/// <summary>A chunk of a run's log lines (masked), covering sequences <see cref="SeqFrom"/>..<see cref="SeqTo"/>.</summary>
public sealed class ProvisionRunLog : Entity<Guid>
{
    /// <summary>One chunk holds at most this many characters (lines are flushed before reaching it).</summary>
    public const int ContentMaxLength = 131072;

    public ProvisionRunLog(Guid workspaceId, Guid runId, Guid? stepId, long seqFrom, long seqTo, string content, DateTime now)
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

    private ProvisionRunLog()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid RunId { get; private set; }

    public Guid? StepId { get; private set; }

    public long SeqFrom { get; private set; }

    public long SeqTo { get; private set; }

    /// <summary>Lines joined with '\n', in sequence order.</summary>
    public string Content { get; private set; } = null!;

    public DateTime CreatedAt { get; private set; }
}
