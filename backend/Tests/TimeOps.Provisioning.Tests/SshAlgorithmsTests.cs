using Renci.SshNet;
using TimeOps.Provisioning.Ssh;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Provisioning.Tests;

/// <summary>
/// The algorithms TimeOps offers when it opens an SSH connection: SSH.NET also offers SHA-1, CBC and 3DES by default, which
/// an old or hostile server could pick.
/// </summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class SshAlgorithmsTests
{
    private static ConnectionInfo Restricted()
    {
        var info = new ConnectionInfo("host", "user", new NoneAuthenticationMethod("user"));
        SshAlgorithms.Restrict(info);
        return info;
    }

    [Theory]
    [InlineData("diffie-hellman-group1-sha1")]
    [InlineData("diffie-hellman-group14-sha1")]
    [InlineData("diffie-hellman-group-exchange-sha1")]
    public void Restrict_RemovesSha1KeyExchanges(string name) => Assert.DoesNotContain(name, Restricted().KeyExchangeAlgorithms.Keys);

    [Theory]
    [InlineData("aes128-cbc")]
    [InlineData("aes192-cbc")]
    [InlineData("aes256-cbc")]
    [InlineData("3des-cbc")]
    public void Restrict_RemovesCbcCiphers(string name) => Assert.DoesNotContain(name, Restricted().Encryptions.Keys);

    [Theory]
    [InlineData("hmac-sha1")]
    [InlineData("hmac-sha1-etm@openssh.com")]
    public void Restrict_RemovesSha1Macs(string name) => Assert.DoesNotContain(name, Restricted().HmacAlgorithms.Keys);

    [Theory]
    [InlineData("ssh-rsa")]
    [InlineData("ssh-rsa-cert-v01@openssh.com")]
    public void Restrict_RemovesSha1HostKeySignatures(string name) => Assert.DoesNotContain(name, Restricted().HostKeyAlgorithms.Keys);

    [Fact]
    public void Restrict_LeavesNoSha1CbcOr3DesAnywhere()
    {
        var info = Restricted();
        var names = info.KeyExchangeAlgorithms.Keys.Concat(info.Encryptions.Keys).Concat(info.HmacAlgorithms.Keys).Concat(info.HostKeyAlgorithms.Keys);

        Assert.DoesNotContain(names, n => n.Contains("sha1", StringComparison.Ordinal) || n.Contains("cbc", StringComparison.Ordinal)
            || n is "ssh-rsa" or "ssh-rsa-cert-v01@openssh.com");
    }

    [Fact]
    public void Restrict_KeepsWhatCurrentServersUse()
    {
        var info = Restricted();

        Assert.Contains("curve25519-sha256", info.KeyExchangeAlgorithms.Keys);
        Assert.Contains("diffie-hellman-group14-sha256", info.KeyExchangeAlgorithms.Keys);
        Assert.Contains("chacha20-poly1305@openssh.com", info.Encryptions.Keys);
        Assert.Contains("aes256-gcm@openssh.com", info.Encryptions.Keys);
        Assert.Contains("aes128-ctr", info.Encryptions.Keys);
        Assert.Contains("hmac-sha2-256-etm@openssh.com", info.HmacAlgorithms.Keys);
        Assert.Contains("ssh-ed25519", info.HostKeyAlgorithms.Keys);
        Assert.Contains("ecdsa-sha2-nistp256", info.HostKeyAlgorithms.Keys);
        Assert.Contains("rsa-sha2-512", info.HostKeyAlgorithms.Keys);
        Assert.Contains("rsa-sha2-256", info.HostKeyAlgorithms.Keys);
    }

    [Theory]
    [InlineData("rsa-sha2-512", 1024, true)]
    [InlineData("rsa-sha2-256", 2047, true)]
    [InlineData("rsa-sha2-256-cert-v01@openssh.com", 1024, true)]
    [InlineData("rsa-sha2-512", 2048, false)]
    [InlineData("rsa-sha2-256", 4096, false)]
    [InlineData("ssh-ed25519", 256, false)]
    [InlineData("ecdsa-sha2-nistp256", 256, false)]
    public void IsTooShort_RsaUnder2048Bits(string hostKeyName, int bits, bool tooShort) =>
        Assert.Equal(tooShort, SshAlgorithms.IsTooShort(hostKeyName, bits));
}
