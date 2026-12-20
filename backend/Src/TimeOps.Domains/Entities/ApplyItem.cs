using TimeOps.Domains.Share;

namespace TimeOps.Domains.Entities;

public enum SecretApplyStatus
{
    /// <summary>Waiting for its cluster to be free (applications on one cluster apply one after another).</summary>
    Pending,
    /// <summary>Its application run was started (<see cref="SecretApplyItem.RunId"/>).</summary>
    Started,
    /// <summary>Not started, with a reason (e.g. the application was deleted meanwhile).</summary>
    Skipped,
}

/// <summary>
/// One application to re-apply after a secret's or a variable's value changed (exactly one of the two): its last successful apply snapshot runs again with the
/// new values. Items of one cluster start in <see cref="Order"/>, each when the cluster has no active run.
/// </summary>
public sealed class SecretApplyItem : AggregateRoot
{
    public const int ReasonMaxLength = 500;

    public SecretApplyItem(Guid workspaceId, Guid secretId, Guid appId, Guid clusterId, Guid fromRunId, int order, string createdBy, DateTime now)
        : base(createdBy, now)
    {
        WorkspaceId = workspaceId;
        SecretId = secretId;
        AppId = appId;
        ClusterId = clusterId;
        FromRunId = fromRunId;
        Order = order;
        Status = SecretApplyStatus.Pending;
    }

    /// <summary>As the constructor, for a changed variable.</summary>
    public static SecretApplyItem ForVariable(Guid workspaceId, Guid variableId, Guid appId, Guid clusterId, Guid fromRunId, int order,
        string createdBy, DateTime now) =>
        new(workspaceId, Guid.Empty, appId, clusterId, fromRunId, order, createdBy, now) { SecretId = null, VariableId = variableId };

    private SecretApplyItem()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid? SecretId { get; private set; }

    public Guid? VariableId { get; private set; }

    public Guid AppId { get; private set; }

    public Guid ClusterId { get; private set; }

    /// <summary>The application's last successful apply run, whose snapshot is applied again.</summary>
    public Guid FromRunId { get; private set; }

    public int Order { get; private set; }

    public SecretApplyStatus Status { get; private set; }

    public Guid? RunId { get; private set; }

    public string? Reason { get; private set; }

    public void Started(Guid runId)
    {
        Status = SecretApplyStatus.Started;
        RunId = runId;
    }

    public void Skip(string reason)
    {
        Status = SecretApplyStatus.Skipped;
        Reason = reason.Length > ReasonMaxLength ? reason[..ReasonMaxLength] : reason;
    }
}
