using Kentico.PageBuilder.Web.Mvc;
using Kentico.Xperience.Admin.Base.FormAnnotations;

using XperienceCommunity.Lucene.Suite.Widgets.Components.Related;

namespace XperienceCommunity.Lucene.Suite.Widgets.PageBuilder.RelatedItems;

/// <summary>Properties of the related items widget.</summary>
public sealed class LuceneSuiteRelatedItemsWidgetProperties : IWidgetProperties
{
    /// <summary>The declared search that finds the related items; empty uses the page's search.</summary>
    [DropDownComponent(Label = "{$lucenesuite.widget.related.search.label$}", ExplanationText = "{$lucenesuite.widget.related.search.explain$}",
        DataProviderType = typeof(LuceneSuiteWidgetSearchOptionsProvider), Order = 1)]
    public string Search { get; set; } = string.Empty;

    /// <summary>The list's heading; empty for none.</summary>
    [TextInputComponent(Label = "{$lucenesuite.widget.related.heading.label$}", ExplanationText = "{$lucenesuite.widget.related.heading.explain$}", Order = 2)]
    public string? Heading { get; set; }

    /// <summary>How many related items to show at most.</summary>
    [MinimumIntegerValueValidationRule(1)]
    [MaximumIntegerValueValidationRule(LuceneSuiteRelatedTagHelper.MaxCount)]
    [NumberInputComponent(Label = "{$lucenesuite.widget.related.count.label$}", ExplanationText = "{$lucenesuite.widget.related.count.explain$}", Order = 3)]
    public int Count { get; set; } = 4;
}
