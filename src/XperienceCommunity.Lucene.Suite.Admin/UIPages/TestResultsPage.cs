using CMS.DataEngine;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Lucene.Core.Indexing;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;

[assembly: UIPage(
    parentType: typeof(TestSectionPage),
    slug: "results",
    uiPageType: typeof(TestResultsPage),
    name: "{$lucenesuite.admin.tests.results.name$}",
    templateName: TemplateNames.OVERVIEW,
    order: 1,
    Icon = Icons.Graph)]

namespace XperienceCommunity.Lucene.Suite.Admin.UIPages;

/// <summary>The test's comparison report; for now an empty overview the report replaces.</summary>
/// <param name="indexManager">Resolves the section's index.</param>
/// <param name="tests">Kentico provider of test rows.</param>
[UIEvaluatePermission(SystemPermissions.VIEW)]
public sealed class TestResultsPage(ILuceneIndexManager indexManager, IInfoProvider<TestInfo> tests) : OverviewPageBase
{
    /// <summary>Identifier of the index, bound from the Search tuning section.</summary>
    [PageParameter(typeof(IntPageModelBinder), typeof(SearchTuningSectionPage))]
    public int IndexIdentifier { get; set; }

    /// <summary>Identifier of the test, bound from the test's section.</summary>
    [PageParameter(typeof(IntPageModelBinder), typeof(TestSectionPage))]
    public int TestId { get; set; }

    /// <summary>Repeats the section's index and test checks (Kentico validates only the requested page).</summary>
    /// <returns>Invalid when the index does not exist or the test is not one of its tests.</returns>
    public override Task<PageValidationResult> ValidatePage() => Task.FromResult(TestSectionPage.Validate(indexManager, tests, IndexIdentifier, TestId));
}
