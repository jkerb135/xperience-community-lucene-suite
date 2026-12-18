using CMS.Websites;

using Heartwood.Intranet;
using Heartwood.Intranet.Search;

using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Documents;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Documents;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The intranet example's indexing strategy mapping retrieved intranet pages with their membership access.</summary>
public sealed class IntranetIndexingStrategyTests
{
    // Bug: a role-secured page is indexed as open to any member or to everyone, its text is missing or carries the rich text's markup as words,
    // or secured pages are indexed (and searchable by everyone) while secured items are off and no search filters by access.
    [Theory]
    [InlineData(true, true, new[] { "role:HRAdmin" })]
    [InlineData(true, false, null)]
    [InlineData(false, false, new[] { "public" })]
    public void IntranetPage_HasItsOwnAccess_AndItsTextWithoutMarkup(bool secured, bool includeSecured, string[]? tokens)
    {
        var page = new IntranetPage
        {
            Title = "Payroll calendar",
            Summary = "When salaries are paid.",
            Body = "<p>Salaries are paid on the <strong>last</strong> working day.</p>",
            SystemFields = new WebPageFields { ContentItemIsSecured = secured, ContentItemRequiredMemberRoleNames = secured ? ["HRAdmin"] : [] },
        };
        var strategy = new IntranetIndexingStrategy(
            null!, Options.Create(new LuceneSearchOptions { IncludeSecuredItems = includeSecured }), NullLogger<IntranetIndexingStrategy>.Instance);
        var item = new IndexEventWebPageItemModel(1, Guid.NewGuid(), "en", IntranetPage.CONTENT_TYPE_NAME, "payroll", secured, 1, 1, "HeartwoodIntranet", "/payroll", 0);

        var document = strategy.Map(page, item);

        Assert.Equal(tokens, document?.GetValues(SuiteAccess.FieldName));
        if (document is not null)
        {
            Assert.Equal("Payroll calendar", document.Get(nameof(IntranetDocument.Title)));
            Assert.Contains("working day", Text(document));
            Assert.DoesNotContain("<", Text(document));
        }
    }

    /// <summary>Every string value of the document, stored or not.</summary>
    private static string Text(Document document) => string.Join(" ", document.Fields.Select(field => field.GetStringValue()));
}
