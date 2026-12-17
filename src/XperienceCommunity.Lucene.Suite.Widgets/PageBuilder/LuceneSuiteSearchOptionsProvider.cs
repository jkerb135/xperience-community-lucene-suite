using Kentico.Xperience.Admin.Base.FormAnnotations;

using XperienceCommunity.Lucene.Suite.Widgets.Search;

namespace XperienceCommunity.Lucene.Suite.Widgets.PageBuilder;

/// <summary>The declared searches' names for widget drop-downs, sorted ignoring case; Xperience creates it through dependency injection.</summary>
/// <param name="pages">The declared searches.</param>
public sealed class LuceneSuiteSearchOptionsProvider(SuiteSearchPages pages) : IDropDownOptionsProvider
{
    /// <summary>One option per declared search, its name as both value and text.</summary>
    /// <returns>The options, sorted ignoring case.</returns>
    public Task<IEnumerable<DropDownOptionItem>> GetOptionItems() =>
        Task.FromResult(pages.Names
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(name => new DropDownOptionItem { Value = name, Text = name }));
}
