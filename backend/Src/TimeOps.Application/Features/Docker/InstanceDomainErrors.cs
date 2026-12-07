using TimeOps.Application.Common;

namespace TimeOps.Application.Features.Docker;

public static class InstanceDomainErrors
{
    public static class Codes
    {
        public const string ClusterUnsupported = "INSTANCE_DOMAIN_CLUSTER_UNSUPPORTED";
        public const string NoProxy = "INSTANCE_DOMAIN_NO_PROXY";
        public const string NotHere = "INSTANCE_DOMAIN_NOT_HERE";
        public const string NotFound = "INSTANCE_DOMAIN_NOT_FOUND";
    }

    public static AppError ClusterUnsupported =>
        AppError.BadRequest(Codes.ClusterUnsupported, "A cluster cannot serve the instance domain yet: choose a Docker host with a proxy.");

    public static AppError NoProxy(string host) =>
        AppError.Conflict(Codes.NoProxy, $"Docker host '{host}' has no proxy. Install it on Docker hosts, then try again.");

    public static AppError NotHere(string host) =>
        AppError.Conflict(Codes.NotHere,
            $"TimeOps does not run on Docker host '{host}' (no running container of the compose project '{InstanceDomain.AppName}'). " +
            "Choose the host TimeOps runs on; an install from before the compose project needs install.sh run again.");

    public static AppError NotFound =>
        AppError.NotFound(Codes.NotFound, "TimeOps has no instance domain in this workspace.");
}
