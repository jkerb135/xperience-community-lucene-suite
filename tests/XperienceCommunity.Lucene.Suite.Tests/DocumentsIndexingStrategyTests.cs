using CMS.ContentEngine;

using Heartwood.Intranet;
using Heartwood.Intranet.Search;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Documents;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Documents;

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
    public void StaffDocument_HasItsOwnAccess_ItsFilesText_AndItsFilesUrl(bool secured, string[] roles, bool includeSecured, string[]? tokens)
    {
        var staffDocument = new StaffDocument
        {
            Title = "Grievance procedure",
            Summary = "How HR handles a formal grievance.",
            File = new ContentItemAsset { Url = AssetUrl },
            SystemFields = new ContentItemFields { ContentItemIsSecured = secured, ContentItemRequiredMemberRoleNames = roles },
        };
        var strategy = new DocumentsIndexingStrategy(
            null!, null!, Options.Create(new LuceneSearchOptions { IncludeSecuredItems = includeSecured }), NullLogger<DocumentsIndexingStrategy>.Instance);
        var item = new IndexEventReusableItemModel(1, Guid.NewGuid(), "en", StaffDocument.CONTENT_TYPE_NAME, "GrievanceProcedure", secured, 1, 1);

        var document = strategy.Map(staffDocument, "The case goes to a confidential mediation panel.", item);

        Assert.Equal(tokens, document?.GetValues(SuiteAccess.FieldName));
        if (document is not null)
        {
            Assert.Equal("Grievance procedure", document.Get(nameof(StaffFileDocument.Title)));
            Assert.Contains("mediation panel", Text(document));
            Assert.Equal(AssetUrl, document.Get(BaseDocumentProperties.URL));
        }
    }

    /// <summary>Every string value of the document, stored or not.</summary>
    private static string Text(Document document) => string.Join(" ", document.Fields.Select(field => field.GetStringValue()));
}
