namespace TimeOps.Application.Features.Apps;

/// <summary>
/// Why an apply stopped at its plan: each kind of conflict with what to do about it. Unowned objects can be adopted;
/// objects of another application never are, so the advice depends on whether that application still exists.
/// </summary>
public static class AppConflictMessages
{
    private const string Stopped = "The plan found conflicts; nothing was applied.";
    private const string Unowned =
        "{0} without a TimeOps owner: enable \"adopt existing objects\" to take them over, or remove them.";
    private const string OwnedByLive =
        "{0} to {1}: two applications cannot manage the same object. Uninstall or forget that application first, or name this one so its objects do not collide.";
    private const string OwnedByMissing =
        "{0} the label of an application that no longer exists in this workspace (a reset database, a forgotten application, or the same cluster in another workspace). Remove their timeops.io/app label, then enable \"adopt existing objects\", or delete them. Never delete a CustomResourceDefinition that still has resources: they are deleted with it.";
    private const string ApplicationLabel = "application ";
    private const string ApplicationsLabel = "applications ";
    private const string NameSeparator = ", ";
    private const char Space = ' ';
    private const string Exists = "exists", Exist = "exist", Belongs = "belongs", Belong = "belong", Carries = "carries", Carry = "carry";

    /// <param name="unowned">Conflicting objects no application owns.</param>
    /// <param name="liveOwners">Conflicting objects per existing owner name.</param>
    /// <param name="missingOwned">Conflicting objects whose owner is not an application of the workspace.</param>
    public static string Describe(int unowned, IReadOnlyDictionary<string, int> liveOwners, int missingOwned)
    {
        var parts = new List<string> { Stopped };
        if (unowned > 0) parts.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, Unowned, Objects(unowned, Exists, Exist)));
        if (liveOwners.Count > 0)
        {
            var names = string.Join(NameSeparator, liveOwners.Keys.Order(StringComparer.Ordinal));
            parts.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, OwnedByLive, Objects(liveOwners.Values.Sum(), Belongs, Belong),
                (liveOwners.Count == 1 ? ApplicationLabel : ApplicationsLabel) + names));
        }
        if (missingOwned > 0) parts.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, OwnedByMissing, Objects(missingOwned, Carries, Carry)));
        return string.Join(Space, parts);
    }

    /// <summary>"1 object exists" / "3 objects exist".</summary>
    private static string Objects(int count, string singularVerb, string pluralVerb) =>
        count == 1 ? $"1 object {singularVerb}" : $"{count} objects {pluralVerb}";
}
