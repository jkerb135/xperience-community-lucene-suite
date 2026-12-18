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

    public static TheoryData<SuiteAccess[], string[]> Combinations => new()
    {
        { [SuiteAccess.Public, SuiteAccess.Members], ["members"] },
        { [SuiteAccess.Roles(["HR", "Billing"]), SuiteAccess.Roles(["HR"])], ["role:HR"] },
        { [SuiteAccess.Roles(["HR"]), SuiteAccess.Roles(["Billing"])], ["none"] },
        { [SuiteAccess.Members, SuiteAccess.Roles(["HR"])], ["role:HR"] },
        { [SuiteAccess.Roles(["HR"]), SuiteAccess.Members], ["role:HR"] },
        { [SuiteAccess.Roles(["HR"]), SuiteAccess.Nobody, SuiteAccess.Public], ["none"] },
    };

    // Bug: a secured page is indexed as public, or a role-restricted page as open to any member.
    [Theory]
    [MemberData(nameof(ItemAccess))]
    public void Write_RecordsTheItemsAccess(bool secured, string[] roles, string[] tokens)
    {
        var document = new ArticleDocument { Title = "Payroll", Access = SuiteAccess.Of(new Page(secured, roles)) };

        var written = new SuiteDocumentWriter<ArticleDocument>().Write(document, Item(secured));

        Assert.Equal(tokens, written.GetValues(SuiteAccess.FieldName));
    }

    // Bug: a document showing a secured linked item's text is visible to more people than one of its items allows.
    [Theory]
    [MemberData(nameof(Combinations))]
    public void Combine_GivesTheStrictestAccess(SuiteAccess[] accesses, string[] tokens) =>
        Assert.Equal(tokens, SuiteAccess.Combine(accesses).Tokens);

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

    /// <summary>A reusable item Kentico passes to the strategy, secured or not.</summary>
    private static IndexEventReusableItemModel Item(bool secured) =>
        new(1, Guid.NewGuid(), "en", SuiteDocumentWriterTests.ArticleType, "item", secured, 1, 1);

    /// <summary>A retrieved item with Kentico's membership access system fields.</summary>
    private sealed class Page(bool secured, string[] roles) : IContentItemFieldsSource
    {
        public ContentItemFields SystemFields { get; } = new() { ContentItemIsSecured = secured, ContentItemRequiredMemberRoleNames = roles };
    }

    /// <summary>A document type of its own: the writer warns once per document type per process.</summary>
    public sealed class UnsetAccessDocument : SuiteDocument
    {
        public string? Title { get; init; }
    }
}
