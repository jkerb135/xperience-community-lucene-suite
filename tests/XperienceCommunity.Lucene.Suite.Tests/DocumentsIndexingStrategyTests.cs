using System.Reflection;
using System.Security.Claims;

using CMS.ContentEngine;

using Heartwood.Intranet;
using Heartwood.Intranet.Search;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Access;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Semantic;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The intranet example's documents strategy mapping retrieved staff documents with their file's text and their membership access.</summary>
public sealed class DocumentsIndexingStrategyTests
{
    private const string AssetUrl = "~/getContentAsset/6f1c1c3e-1111-4c3b-9d8e-2a7d1e0b9c55/0a4f9e0e-2222-4b7f-8f1d-3c2b1a0e9d88/GrievanceProcedure.pdf?language=en";

    // Bug: a role-secured document is indexed as open to any member or to everyone (its file's text then reaches every visitor), secured
    // documents are indexed while secured items are off and no search filters by access, the file's text is missing, or the hit links nowhere.
    [Theory]
    [InlineData(true, new[] { "HRAdmin" }, true, new[] { "role:HRAdmin" })]
    [InlineData(true, new string[0], true, new[] { "members" })]
    [InlineData(true, new[] { "HRAdmin" }, false, null)]
    [InlineData(false, new string[0], false, new[] { "public" })]
    public async Task StaffDocument_HasItsOwnAccess_ItsFilesText_AndItsFilesUrl(bool secured, string[] roles, bool includeSecured, string[]? tokens)
    {
        var staffDocument = new StaffDocument
        {
            Title = "Grievance procedure",
            Summary = "How HR handles a formal grievance.",
            File = new ContentItemAsset { Url = AssetUrl },
            SystemFields = new ContentItemFields { ContentItemIsSecured = secured, ContentItemRequiredMemberRoleNames = roles },
        };
        var strategy = new DocumentsIndexingStrategy(
            null!, null!, Options.Create(new LuceneSearchOptions { IncludeSecuredItems = includeSecured }), TestAccess.Embeddings(null), NullLogger<DocumentsIndexingStrategy>.Instance);
        var item = new IndexEventReusableItemModel(1, Guid.NewGuid(), "en", StaffDocument.CONTENT_TYPE_NAME, "GrievanceProcedure", secured, 1, 1);

        var document = await strategy.Map(staffDocument, "The case goes to a confidential mediation panel.", item, TestAccess.For(DocumentsIndexingStrategy.IndexName));

        Assert.Equal(tokens, document?.GetValues(SuiteAccess.FieldName));
        if (document is not null)
        {
            Assert.Equal("Grievance procedure", document.Get(nameof(StaffFileDocument.Title)));
            Assert.Contains("mediation panel", Text(document));
            Assert.Equal(AssetUrl, document.Get(BaseDocumentProperties.URL));
        }
    }

    // Bug: a staff document published without "Requires sign-in" by mistake is found by anyone or has its file's text sent to the embedding provider;
    // or signed-in staff no longer find it. Uses the example's own registration.
    [Fact]
    public async Task AStaffDocumentNobodySecured_IsFoundByStaffOnly_AndNotEmbedded()
    {
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        var filters = new ServiceCollection().AddSingleton<IHttpContextAccessor>(accessor)
            .AddSiteAccess([.. typeof(StaffDocumentsForStaff).Assembly.GetCustomAttributes<RegisterAccessFilterAttribute>()])
            .BuildServiceProvider().GetRequiredService<SiteAccessFilters>();
        var generator = new FakeEmbeddings(_ => [1f]);
        var strategy = new DocumentsIndexingStrategy(null!, null!, Options.Create(new LuceneSearchOptions { IncludeSecuredItems = true }),
            new SuiteDocumentEmbeddings(generator, new SuiteSemanticOptions(), () => filters), NullLogger<DocumentsIndexingStrategy>.Instance);
        var item = new IndexEventReusableItemModel(1, Guid.NewGuid(), "en", StaffDocument.CONTENT_TYPE_NAME, "Reorganization", false, 1, 1);

        var document = await strategy.Map(
            new StaffDocument { Title = "Reorganization", SystemFields = new ContentItemFields { ContentItemIsSecured = false } }, "Two teams merge.", item, TestAccess.For(DocumentsIndexingStrategy.IndexName));

        Assert.Empty(generator.Calls);
        using var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, MemberAccessSearchTests.Analyzer)))
        {
            writer.AddDocument(document);
        }

        using var reader = DirectoryReader.Open(directory);
        int Found() => new IndexSearcher(reader).Search(
            filters.Decide(DocumentsIndexingStrategy.IndexName, null, MultiFields.GetMergedFieldInfos(reader), null, anonymous: false).Filter ?? new MatchAllDocsQuery(), 1).TotalHits;
        Assert.Equal(0, Found());
        accessor.HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([], "Member")) };
        Assert.Equal(1, Found());
    }

    /// <summary>Every string value of the document, stored or not.</summary>
    private static string Text(Document document) => string.Join(" ", document.Fields.Select(field => field.GetStringValue()));
}
