using TimeOps.Application.Common;

namespace TimeOps.Application.Features.ClusterResources;

/// <summary>Errors of the cluster resource pages (connection failures use <c>ClusterErrors</c>: 502).</summary>
public static class ClusterResourceErrors
{
    public static class Codes
    {
        public const string KindUnknown = "CLUSTER_RESOURCE_KIND_UNKNOWN";
        public const string NotFound = "CLUSTER_RESOURCE_NOT_FOUND";
        public const string Conflict = "CLUSTER_RESOURCE_CONFLICT";
        public const string Invalid = "CLUSTER_RESOURCE_INVALID";
        public const string ReadOnly = "CLUSTER_RESOURCE_READ_ONLY";
        public const string ActionUnsupported = "CLUSTER_RESOURCE_ACTION_UNSUPPORTED";
        public const string NamespaceRequired = "CLUSTER_RESOURCE_NAMESPACE_REQUIRED";
        public const string Forbidden = "CLUSTER_RESOURCE_FORBIDDEN";
        public const string Recreated = "CLUSTER_RESOURCE_RECREATED";
    }

    public static AppError KindUnknown(string kind) =>
        AppError.NotFound(Codes.KindUnknown, $"'{kind}' is not a kind TimeOps shows.");

    public static AppError NotFound(string kind, string? ns, string name) =>
        AppError.NotFound(Codes.NotFound, ns is null ? $"{kind} '{name}' was not found." : $"{kind} '{ns}/{name}' was not found.");

    public static AppError Conflict(string kind, string name) =>
        AppError.Conflict(Codes.Conflict, $"{kind} '{name}' changed since you opened it. Reload it and apply your edit again.");

    /// <summary>The engine's or the API server's message (names fields, never values).</summary>
    public static AppError Invalid(string reason) => AppError.BadRequest(Codes.Invalid, reason);

    public static AppError ReadOnly(string kind) =>
        AppError.Forbidden(Codes.ReadOnly, kind == Kubernetes.Resources.ResourceKinds.Secret.Kind
            ? "Secret values are not shown or edited in TimeOps yet. Delete the Secret or change it with kubectl."
            : $"{kind} objects cannot be changed from TimeOps.");

    public static AppError ActionUnsupported(string kind, string action) =>
        AppError.BadRequest(Codes.ActionUnsupported, $"{kind} objects cannot be {action}.");

    public static AppError NamespaceRequired(string kind) =>
        AppError.BadRequest(Codes.NamespaceRequired, $"{kind} objects live in a namespace: pass ?namespace=.");

    /// <summary>The object under that name is another one now (deleted and recreated, e.g. a StatefulSet pod).</summary>
    public static AppError Recreated(string kind, string name) =>
        AppError.Conflict(Codes.Recreated, $"{kind} '{name}' was recreated since you selected it. Nothing was deleted; reload and select it again.");

    /// <summary>The cluster's RBAC refused the request (imported clusters with a limited token).</summary>
    public static AppError Forbidden(string reason) => AppError.Forbidden(Codes.Forbidden, reason);
}
