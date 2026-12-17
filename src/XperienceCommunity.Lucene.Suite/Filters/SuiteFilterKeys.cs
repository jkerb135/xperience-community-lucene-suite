using System.Text.RegularExpressions;

namespace XperienceCommunity.Lucene.Suite.Filters;

/// <summary>The URL-key rule every filter name follows, shared by code declarations and searches stored in the admin.</summary>
internal static partial class SuiteFilterKeys
{
    /// <summary>URL keys the Suite's page search already uses.</summary>
    private static readonly HashSet<string> ReservedNames = ["q", "page", "sid", "seq", "dym", "sr", "submit", "lang"];

    /// <summary>What is wrong with a filter name on its own; uniqueness is the caller's check.</summary>
    /// <param name="name">The proposed URL key.</param>
    /// <returns>The problem, starting in lower case so it can follow the name; null when the name is valid.</returns>
    public static string? Problem(string? name) =>
        name is null || !NamePattern().IsMatch(name)
            ? "filter names are lowercase letters, digits and hyphens, start with a letter and have at most 40 characters."
            : ReservedNames.Contains(name) ? "the name is used by the Suite's page search; choose another." : null;

    /// <summary>The URL-key rule for filter names.</summary>
    [GeneratedRegex("^[a-z][a-z0-9-]{0,39}$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();
}
