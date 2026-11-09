using Microsoft.AspNetCore.DataProtection;
using TimeOps.Application.Abstractions;

namespace TimeOps.Infra.Security;

/// <summary>
/// <see cref="ISecretProtector"/> over ASP.NET Data Protection (scheme <c>dp1</c>). The purpose chain includes the
/// workspace id and the secret's purpose, so ciphertext only decrypts in the scope it was written for.
/// </summary>
public sealed class DataProtectionSecretProtector(IDataProtectionProvider provider) : ISecretProtector
{
    public const string Scheme = "dp1";
    private const char Separator = ':';
    private const string RootPurpose = "TimeOps.Secrets";

    public string Encrypt(string plaintext, SecretScope scope) =>
        $"{Scheme}{Separator}{Protector(scope).Protect(plaintext)}";

    public string Decrypt(string ciphertext, SecretScope scope)
    {
        var separator = ciphertext.IndexOf(Separator, StringComparison.Ordinal);
        var scheme = separator > 0 ? ciphertext[..separator] : "";
        return scheme switch
        {
            Scheme => Protector(scope).Unprotect(ciphertext[(separator + 1)..]),
            _ => throw new InvalidOperationException($"Unknown secret scheme '{scheme}'."),
        };
    }

    private IDataProtector Protector(SecretScope scope) =>
        provider.CreateProtector(RootPurpose, scope.WorkspaceId.ToString("N"), scope.Purpose);
}
