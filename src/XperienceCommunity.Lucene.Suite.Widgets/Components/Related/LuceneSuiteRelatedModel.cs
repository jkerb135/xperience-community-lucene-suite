using Microsoft.AspNetCore.Html;

using XperienceCommunity.Lucene.Suite.Widgets.Search;

namespace XperienceCommunity.Lucene.Suite.Widgets.Components.Related;

/// <summary>Model of the related items view (<c>~/Views/Shared/LuceneSuite/Related.cshtml</c>), which a site overrides by placing a view at the same path.</summary>
public sealed class LuceneSuiteRelatedModel
{
    private readonly IReadOnlyDictionary<string, string> templates;

    /// <summary>Creates the model.</summary>
    /// <param name="templates">The hit template view name for each projected data type name; types without one use <see cref="LuceneSuiteHitsModel.DefaultTemplate"/>.</param>
    internal LuceneSuiteRelatedModel(IReadOnlyDictionary<string, string> templates) => this.templates = templates;

    /// <summary>The heading the page gives the list, already markup; null for none.</summary>
    public IHtmlContent? Heading { get; internal init; }

    /// <summary>The related items, most related first; never empty, since nothing renders without any.</summary>
    public IReadOnlyList<SuiteSearchPageHit> Hits { get; internal init; } = [];

    /// <summary>
    /// The view that renders <paramref name="hit"/>, the same as in the search results: <c>LuceneSuite/Hits/{type name of its Data}</c> when the
    /// site has one, else <see cref="LuceneSuiteHitsModel.DefaultTemplate"/>. Render it with the hit as the model.
    /// </summary>
    /// <param name="hit">A hit of <see cref="Hits"/>.</param>
    /// <returns>The view name.</returns>
    public string TemplateFor(SuiteSearchPageHit hit)
    {
        ArgumentNullException.ThrowIfNull(hit);
        return templates.GetValueOrDefault(hit.Data.GetType().Name, LuceneSuiteHitsModel.DefaultTemplate);
    }
}
