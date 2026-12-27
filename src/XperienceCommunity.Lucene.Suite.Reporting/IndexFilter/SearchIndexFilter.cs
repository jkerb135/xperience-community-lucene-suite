using Kentico.Xperience.Lucene.Core.Indexing;

using XperienceCommunity.Lucene.Suite.Reporting;
using XperienceCommunity.Reporting;

[assembly: RegisterReportFilter<SearchIndexFilter>(SuiteReporting.IndexFilter, "{$lucenesuite.reporting.filters.index.name$}")]

namespace XperienceCommunity.Lucene.Suite.Reporting;

/// <summary>
/// Narrows search tiles to one or more Lucene indexes. To limit which indexes a person sees, derive from it, override
/// <see cref="ReportFilter.GetAllowedValues"/> and register the class under <see cref="SuiteReporting.IndexFilter"/>.
/// </summary>
/// <param name="indexes">The site's Lucene indexes.</param>
public class SearchIndexFilter(ILuceneIndexManager indexes) : ReportFilter
{
    /// <summary>Gives one choice per Lucene index of the site.</summary>
    /// <param name="context">Not used: everyone gets the same choices.</param>
    /// <param name="cancellationToken">Not used.</param>
    /// <returns>The choices by name; the value is the index's name, as recorded with each search.</returns>
    public override Task<IReadOnlyList<ReportFilterOption>> GetOptions(ReportFilterContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ReportFilterOption>>(
            [.. indexes.GetAllIndices().Select(index => index.IndexName).Order(StringComparer.CurrentCultureIgnoreCase).Select(name => new ReportFilterOption(name, name))]);
}
