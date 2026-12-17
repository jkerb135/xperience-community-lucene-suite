using System.Globalization;

using Microsoft.AspNetCore.Html;

using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

namespace XperienceCommunity.Lucene.Suite.Widgets.Components;

/// <summary>
/// Model of a filter template, <c>LuceneSuite/Filters/{filter type class name}</c>: one declared filter of a declared search as it ran for the
/// request. A site writes a template for its own filter type at that path, or overrides a shipped one.
/// </summary>
public sealed class LuceneSuiteFilterModel
{
    /// <summary>Internal: built by the filter components.</summary>
    internal LuceneSuiteFilterModel()
    {
    }

    /// <summary>The declared search as it ran for this request; build the filter's links and form fields with its helpers.</summary>
    public SuiteSearchPage Search { get; internal init; } = null!;

    /// <summary>The filter: its name, label, bound value, data (a range's bounds) and, when the search ran, its options.</summary>
    public SuiteFilterManifestEntry Filter { get; internal init; } = null!;

    /// <summary>An id unique on the page, also when the same filter renders twice; use it, or it plus a suffix, for label and input ids.</summary>
    public string Id { get; internal init; } = string.Empty;

    /// <summary>Whether the filter's field holds dates, whose range bounds are UTC ticks shown as ISO dates.</summary>
    public bool IsDate { get; internal init; }

    /// <summary>
    /// A range bound as a form value that binds to the same search under any site culture: a number in the invariant culture, or on a date field
    /// the ISO date (<c>yyyy-MM-dd</c>) of the UTC ticks, so a maximum that covers a whole day shows as that day.
    /// </summary>
    /// <param name="bound">The bound, or null for an open side.</param>
    /// <returns>The text, or null for an open side.</returns>
    public string? Format(decimal? bound) => bound switch
    {
        null => null,
        { } ticks when IsDate => new DateTime((long)Math.Clamp(ticks, DateTime.MinValue.Ticks, DateTime.MaxValue.Ticks), DateTimeKind.Utc)
            .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        { } number => number.ToString(CultureInfo.InvariantCulture),
    };
}

/// <summary>Model of the filters view (<c>~/Views/Shared/LuceneSuite/Filters.cshtml</c>) and the single filter view (<c>Filter.cshtml</c>).</summary>
public sealed class LuceneSuiteFiltersModel
{
    /// <summary>Internal: built by the filter components.</summary>
    internal LuceneSuiteFiltersModel()
    {
    }

    /// <summary>The declared search as it ran for this request.</summary>
    public SuiteSearchPage Search { get; internal init; } = null!;

    /// <summary>True in Page Builder edit mode, where the views show a placeholder instead of filters.</summary>
    public bool IsEditMode { get; internal init; }

    /// <summary>The filters' rendered templates, in declaration order; filters that rendered nothing are left out.</summary>
    public IReadOnlyList<IHtmlContent> Rendered { get; internal init; } = [];
}
