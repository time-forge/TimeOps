using FluentResults;
using TimeOps.Application.Common;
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
            var profile = ProfileParser.Parse(yaml, Source);
            return DisplayProblem(profile) is { } problem ? ProfileErrors.Invalid(problem) : profile;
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
            if (DisplayProblem(profile) is { } problem) return new ProfileValidationResponse(false, problem, null, null, [], []);
            return new ProfileValidationResponse(true, null, null, profile.Name, profile.ToInputs(), profile.ToStepNames());
        }
        catch (ProfileFormatException error)
        {
            return new ProfileValidationResponse(false, error.Message, error.Line, null, [], []);
        }
    }

    /// <summary>
    /// The texts of a profile people read in lists and runs (name, description, step names) follow the display-text rule
    /// (docs/security.md SEC-54): a YAML double-quoted scalar can hold <c>\u202E</c> or <c>\0</c>. Null when they do.
    /// </summary>
    private static string? DisplayProblem(Profile profile)
    {
        if (!DisplayTextValidationExtensions.IsSafeName(profile.Name)) return $"metadata.name: {DisplayTextValidationExtensions.NameMessage}";
        if (!DisplayTextValidationExtensions.IsSafeDescription(profile.Description)) return $"metadata.description: {DisplayTextValidationExtensions.DescriptionMessage}";
        return profile.Steps.FirstOrDefault(s => !DisplayTextValidationExtensions.IsSafeName(s.Name)) is { } step
            ? $"Step '{step.Key}': {DisplayTextValidationExtensions.NameMessage}"
            : null;
    }
}
