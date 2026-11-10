using FluentResults;
using TimeOps.Contracts.Profiles;
using TimeOps.Domains.Entities;
using TimeOps.Provisioning.Profiles;

namespace TimeOps.Application.Features.Profiles;

/// <summary>Parses user YAML with the engine's strict parser (shared by profiles and runs).</summary>
public static class ProfileYaml
{
    /// <summary>Name used in parser messages for YAML that does not come from a file.</summary>
    public const string Source = "profile.yaml";

    public static Result<Profile> Parse(string yaml)
    {
        try
        {
            return ProfileParser.Parse(yaml, Source);
        }
        catch (ProfileFormatException error)
        {
            return ProfileErrors.Invalid(error.Message);
        }
    }

    public static ProfileValidationResponse Validate(string yaml)
    {
        if (yaml.Length > ProvisionProfile.YamlMaxLength)
            return new ProfileValidationResponse(false, $"The YAML is longer than {ProvisionProfile.YamlMaxLength} characters.", null, null, [], []);
        try
        {
            var profile = ProfileParser.Parse(yaml, Source);
            return new ProfileValidationResponse(true, null, null, profile.Name, profile.ToInputs(), profile.ToStepNames());
        }
        catch (ProfileFormatException error)
        {
            return new ProfileValidationResponse(false, error.Message, error.Line, null, [], []);
        }
    }
}
