using System.Net;
using System.Net.Sockets;
using FluentValidation;
using TimeOps.Contracts.Docker;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Docker.Validators;

/// <summary>Shape only; the hostname's format is the <see cref="Hostname"/> value object's (DOMAIN_INVALID), the rest is the service's.</summary>
public sealed class SaveDockerDomainRequestValidator : AbstractValidator<SaveDockerDomainRequest>
{
    private const string PathMessage = "The path starts with '/' and holds no '..', query (?) or fragment (#).";
    private const string StripMessage = "Strip path needs a path other than '/'.";
    private const string HstsMessage = "HSTS needs HTTPS.";
    private const string ServicePattern = "^[a-zA-Z0-9][a-zA-Z0-9_.-]*$";
    private const string ServiceMessage = "A compose service name: letters, digits, '_', '.' and '-'.";

    public SaveDockerDomainRequestValidator()
    {
        RuleFor(x => x.Hostname).NotEmpty().MaximumLength(Hostname.MaxLength * 2);
        RuleFor(x => x.Path).Must(DockerAppDomain.IsValidPath).When(x => x.Path is not null).WithMessage(PathMessage);
        RuleFor(x => x.StripPath).Must(s => s != true).When(x => x.Path is null or DockerAppDomain.RootPath).WithMessage(StripMessage);
        RuleFor(x => x.Service).NotEmpty().MaximumLength(DockerAppDomain.ServiceMaxLength)
            .Matches(ServicePattern).WithMessage(ServiceMessage);
        RuleFor(x => x.Port).InclusiveBetween(DockerAppDomain.MinPort, DockerAppDomain.MaxPort);
        RuleFor(x => x.Hsts).Must(h => h != true).When(x => x.Https == false).WithMessage(HstsMessage);
    }
}

public sealed class InstallDockerProxyRequestValidator : AbstractValidator<InstallDockerProxyRequest>
{
    public const int EmailMaxLength = 254;

    public InstallDockerProxyRequestValidator()
    {
        RuleFor(x => x.AcmeEmail).MaximumLength(EmailMaxLength).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.AcmeEmail));
    }
}

public sealed class SetDockerProxyCaRequestValidator : AbstractValidator<SetDockerProxyCaRequest>
{
    public SetDockerProxyCaRequestValidator() => RuleFor(x => x.Staging).NotNull();
}

public sealed class SetDockerHostAddressesRequestValidator : AbstractValidator<SetDockerHostAddressesRequest>
{
    private const string Ipv4Message = "Not an IPv4 address.";
    private const string Ipv6Message = "Not an IPv6 address.";

    public SetDockerHostAddressesRequestValidator()
    {
        RuleFor(x => x.PublicIpv4).Must(v => IsAddress(v, AddressFamily.InterNetwork)).When(x => !string.IsNullOrWhiteSpace(x.PublicIpv4))
            .WithMessage(Ipv4Message);
        RuleFor(x => x.PublicIpv6).Must(v => IsAddress(v, AddressFamily.InterNetworkV6)).When(x => !string.IsNullOrWhiteSpace(x.PublicIpv6))
            .WithMessage(Ipv6Message);
    }

    private static bool IsAddress(string? value, AddressFamily family) =>
        IPAddress.TryParse(value!.Trim(), out var ip) && ip.AddressFamily == family;
}
