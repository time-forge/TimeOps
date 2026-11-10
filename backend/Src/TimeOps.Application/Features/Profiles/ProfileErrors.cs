using TimeOps.Application.Common;

namespace TimeOps.Application.Features.Profiles;

public static class ProfileErrors
{
    public static class Codes
    {
        public const string NotFound = "PROFILE_NOT_FOUND";
        public const string NameTaken = "PROFILE_NAME_TAKEN";
        public const string Invalid = "PROFILE_INVALID";
        public const string TemplateNotFound = "PROFILE_TEMPLATE_NOT_FOUND";
    }

    /// <summary>Field the YAML errors are attached to (the editor).</summary>
    public const string YamlField = "yaml";

    private const int BadRequest = 400;

    public static AppError NotFound(Guid profileId) =>
        AppError.NotFound(Codes.NotFound, $"Profile '{profileId}' was not found.");

    public static AppError NameTaken(string name) =>
        AppError.Conflict(Codes.NameTaken, $"A profile named '{name}' already exists in this workspace.");

    public static AppError TemplateNotFound(string name) =>
        AppError.NotFound(Codes.TemplateNotFound, $"Template '{name}' was not found.");

    /// <summary>The parser's message (file, path, line); shown under the editor.</summary>
    public static AppError Invalid(string message) =>
        AppError.WithDetails(BadRequest, Codes.Invalid, message, new Dictionary<string, string[]> { [YamlField] = [message] });
}
