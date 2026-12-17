using CMS.DataEngine;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Lucene.Core.Indexing;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;

[assembly: UIPage(
    parentType: typeof(TestListingPage),
    slug: PageParameterConstants.PARAMETERIZED_SLUG,
    uiPageType: typeof(TestSectionPage),
    name: "{$lucenesuite.admin.tests.section.name$}",
    templateName: TemplateNames.SECTION_LAYOUT,
    order: UIPageOrder.NoOrder)]

namespace XperienceCommunity.Lucene.Suite.Admin.UIPages;

/// <summary>One A/B test of the section's index; its pages are Results and Settings.</summary>
/// <param name="indexManager">Resolves the section's index.</param>
/// <param name="tests">Kentico provider of test rows.</param>
[UIEvaluatePermission(SystemPermissions.VIEW)]
public sealed class TestSectionPage(ILuceneIndexManager indexManager, IInfoProvider<TestInfo> tests) : EditSectionPage<TestInfo>
{
    /// <summary>Identifier of the index, bound from the Search tuning section.</summary>
    [PageParameter(typeof(IntPageModelBinder), typeof(SearchTuningSectionPage))]
    public int IndexIdentifier { get; set; }

    /// <summary>The index must exist and the test must belong to it.</summary>
    /// <returns>Invalid (index-missing page) otherwise.</returns>
    public override Task<PageValidationResult> ValidatePage() => Task.FromResult(Validate(indexManager, tests, IndexIdentifier, ObjectId));

    /// <summary>Checks the index and that the test is one of its tests; every page of the section repeats it, as Kentico validates only the requested page.</summary>
    /// <param name="indexManager">Resolves the index.</param>
    /// <param name="tests">Kentico provider of test rows.</param>
    /// <param name="indexIdentifier">The index's identifier from the URL.</param>
    /// <param name="testId">The test's identifier from the URL.</param>
    /// <returns>Valid when both hold.</returns>
    internal static PageValidationResult Validate(ILuceneIndexManager indexManager, IInfoProvider<TestInfo> tests, int indexIdentifier, int testId)
    {
        var result = SearchTuningSectionPage.Validate(indexManager, indexIdentifier);
        return result.IsValid && TestOwnership.Find(tests, testId, indexManager.GetIndex(indexIdentifier)?.IndexName ?? string.Empty) is null
            ? new PageValidationResult { IsValid = false, ErrorMessageKey = SearchTuningSectionPage.IndexMissingMessageKey }
            : result;
    }
}
