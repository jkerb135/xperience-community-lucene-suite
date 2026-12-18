using CMS.Websites;

using Kentico.PageBuilder.Web.Mvc;
using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Websites.FormAnnotations;

using XperienceCommunity.Lucene.Suite.Widgets.Components.Related;

namespace XperienceCommunity.Lucene.Suite.Widgets.PageBuilder.RelatedItems;

/// <summary>Properties of the related items widget.</summary>
public sealed class LuceneSuiteRelatedItemsWidgetProperties : IWidgetProperties
{
    /// <summary>The declared search that finds the related items; empty uses the page's search.</summary>
    [DropDownComponent(Label = "{$lucenesuite.widget.related.search.label$}", ExplanationText = "{$lucenesuite.widget.related.search.explain$}",
        DataProviderType = typeof(LuceneSuiteWidgetSearchOptionsProvider), Order = 1)]
    public string Search { get; set; } = string.Empty;

    /// <summary>The page whose related items are shown; empty uses the page the widget is on.</summary>
    [WebPageSelectorComponent(Label = "{$lucenesuite.widget.related.relatedto.label$}", ExplanationText = "{$lucenesuite.widget.related.relatedto.explain$}",
        MaximumPages = 1, Order = 2)]
    public IEnumerable<WebPageRelatedItem> RelatedTo { get; set; } = [];

    /// <summary>The list's heading; empty for none.</summary>
    [TextInputComponent(Label = "{$lucenesuite.widget.related.heading.label$}", ExplanationText = "{$lucenesuite.widget.related.heading.explain$}", Order = 3)]
    public string? Heading { get; set; }

    /// <summary>How many related items to show at most.</summary>
    [MinimumIntegerValueValidationRule(1)]
    [MaximumIntegerValueValidationRule(LuceneSuiteRelatedTagHelper.MaxCount)]
    [NumberInputComponent(Label = "{$lucenesuite.widget.related.count.label$}", ExplanationText = "{$lucenesuite.widget.related.count.explain$}", Order = 4)]
    public int Count { get; set; } = 4;
}
