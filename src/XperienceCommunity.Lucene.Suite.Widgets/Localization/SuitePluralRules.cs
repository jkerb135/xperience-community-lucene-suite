using System.Globalization;

namespace XperienceCommunity.Lucene.Suite.Widgets.Localization;

/// <summary>A CLDR plural category; its name is the suffix of a plural string key.</summary>
internal enum SuitePluralCategory
{
    /// <summary>CLDR "zero".</summary>
    Zero,

    /// <summary>CLDR "one".</summary>
    One,

    /// <summary>CLDR "two".</summary>
    Two,

    /// <summary>CLDR "few".</summary>
    Few,

    /// <summary>CLDR "many".</summary>
    Many,

    /// <summary>CLDR "other", which every language has and every resource set must carry.</summary>
    Other,
}

/// <summary>Picks the CLDR plural category of a count in a culture, from the rules generated into SuitePluralRules.g.cs.</summary>
internal static partial class SuitePluralRules
{
    /// <summary>The plural category of <paramref name="count"/> in <paramref name="culture"/>.</summary>
    /// <param name="culture">The culture; one CLDR does not list uses its nearest listed parent, and Other when none is listed.</param>
    /// <param name="count">The count; non-negative.</param>
    /// <returns>The category.</returns>
    public static SuitePluralCategory Category(CultureInfo culture, long count) =>
        Rule(culture) is { } rule ? Evaluate(rule, count) : SuitePluralCategory.Other;

    /// <summary>The categories counts can take in <paramref name="culture"/>, Other last.</summary>
    /// <param name="culture">The culture, looked up as in <see cref="Category"/>.</param>
    /// <returns>The categories; only Other for a culture without rules.</returns>
    public static IReadOnlyList<SuitePluralCategory> Categories(CultureInfo culture) =>
        Rule(culture) is { } rule ? RuleCategories[rule] : [SuitePluralCategory.Other];

    /// <summary>The rule of <paramref name="culture"/> or its nearest parent that CLDR lists.</summary>
    /// <param name="culture">The culture.</param>
    /// <returns>The rule, or null when neither the culture nor a parent is listed.</returns>
    private static int? Rule(CultureInfo culture)
    {
        for (var current = culture; !string.IsNullOrEmpty(current.Name); current = current.Parent)
        {
            if (LocaleRules.TryGetValue(current.Name, out int rule))
            {
                return rule;
            }
        }

        return null;
    }
}
