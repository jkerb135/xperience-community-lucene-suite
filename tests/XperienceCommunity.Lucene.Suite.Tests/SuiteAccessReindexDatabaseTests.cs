using CMS.ContentEngine;

using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Documents;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The pages <see cref="SuiteAccessReindex"/> re-indexes after a page's access changes, on the test database's sample site.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class SuiteAccessReindexDatabaseTests
{
    private const string Section = "/Articles";

    // Bug: subpages of a page whose access changed keep their old access field, a secured subpage is skipped (so its stale public document is
    // never replaced), or pages of another section or language are re-indexed under the wrong language.
    [DatabaseTheory]
    [InlineData("en")]
    [InlineData("es")]
    public async Task Descendants_ReturnThePageAndItsPublishedSubpagesInItsLanguage_SecuredIncluded(string language)
    {
        await LeaveTestContext();
        var secured = Subpages("en")[0];
        SetSecured(secured, true);
        try
        {
            var page = Page(language, isSecured: false);

            var pages = await SuiteAccessReindex.Descendants(Executor(), page, new LuceneSearchOptions());

            Assert.Same(page, pages[0]);
            Assert.Equal(Subpages(language).Order(), pages.Skip(1).Select(item => item.ItemGuid).Order());
            Assert.All(pages, item => Assert.Equal(language, item.LanguageName));
            Assert.Equal(Subpages(language).Contains(secured), pages.Any(item => item.ItemGuid == secured && item.IsSecured));
        }
        finally
        {
            SetSecured(secured, false);
        }
    }

    // Bug: Kentico deletes every returned page when a page becomes secured and secured items are not indexed, so returning its unsecured
    // subpages drops them from search although they are still public.
    [DatabaseFact]
    public async Task Descendants_OfASecuredPageWhileSecuredItemsAreOff_ReturnOnlyTheSecuredSubpages()
    {
        await LeaveTestContext();
        var secured = Subpages("en")[0];
        SetSecured(secured, true);
        try
        {
            var pages = await SuiteAccessReindex.Descendants(Executor(), Page("en", isSecured: true), new LuceneSearchOptions());
            var indexed = await SuiteAccessReindex.Descendants(Executor(), Page("en", isSecured: true), new LuceneSearchOptions { IncludeSecuredItems = true });

            Assert.Equal([secured], pages.Skip(1).Select(item => item.ItemGuid));
            Assert.Equal(Subpages("en").Count, indexed.Count - 1);
        }
        finally
        {
            SetSecured(secured, false);
        }
    }

    // Bug: unpublishing or deleting a section page deletes its still-published subpages from the index.
    [DatabaseFact]
    public async Task Descendants_OfAPageThatIsNotPublished_ReturnOnlyThePage()
    {
        await LeaveTestContext();
        var gone = new IndexEventWebPageItemModel(int.MaxValue, Guid.NewGuid(), "en", "DancingGoat.ArticlesSection", "gone", false, 1, 1, Channel(), Section, 0);

        var pages = await SuiteAccessReindex.Descendants(Executor(), gone, new LuceneSearchOptions());

        Assert.Equal([gone], pages);
    }

    /// <summary>The content query executor of the initialized Kentico host.</summary>
    private static IContentQueryExecutor Executor() => KenticoServices.Value.GetRequiredService<IContentQueryExecutor>();

    /// <summary>The website channel the section belongs to.</summary>
    private static string Channel() => Strings($"""
        SELECT c.ChannelName FROM CMS_WebPageItem w
        JOIN CMS_WebsiteChannel wc ON wc.WebsiteChannelID = w.WebPageItemWebsiteChannelID
        JOIN CMS_Channel c ON c.ChannelID = wc.WebsiteChannelChannelID
        WHERE w.WebPageItemTreePath = '{Section}'
        """).Single();

    /// <summary>The section page as Kentico passes it to the strategy after an access change.</summary>
    private static IndexEventWebPageItemModel Page(string language, bool isSecured)
    {
        var guid = Guid.Parse(Strings($"SELECT CONVERT(nvarchar(36), WebPageItemGUID) FROM CMS_WebPageItem WHERE WebPageItemTreePath = '{Section}'").Single());
        var id = Scalar($"SELECT WebPageItemID FROM CMS_WebPageItem WHERE WebPageItemTreePath = '{Section}'");
        return new IndexEventWebPageItemModel(id, guid, language, "DancingGoat.ArticlesSection", "articles", isSecured, 1, 1, Channel(), Section, 0);
    }

    /// <summary>The GUIDs of the pages under the section with a published version in <paramref name="language"/>, by tree path order.</summary>
    private static List<Guid> Subpages(string language) =>
    [
        .. Strings($"""
            SELECT DISTINCT CONVERT(nvarchar(36), w.WebPageItemGUID), w.WebPageItemTreePath FROM CMS_WebPageItem w
            JOIN CMS_ContentItemCommonData d ON d.ContentItemCommonDataContentItemID = w.WebPageItemContentItemID
            JOIN CMS_ContentLanguage l ON l.ContentLanguageID = d.ContentItemCommonDataContentLanguageID
            WHERE w.WebPageItemTreePath LIKE '{Section}/%' AND l.ContentLanguageName = '{language}' AND d.ContentItemCommonDataVersionStatus = 2
            ORDER BY w.WebPageItemTreePath
            """).Select(Guid.Parse),
    ];

    /// <summary>Sets whether the content item of the page with <paramref name="guid"/> requires sign-in.</summary>
    private static void SetSecured(Guid guid, bool secured) => Execute($"""
        UPDATE ci SET ContentItemIsSecured = {(secured ? 1 : 0)} FROM CMS_ContentItem ci
        JOIN CMS_WebPageItem w ON w.WebPageItemContentItemID = ci.ContentItemID
        WHERE w.WebPageItemGUID = '{guid}'
        """);
}
