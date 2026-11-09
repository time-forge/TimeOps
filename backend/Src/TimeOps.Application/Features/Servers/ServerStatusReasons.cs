namespace TimeOps.Application.Features.Servers;

/// <summary>Texts of <c>servers.status_reason</c> (shown in the UI next to the status).</summary>
public static class ServerStatusReasons
{
    public static string UnsupportedDistribution(string os) =>
        $"{os} is not supported by the built-in profiles (Ubuntu, Debian); monitoring works, provisioning will not.";

    public static string MetricsUnreadable(string detail) => $"Metrics could not be read: {detail}";

    public static string HostKeyChanged(string presentedFingerprint) =>
        $"Host key changed to {presentedFingerprint}. Edit the server, enter its credential and trust the new key to resume monitoring.";

    /// <summary>Unexpected failure while sampling; details only in the log.</summary>
    public const string SampleFailed = "Monitoring could not read this server. See the Api log for details.";
}
