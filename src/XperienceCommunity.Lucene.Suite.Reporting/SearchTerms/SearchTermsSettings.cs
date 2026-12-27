using Kentico.Xperience.Admin.Base.FormAnnotations;

using XperienceCommunity.Reporting;

namespace XperienceCommunity.Lucene.Suite.Reporting;

/// <summary>The settings of a Search terms tile.</summary>
public sealed class SearchTermsSettings : IReportSettings
{
    /// <summary>Gets or sets whether to list only the terms that found nothing at least once in the range. Their numbers still count all their searches.</summary>
    [CheckBoxComponent(Label = "{$lucenesuite.reporting.sources.searchterms.onlywithoutresults.label$}", ExplanationText = "{$lucenesuite.reporting.sources.searchterms.onlywithoutresults.explain$}")]
    public bool OnlyWithoutResults { get; set; }
}
