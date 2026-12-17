using XperienceCommunity.Lucene.Suite.Widgets.Search;

namespace XperienceCommunity.Lucene.Suite.Widgets.Components;

/// <summary>Model of the hits view (<c>~/Views/Shared/LuceneSuite/Hits.cshtml</c>), which a site overrides by placing a view at the same path.</summary>
public sealed class LuceneSuiteHitsModel
{
    private readonly IReadOnlyDictionary<string, string> templates;

    /// <summary>Creates the model.</summary>
    /// <param name="templates">The hit template view name for each projected data type name; types without one use <see cref="DefaultTemplate"/>.</param>
    internal LuceneSuiteHitsModel(IReadOnlyDictionary<string, string> templates) => this.templates = templates;

    /// <summary>The view name of the shipped hit template, used for every hit whose data type has no template of its own.</summary>
    public const string DefaultTemplate = TemplatePrefix + "Default";

    /// <summary>Hit templates are looked up as this prefix plus the projected data type's name, under the normal view locations.</summary>
    internal const string TemplatePrefix = "LuceneSuite/Hits/";

    /// <summary>The declared search as it ran for this request.</summary>
    public SuiteSearchPage Search { get; internal init; } = null!;

    /// <summary>The trimmed query text as the visitor typed it, for the status line of this visitor's own response; empty without text.</summary>
    public string Query { get; internal init; } = string.Empty;

    /// <summary>True in Page Builder edit mode, where an empty search shows a placeholder.</summary>
    public bool IsEditMode { get; internal init; }

    /// <summary>Where click beacons go (with the path base); null when the search is not tracked or MapLuceneSuiteEvents was not called.</summary>
    public string? EventsUrl { get; internal init; }

    /// <summary>
    /// Whether the view references the click-tracking script: beacons are on (<see cref="EventsUrl"/>), a hit is tracked, and
    /// <see cref="SuiteWidgetsOptions.AssetsInLayout"/> is off.
    /// </summary>
    public bool IncludeScript { get; internal init; }

    /// <summary>Absolute 1-based position of the page's first result, for the list's <c>start</c>.</summary>
    public int FirstPosition => ((Search.Page - 1) * Search.PageSize) + 1;

    /// <summary>
    /// The view that renders <paramref name="hit"/>: <c>LuceneSuite/Hits/{type name of its Data}</c> when the site has one, else
    /// <see cref="DefaultTemplate"/>. Render it with the hit as the model.
    /// </summary>
    /// <param name="hit">A hit of <see cref="Search"/>.</param>
    /// <returns>The view name.</returns>
    public string TemplateFor(SuiteSearchPageHit hit)
    {
        ArgumentNullException.ThrowIfNull(hit);
        return templates.GetValueOrDefault(hit.Data.GetType().Name, DefaultTemplate);
    }
}
