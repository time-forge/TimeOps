using Renci.SshNet;

namespace TimeOps.Provisioning.Ssh;

/// <summary>
/// The algorithms TimeOps accepts on an SSH connection (docs/security.md SEC-106). SSH.NET also offers SHA-1 key exchanges
/// and signatures, CBC and 3DES ciphers and SHA-1 MACs by default; a server that offers only those is refused. RSA keys,
/// the server's and the user's, need at least <see cref="MinRsaBits"/> bits.
/// </summary>
internal static class SshAlgorithms
{
    /// <summary>NIST SP 800-57: RSA keys shorter than 2048 bits are not acceptable.</summary>
    public const int MinRsaBits = 2048;

    private const string RsaMarker = "rsa";

    private static readonly string[] WeakKeyExchanges =
        ["diffie-hellman-group1-sha1", "diffie-hellman-group14-sha1", "diffie-hellman-group-exchange-sha1"];

    private static readonly string[] WeakCiphers = ["aes128-cbc", "aes192-cbc", "aes256-cbc", "3des-cbc"];

    private static readonly string[] WeakMacs = ["hmac-sha1", "hmac-sha1-etm@openssh.com"];

    /// <summary>RSA signatures with SHA-1; RSA keys stay usable through <c>rsa-sha2-256</c> / <c>rsa-sha2-512</c>.</summary>
    private static readonly string[] WeakHostKeyAlgorithms = ["ssh-rsa", "ssh-rsa-cert-v01@openssh.com"];

    /// <summary>Removes the weak algorithms from what the connection offers; call it before connecting.</summary>
    public static void Restrict(ConnectionInfo info)
    {
        foreach (var name in WeakKeyExchanges) info.KeyExchangeAlgorithms.Remove(name);
        foreach (var name in WeakCiphers) info.Encryptions.Remove(name);
        foreach (var name in WeakMacs) info.HmacAlgorithms.Remove(name);
        foreach (var name in WeakHostKeyAlgorithms) info.HostKeyAlgorithms.Remove(name);
    }

    /// <summary>True for an RSA key (any of its signature names) shorter than <see cref="MinRsaBits"/>.</summary>
    public static bool IsTooShort(string keyAlgorithmName, int bits) =>
        keyAlgorithmName.Contains(RsaMarker, StringComparison.Ordinal) && bits < MinRsaBits;
}
