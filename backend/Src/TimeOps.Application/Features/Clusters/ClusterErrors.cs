using TimeOps.Application.Common;

namespace TimeOps.Application.Features.Clusters;

public static class ClusterErrors
{
    public static class Codes
    {
        public const string NotFound = "CLUSTER_NOT_FOUND";
        public const string NameTaken = "CLUSTER_NAME_TAKEN";
        public const string ServerNotReady = "CLUSTER_SERVER_NOT_READY";
        public const string ServerNotK3s = "CLUSTER_SERVER_NOT_K3S";
        public const string ServerInUse = "CLUSTER_SERVER_IN_USE";
        public const string Unreachable = "CLUSTER_UNREACHABLE";
        public const string KubeconfigUnreadable = "CLUSTER_KUBECONFIG_UNREADABLE";
        public const string HasApplications = "CLUSTER_HAS_APPLICATIONS";
        public const string UsedByVariableGroup = "CLUSTER_USED_BY_VARIABLE_GROUP";
        public const string KubeconfigInvalid = "CLUSTER_KUBECONFIG_INVALID";
        public const string ApiServerRequired = "CLUSTER_API_SERVER_REQUIRED";
        public const string NotImported = "CLUSTER_NOT_IMPORTED";
        public const string NotFromServer = "CLUSTER_NOT_FROM_SERVER";
    }

    private const int BadGateway = 502;

    public static AppError NotFound(Guid clusterId) =>
        AppError.NotFound(Codes.NotFound, $"Cluster '{clusterId}' was not found.");

    public static AppError NameTaken(string name) =>
        AppError.Conflict(Codes.NameTaken, $"A cluster named '{name}' already exists in this workspace.");

    public static AppError ServerNotReady(string server) =>
        AppError.BadRequest(Codes.ServerNotReady, $"Server '{server}' is not ready. Test its connection first.");

    public static AppError ServerNotK3s(string server) =>
        AppError.BadRequest(Codes.ServerNotK3s, $"k3s was not found on server '{server}'. Install it (k3s profile) and refresh the server's facts.");

    public static AppError ServerInUse(string server) =>
        AppError.Conflict(Codes.ServerInUse, $"Server '{server}' is already a node of a cluster.");

    /// <summary>SSH or API failure; the message comes from the connector (no secrets).</summary>
    public static AppError Unreachable(string reason) =>
        AppError.WithStatus(BadGateway, Codes.Unreachable, reason);

    /// <summary>The reason says what failed (with the passwordless-sudo hint when sudo was used).</summary>
    public static AppError KubeconfigUnreadable(string reason) =>
        AppError.WithStatus(BadGateway, Codes.KubeconfigUnreadable, reason);

    public static AppError HasApplications(string name) =>
        AppError.Conflict(Codes.HasApplications, $"Cluster '{name}' still has applications. Uninstall or forget them first.");

    /// <summary>A scope names the cluster: deleting it would widen the group's scope (a group limited to it would become usable anywhere).</summary>
    public static AppError UsedByVariableGroup(string name, IEnumerable<string> groups) =>
        AppError.Conflict(Codes.UsedByVariableGroup,
            $"Cluster '{name}' is named in the scopes of variable group(s) {string.Join(", ", groups)}. Change those scopes first.");

    /// <summary>The inspector's message (never quotes the kubeconfig).</summary>
    public static AppError KubeconfigInvalid(string reason) => AppError.BadRequest(Codes.KubeconfigInvalid, reason);

    public static AppError ApiServerRequired(string server) =>
        AppError.BadRequest(Codes.ApiServerRequired,
            $"The kubeconfig's server is {server}, which is this machine for TimeOps. Enter the API address TimeOps can reach, e.g. https://<server-ip>:6443.");

    public static AppError NotImported(string name) =>
        AppError.BadRequest(Codes.NotImported, $"Cluster '{name}' was created from a server: TimeOps reads its kubeconfig over SSH. Use Refresh credentials instead.");

    public static AppError NotFromServer(string name) =>
        AppError.BadRequest(Codes.NotFromServer, $"Cluster '{name}' was imported from a kubeconfig: replace its kubeconfig instead.");
}
