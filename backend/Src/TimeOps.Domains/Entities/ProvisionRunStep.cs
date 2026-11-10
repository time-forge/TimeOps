using TimeOps.EfCore.Extensions.Entities;

namespace TimeOps.Domains.Entities;

/// <summary>One step of a run; inserted as "running" when it starts, updated when it ends.</summary>
public sealed class ProvisionRunStep : Entity<Guid>
{
    public const int StepKeyMaxLength = 100;
    public const int NameMaxLength = 200;
    public const int StatusMaxLength = 20;
    public const int MessageMaxLength = 4000;

    public ProvisionRunStep(Guid workspaceId, Guid runId, int sequence, string stepKey, string name, DateTime now)
        : base(Guid.CreateVersion7())
    {
        WorkspaceId = workspaceId;
        RunId = runId;
        Sequence = sequence;
        StepKey = stepKey.Length > StepKeyMaxLength ? stepKey[..StepKeyMaxLength] : stepKey;
        Name = name.Length > NameMaxLength ? name[..NameMaxLength] : name;
        Status = StepStatuses.Running;
        StartedAt = now;
    }

    private ProvisionRunStep()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid RunId { get; private set; }

    public int Sequence { get; private set; }

    public string StepKey { get; private set; } = null!;

    public string Name { get; private set; } = null!;

    public string Status { get; private set; } = null!;

    /// <summary>Short result or error, already masked. Full output is in the logs.</summary>
    public string? Message { get; private set; }

    public DateTime StartedAt { get; private set; }

    public DateTime? FinishedAt { get; private set; }

    public int? DurationMs { get; private set; }

    public void Finish(string status, string? message, int durationMs, DateTime now)
    {
        Status = status;
        Message = message is null ? null : message.Length > MessageMaxLength ? message[..MessageMaxLength] : message;
        DurationMs = durationMs;
        FinishedAt = now;
    }
}
