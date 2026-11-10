using System.Globalization;

namespace TimeOps.Provisioning.Profiles;

public static class ProfileInputs
{
    /// <summary>Applies defaults and checks required/declared/typed inputs; throws <see cref="ProfileInputException"/>.</summary>
    public static IReadOnlyDictionary<string, string> Resolve(Profile profile, IReadOnlyDictionary<string, string> provided)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var name in provided.Keys.Where(k => profile.Inputs.All(i => i.Name != k)))
            errors[name] = "is not an input of this profile";

        foreach (var input in profile.Inputs)
        {
            var value = provided.TryGetValue(input.Name, out var given) && given.Length > 0 ? given : input.Default;
            if (value is null)
            {
                if (input.Required) errors[input.Name] = "is required";
                continue;
            }
            if (TypeError(input.Type, value) is { } problem) errors[input.Name] = problem;
            else values[input.Name] = value;
        }

        if (errors.Count > 0) throw new ProfileInputException(errors);
        return values;
    }

    /// <summary>Null when <paramref name="value"/> fits <paramref name="type"/>.</summary>
    public static string? TypeError(string type, string value) => type switch
    {
        ProfileInputTypes.Int when !int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) => "must be a whole number",
        ProfileInputTypes.Bool when value is not ("true" or "false") => "must be true or false",
        _ => null,
    };
}
