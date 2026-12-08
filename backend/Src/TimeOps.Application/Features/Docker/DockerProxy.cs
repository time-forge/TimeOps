using TimeOps.Application.Common;

namespace TimeOps.Application.Features.Docker;

/// <summary>Fixed names of the Docker host proxy (spec 2026-12-05-docker-domains-design).</summary>
public static class DockerProxy
{
    /// <summary>The system template and the proxy application's (compose project) name.</summary>
    public const string Template = "timeops-proxy";
    public const string Project = Template;
    public const string Service = "traefik";
    /// <summary>Templates of this category are created by TimeOps only (hidden from the template picker).</summary>
    public const string SystemCategory = Templates.TemplateCategories.System;
    /// <summary>Under the proxy project's directory; mounted read-only at <c>/etc/traefik/dynamic</c>.</summary>
    public const string DynamicDirectory = "dynamic";
    public const string SharedFile = "timeops.yaml";
    public const string AppFilePrefix = "app-";
    public const string FileSuffix = ".yaml";
    public const string HttpsRedirectMiddleware = "timeops-https-redirect";
    public const string CertResolver = "letsencrypt";
    public const string HttpEntryPoint = "http";
    public const string HttpsEntryPoint = "https";
    /// <summary>Upstream of a <c>network_mode: host</c> service (the template maps it to the host gateway).</summary>
    public const string HostGateway = "host.docker.internal";

    public const string EmailInput = "email";
    public const string CaServerInput = "ca_server";
    public const string VersionInput = "version";
    public const string ProductionCa = "https://acme-v02.api.letsencrypt.org/directory";
    public const string StagingCa = "https://acme-staging-v02.api.letsencrypt.org/directory";

    public static readonly IReadOnlyList<int> Ports = [80, 443];

    public static string AppFile(string project) => AppFilePrefix + project + FileSuffix;
}

public static class DockerProxyErrors
{
    public static class Codes
    {
        public const string Exists = "DOCKER_PROXY_EXISTS";
        public const string PortsTaken = "DOCKER_PROXY_PORTS_TAKEN";
        public const string InUse = "DOCKER_PROXY_IN_USE";
        public const string Foreign = "DOCKER_PROXY_FOREIGN";
        public const string NotInstalled = "DOCKER_PROXY_NOT_INSTALLED";
        public const string AcmeUnwritable = "DOCKER_PROXY_ACME_UNWRITABLE";
    }

    public static AppError Exists(string host) =>
        AppError.Conflict(Codes.Exists, $"Docker host '{host}' already has a proxy (application '{DockerProxy.Project}').");

    public static AppError Foreign(string host) =>
        AppError.Conflict(Codes.Foreign,
            $"Docker host '{host}' runs a '{DockerProxy.Project}' project TimeOps did not start: TimeOps does not take it over. Remove it from the host, then install again.");

    public static AppError PortsTaken(IEnumerable<string> owners) =>
        AppError.Conflict(Codes.PortsTaken,
            $"Ports 80 / 443 are in use on the host: {string.Join("; ", owners)}. Stop it (TimeOps never takes over a proxy it did not create), then install again.");

    public static AppError NotInstalled(string host) =>
        AppError.NotFound(Codes.NotInstalled, $"Docker host '{host}' has no proxy: install it first.");

    /// <summary>The proxy's certificate store could not be moved aside; <paramref name="reason"/> names the manual fix.</summary>
    public static AppError AcmeUnwritable(string host, string reason) =>
        AppError.Conflict(Codes.AcmeUnwritable, $"Docker host '{host}': {reason}");

    public static AppError InUse(string host) =>
        AppError.Conflict(Codes.InUse, $"Applications of Docker host '{host}' have domains: remove them before deleting the proxy.");
}
