using CMS.ContentEngine;

using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Documents;

using ArticleDocument = XperienceCommunity.Lucene.Suite.Tests.SuiteDocumentWriterTests.ArticleDocument;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The access field every Suite document gets: who may see it, from Kentico's membership access settings.</summary>
public sealed class SuiteAccessTests
{
    public static TheoryData<bool, string[], string[]> ItemAccess => new()
    {
        { false, ["HR"], ["public"] },
        { true, ["HR", "Billing"], ["role:HR", "role:Billing"] },
        { true, [], ["members"] },
    };

    // Bug: a secured page is indexed as public, or a role-restricted page as open to any member (Kentico admits only members in a listed role).
    [Theory]
    [MemberData(nameof(ItemAccess))]
    public void Write_RecordsTheItemsAccess(bool secured, string[] roles, string[] tokens)
    {
        var document = new ArticleDocument { Title = "Payroll", Access = SuiteAccess.Of(new Page(secured, roles)) };

        var written = new SuiteDocumentWriter<ArticleDocument>().Write(document, Item(secured));

        Assert.Equal(tokens, written.GetValues(SuiteAccess.FieldName));
    }

    // Bug: a strategy that never sets Access makes secured items searchable by everyone, or floods the log with item titles.
    [Fact]
    public void Write_SecuredItemWithoutAccess_IsVisibleToNobody_AndWarnsOnceWithoutItsText()
    {
        var logger = new RecordingLogger<SuiteAccessTests>();
        var writer = new SuiteDocumentWriter<UnsetAccessDocument> { Logger = logger };
        var first = Item(secured: true);

        var unset = writer.Write(new UnsetAccessDocument { Title = "Salary bands" }, first);
        var claimedPublic = writer.Write(new UnsetAccessDocument { Title = "Salary bands", Access = SuiteAccess.Public }, Item(secured: true));
        var open = writer.Write(new UnsetAccessDocument { Title = "Opening hours" }, Item(secured: false));

        Assert.Equal(["none"], unset.GetValues(SuiteAccess.FieldName));
        Assert.Equal(["none"], claimedPublic.GetValues(SuiteAccess.FieldName));
        Assert.Equal(["public"], open.GetValues(SuiteAccess.FieldName));
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains(first.ItemGuid.ToString(), entry.Message);
        Assert.DoesNotContain("Salary", entry.Message);
    }

    // Bug: a linked item whose system fields were not loaded counts as public, so its text is indexed into a page anyone may find.
    [Fact]
    public void IsSecured_IsTrueForSecuredLinkedItemsAndItemsOfUnknownAccess()
    {
        Assert.True(SuiteAccess.IsSecured(new Page(true, [])));
        Assert.False(SuiteAccess.IsSecured(new Page(false, [])));
        Assert.True(SuiteAccess.IsSecured(new Unloaded()));
    }

    /// <summary>A reusable item Kentico passes to the strategy, secured or not.</summary>
    private static IndexEventReusableItemModel Item(bool secured) =>
        new(1, Guid.NewGuid(), "en", SuiteDocumentWriterTests.ArticleType, "item", secured, 1, 1);

    /// <summary>A retrieved item with Kentico's membership access system fields.</summary>
    private sealed class Page(bool secured, string[] roles) : IContentItemFieldsSource
    {
        public ContentItemFields SystemFields { get; } = new() { ContentItemIsSecured = secured, ContentItemRequiredMemberRoleNames = roles };
    }

    /// <summary>A retrieved item whose system fields were not loaded.</summary>
    private sealed class Unloaded : IContentItemFieldsSource
    {
        public ContentItemFields SystemFields => null!;
    }

    /// <summary>A document type of its own: the writer warns once per document type per process.</summary>
    public sealed class UnsetAccessDocument : SuiteDocument
    {
        public string? Title { get; init; }
    }
}
