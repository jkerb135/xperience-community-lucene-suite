using Kentico.Xperience.Admin.Base;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Admin.Resources;

namespace XperienceCommunity.Lucene.Suite.Admin.AbTesting;

/// <summary>
/// The permissions beyond Manage A/B tests that a test's variant changes need, as editing them directly would: Manage index settings for a
/// setting or a ranking method, Manage rules for rules turned off or on. Saving, starting and applying a test check the same.
/// </summary>
internal static class TestChangePermissions
{
    /// <summary>The permissions the variants' changes need that the user lacks.</summary>
    /// <param name="changes">The variants' changes JSON; unreadable changes need nothing here (the test's checks refuse them).</param>
    /// <param name="evaluator">Evaluates the user's permissions.</param>
    /// <returns>Manage index settings, then Manage rules, each when needed and not granted; empty when the user may make the changes.</returns>
    public static async Task<IReadOnlyList<string>> Missing(IEnumerable<string?> changes, IUIPermissionEvaluator evaluator)
    {
        var parsed = changes.Select(json => TestVariantChanges.Parse(json, "changes").Changes).OfType<TestVariantChanges>().ToList();
        var missing = new List<string>();
        if (parsed.Any(change => change.ChangesSettings) && !(await evaluator.Evaluate(SiteSearchPermissions.MANAGE_INDEX_SETTINGS)).Succeeded)
        {
            missing.Add(SiteSearchPermissions.MANAGE_INDEX_SETTINGS);
        }

        if (parsed.Any(change => change.ChangesRules) && !(await evaluator.Evaluate(SiteSearchPermissions.MANAGE_RULES)).Succeeded)
        {
            missing.Add(SiteSearchPermissions.MANAGE_RULES);
        }

        return missing;
    }

    /// <summary>The missing permissions by the names editors see them under in Site search's role settings.</summary>
    /// <param name="missing">Permissions from <see cref="Missing"/>.</param>
    /// <returns>The names, joined by commas.</returns>
    public static string Names(IReadOnlyList<string> missing) => string.Join(", ", missing.Select(permission => LuceneSuiteAdminResources.Get(
        permission == SiteSearchPermissions.MANAGE_RULES ? "lucenesuite.admin.permission.managerules" : "lucenesuite.admin.permission.manageindexsettings")));
}
