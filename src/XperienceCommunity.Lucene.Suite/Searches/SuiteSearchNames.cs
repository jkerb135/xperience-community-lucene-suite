using System.Text.RegularExpressions;

using CMS.DataEngine;

using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.Searches;

/// <summary>The names of the searches declared in code, which stored searches cannot take; empty unless the widgets package fills it.</summary>
/// <param name="names">The declared names.</param>
internal sealed class SuiteCodeSearchNames(IEnumerable<string> names)
{
    /// <summary>No search declared in code.</summary>
    public static SuiteCodeSearchNames None { get; } = new([]);

    /// <summary>The declared names, matched ignoring case.</summary>
    public IReadOnlySet<string> Names { get; } = names.ToHashSet(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Checks the name of a search stored in the admin: the naming rule, the names declared in code and the other stored searches.</summary>
/// <param name="code">The names declared in code.</param>
/// <param name="stored">The stored searches.</param>
internal sealed partial class SuiteSearchNameCheck(SuiteCodeSearchNames code, IInfoProvider<SearchDefinitionInfo> stored)
{
    /// <summary>Whether a name follows the rule for stored searches: 1–100 characters; letters, digits, '-', '_' and single spaces between words; starts with a letter.</summary>
    /// <param name="name">The name.</param>
    /// <returns>True when it follows the rule.</returns>
    public static bool IsValid(string? name) => name is not null && NamePattern().IsMatch(name);

    /// <summary>What is wrong with a stored search's name. Reads every stored name and compares ignoring case, whatever the database collation.</summary>
    /// <param name="name">The proposed name.</param>
    /// <param name="searchDefinitionId">The ID of the search being saved, which may keep its own name; 0 for a new search.</param>
    /// <returns>The problem at path <c>name</c>; null when the name may be saved.</returns>
    public RuleError? Check(string? name, int searchDefinitionId)
    {
        if (!IsValid(name))
        {
            return new("name", $"Must be 1–{SearchDefinitionInfo.SearchNameMaxLength} characters: letters, digits, spaces, '-' and '_', starting with a letter; no double or trailing spaces.");
        }

        if (code.Names.Contains(name!))
        {
            return new("name", $"The site's code already defines a search named \"{name}\". Choose another name.");
        }

        bool taken = stored.Get()
            .Columns(nameof(SearchDefinitionInfo.SearchDefinitionID), nameof(SearchDefinitionInfo.SearchName))
            .GetEnumerableTypedResult()
            .Any(other => other.SearchDefinitionID != searchDefinitionId && string.Equals(other.SearchName, name, StringComparison.OrdinalIgnoreCase));
        return taken ? new("name", $"Another search is already named \"{name}\".") : null;
    }

    /// <summary>The naming rule for stored searches; <c>\z</c> rather than <c>$</c>, which would accept a trailing line break.</summary>
    [GeneratedRegex(@"^(?=.{1,100}\z)[A-Za-z][A-Za-z0-9_-]*(?: [A-Za-z0-9_-]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();
}
