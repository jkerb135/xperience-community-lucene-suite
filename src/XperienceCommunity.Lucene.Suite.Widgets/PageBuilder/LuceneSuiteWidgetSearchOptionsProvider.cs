using Kentico.Xperience.Admin.Base.FormAnnotations;

using XperienceCommunity.Lucene.Suite.Widgets.Search;

namespace XperienceCommunity.Lucene.Suite.Widgets.PageBuilder;

/// <summary>
/// The Search drop-down of the Lucene Suite widgets: "Use the page's search" (an empty value), then the declared searches' names as
/// <see cref="LuceneSuiteSearchOptionsProvider"/> lists them. Xperience creates it through dependency injection.
/// </summary>
/// <param name="pages">The declared searches.</param>
public sealed class LuceneSuiteWidgetSearchOptionsProvider(SuiteSearchPages pages) : IDropDownOptionsProvider
{
    /// <summary>The page's search option first, then one option per declared search.</summary>
    /// <returns>The options.</returns>
    public async Task<IEnumerable<DropDownOptionItem>> GetOptionItems() =>
        (await new LuceneSuiteSearchOptionsProvider(pages).GetOptionItems())
            .Prepend(new DropDownOptionItem { Value = string.Empty, Text = $"{{${WidgetSearch.PageSearchKey}$}}" });
}
