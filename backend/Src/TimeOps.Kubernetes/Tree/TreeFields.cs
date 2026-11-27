namespace TimeOps.Kubernetes.Tree;

/// <summary>Field names of live objects read for an application's tree (health and display fields).</summary>
public static class TreeFields
{
    public const string ApiVersion = "apiVersion";
    public const string Kind = "kind";
    public const string Spec = "spec";
    public const string Status = "status";
    public const string Uid = "uid";
    public const string CreationTimestamp = "creationTimestamp";
    public const string OwnerReferences = "ownerReferences";
    public const string Replicas = "replicas";
    public const string ReadyReplicas = "readyReplicas";
    public const string Instances = "instances";
    public const string ReadyInstances = "readyInstances";
    public const string NumberReady = "numberReady";
    public const string DesiredNumberScheduled = "desiredNumberScheduled";
    public const string Paused = "paused";
    public const string Suspend = "suspend";
    public const string Type = "type";
    public const string LoadBalancer = "loadBalancer";
    public const string Ingress = "ingress";
    public const string Phase = "phase";
    public const string Reason = "reason";
    public const string Template = "template";
    public const string Containers = "containers";
    public const string InitContainers = "initContainers";
    public const string ContainerStatuses = "containerStatuses";
    public const string InitContainerStatuses = "initContainerStatuses";
    public const string State = "state";
    public const string Waiting = "waiting";
    public const string Ready = "ready";
    public const string RestartCount = "restartCount";
    public const string Image = "image";
    public const string Ports = "ports";
    public const string Port = "port";
    public const string NodePort = "nodePort";
    public const string Protocol = "protocol";
    public const string RevisionAnnotation = "deployment.kubernetes.io/revision";
}
