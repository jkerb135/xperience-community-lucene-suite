using System.Security.Claims;

using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Access;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Semantic;

using static XperienceCommunity.Lucene.Suite.Tests.SiteAccessFilterTests;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The registered access filters of an index decide, while it is written, whose text the embedding generator receives.</summary>
public sealed class EmbeddingAccessTests
{
    private const string IndexName = "guides";
    private static readonly DateTime Today = new(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);
    private static readonly Guid ItemGuid = new("5f0c2a6e-6f0b-4d0b-9c55-3f1f0a2b7c11");

    /// <summary>Rules, and whether they show <see cref="Guide"/> to everyone.</summary>
    private static readonly Dictionary<string, (Action<SuiteAccessFilterBuilder, SuiteAccessContext> Rule, bool Shown)> Rules = new()
    {
        ["its value"] = ((access, _) => access.Field("Region", "EU"), true),
        ["one of its values"] = ((access, _) => access.Field("Tags", "steel"), true),
        ["another value"] = ((access, _) => access.Field("Region", "US"), false),
        ["its value in another case"] = ((access, _) => access.Field("Region", "eu"), false),
        ["one of several"] = ((access, _) => access.AnyOf(any => any.Field("Region", "US").Field("Region", "EU")), true),
        ["all of several"] = ((access, _) => access.AllOf(all => all.Field("Region", "EU").Field("Tags", "wood")), false),
        ["a group without conditions"] = ((access, _) => access.AnyOf(_ => { }), false),
        ["everything"] = ((access, _) => access.Everything(), true),
        ["dated up to today"] = ((access, _) => access.Range("Published", null, Today), true),
        ["dated before today"] = ((access, _) => access.Range("Published", null, Today.AddTicks(-1)), false),
        ["a field it has no value for"] = ((access, _) => access.Field("Tenant", "shared"), false),
        ["a field it has no value for, or its value"] = ((access, _) => access.AnyOf(any => any.Field("Tenant", "shared").Field("Region", "EU")), true),
        ["a word of its title"] = ((access, _) => access.Field("Title", "sharpening"), false),
        ["open when the index has no tenants"] = ((access, context) => (context.Fields.Contains("Tenant") ? access.Field("Tenant", "shared") : access.Everything()).Everything(), false),
        ["its content type"] = ((access, _) => access.Field("ContentTypeName", "Shop.Guide"), true),
        ["its language"] = ((access, context) => access.Field("LanguageName", context.LanguageName!), true),
        ["its item"] = ((access, _) => access.Field("ItemGuid", ItemGuid.ToString()), true),
        ["public access"] = ((access, _) => access.Field(SuiteAccess.FieldName, "public"), true),
    };

    public static TheoryData<string> RuleNames => [.. Rules.Keys];

    // Bug: the text of a document the site's rule hides is sent to the provider, a document the rule shows gets no embedding, or a hidden one is
    // not written at all. Covers what a search would decide for the same rule, and the fields Kentico adds only after the writer.
    [Theory]
    [MemberData(nameof(RuleNames))]
    public async Task ADocument_IsEmbeddedOnlyWhenTheRuleShowsItToEveryone(string name)
    {
        var (rule, shown) = Rules[name];
        var generator = Generator();

        var written = await Write(TestAccess.Embeddings(generator, services: Box(rule), filters: new RegisterAccessFilterAttribute(typeof(BoxedRule))));

        Assert.Equal(shown ? 1 : 0, generator.Calls.Count);
        Assert.Equal(shown, written.GetField(SuiteEmbedding.FieldName) is not null);
        Assert.Equal("Sharpening a gouge", written.Get("Title"));
    }

    // Bug: one filter that shows the document outvotes one that hides it, or a filter of another index decides for this one.
    [Theory]
    [InlineData(null, IndexName, false)]
    [InlineData("GUIDES", null, false)]
    [InlineData(IndexName, "tools", true)]
    public async Task EveryFilterOfTheIndexMustShowIt_AndOnlyThose(string? showing, string? hiding, bool embedded)
    {
        var generator = Generator();
        var services = Box((access, _) => access.Everything());

        await Write(TestAccess.Embeddings(generator, services: services, filters:
            [new RegisterAccessFilterAttribute(typeof(BoxedRule)) { IndexName = showing }, new RegisterAccessFilterAttribute(typeof(AmericanOnly)) { IndexName = hiding }]));

        Assert.Equal(embedded, generator.Calls.Count > 0);
    }

    // Bug: a filter that cannot be applied lets the text out, loses the document from the index, or the log says nothing, repeats itself for
    // every document of a rebuild, or holds what the filter threw.
    [Theory]
    [InlineData(true, "failed")]
    [InlineData(false, "Everything()")]
    public async Task AFilterThatCannotBeApplied_SendsNothing_KeepsTheDocument_AndIsLoggedOnce(bool throws, string reason)
    {
        var generator = Generator();
        var logger = new RecordingLogger<SiteAccessFilters>();
        var filters = Box((_, _) => { if (throws) { throw new FormatException("secret-tenant not found"); } })
            .AddSiteAccess(null, logger, new RegisterAccessFilterAttribute(typeof(BoxedRule))).BuildServiceProvider().GetRequiredService<SiteAccessFilters>();
        var embeddings = new SuiteDocumentEmbeddings(generator, new SuiteSemanticOptions(), () => filters);

        var first = await Write(embeddings);
        var second = await Write(embeddings);

        Assert.Empty(generator.Calls);
        Assert.Equal(["Sharpening a gouge", "Sharpening a gouge"], [first.Get("Title"), second.Get("Title")]);
        var (level, message) = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, level);
        Assert.Contains("sends no text for embedding", message);
        Assert.Contains(reason, message);
        Assert.DoesNotContain("secret", message);
    }

    // Bug: filters that cannot even be asked, as for a registration that is not valid, take the document, and with it the rest of its batch, out of
    // the index, or let its text out.
    [Fact]
    public async Task WhenTheFiltersCannotBeAsked_NothingIsSent_AndTheDocumentIsWritten()
    {
        var generator = Generator();
        var twice = new RegisterAccessFilterAttribute(typeof(AmericanOnly));

        var written = await Write(TestAccess.Embeddings(generator, filters: [twice, twice]));

        Assert.Empty(generator.Calls);
        Assert.Equal("Sharpening a gouge", written.Get("Title"));
    }

    // Bug: a filter that opens when the index has no such field opens for the documents of a class without it, though other documents of the
    // same index have it and a search hides these.
    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public async Task TheFilter_IsToldOfFieldsOnlyOtherDocumentsOfTheIndexHold(bool indexHasField, int sent)
    {
        using var directory = new RAMDirectory();
        using (var index = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, MemberAccessSearchTests.Analyzer)))
        {
            index.AddDocument([new StringField(indexHasField ? "License" : "Other", "pro", Field.Store.NO)]);
        }

        using var reader = DirectoryReader.Open(directory);
        var generator = Generator();
        var services = Box((access, context) => _ = context.Fields.Contains("License") ? access.Field("License", "free") : access.Everything())
            .AddSingleton<ILuceneSearchService>(new FakeLuceneSearch(new IndexSearcher(reader)));

        await Write(TestAccess.Embeddings(generator, services: services, filters: new RegisterAccessFilterAttribute(typeof(BoxedRule))));

        Assert.Equal(sent, generator.Calls.Count);
    }

    // Bug: an index that cannot be read passes for one without the field, so a filter that opens without it lets the text out.
    [Fact]
    public async Task WhenTheIndexCannotBeRead_NothingIsSent_AndTheDocumentIsWritten()
    {
        var generator = Generator();
        var services = Box((access, context) => _ = context.Fields.Contains("License") ? access.Field("License", "free") : access.Everything())
            .AddSingleton<ILuceneSearchService>(new FakeLuceneSearch(null));

        var written = await Write(TestAccess.Embeddings(generator, services: services, filters: new RegisterAccessFilterAttribute(typeof(BoxedRule))));

        Assert.Empty(generator.Calls);
        Assert.Equal("Sharpening a gouge", written.Get("Title"));
    }

    // Bug: publishing as a signed-in user, or from a particular host, decides what is embedded; the request is taken away from the code that runs
    // after it; or a filter reading the visitor fails outside a web request, as on a rebuild, so that nothing is embedded at all.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheFilter_SeesABlankRequest_WhateverTriggersTheIndexing(bool inRequest)
    {
        var context = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([], "Admin")) };
        context.Request.Host = new HostString("shop.test");
        var accessor = new HttpContextAccessor { HttpContext = inRequest ? context : null };
        var generator = Generator();
        (bool? SignedIn, bool HasHost) seen = default;
        var services = Box((access, _) =>
        {
            seen = (accessor.HttpContext!.User.Identity?.IsAuthenticated ?? false, accessor.HttpContext.Request.Host.HasValue);
            access.Field("Region", "EU");
        }).AddSingleton<IHttpContextAccessor>(accessor);

        await Write(TestAccess.Embeddings(generator, services: services, filters: new RegisterAccessFilterAttribute(typeof(BoxedRule))));

        Assert.Equal((false, false), seen);
        Assert.Single(generator.Calls);
        Assert.Same(inRequest ? context : null, accessor.HttpContext);
    }

    // Bug: a site whose provider may have every text cannot embed the documents a rule hides, such as those dated ahead.
    [Fact]
    public async Task EmbedSecuredDocuments_EmbedsWhatARuleHidesToo()
    {
        var generator = Generator();

        await Write(TestAccess.Embeddings(generator, new SuiteSemanticOptions { EmbedSecuredDocuments = true }, filters: new RegisterAccessFilterAttribute(typeof(AmericanOnly))));

        Assert.Single(generator.Calls);
    }

    // Bug: a document that was not embedded is lost to visitors who may see it, throws while it is ranked by meaning, or pushes the embedded ones
    // out; also when no document of the index is embedded.
    [Theory]
    [InlineData("Region", "jug|stove")]
    [InlineData("Tenant", "stove")]
    public async Task ADocumentWithoutAnEmbedding_IsFoundByItsWords_NextToEmbeddedOnes(string field, string expected)
    {
        var writer = new SuiteDocumentWriter<GuideDocument>
        {
            Embeddings = TestAccess.Embeddings(new FakeEmbeddings(_ => [1, 0, 0]), services: Box((access, _) => access.Field(field, "EU")), filters: new RegisterAccessFilterAttribute(typeof(BoxedRule))),
        };
        var index = await HybridSearchTests.IndexAsync(writer, new[] { ("jug", "EU"), ("stove", "US"), ("hose", "US") }
            .Select(guide => (new GuideDocument { Title = guide.Item1, Region = guide.Item2 }, Item())));
        // The query means the same as every embedded title, so only those without an embedding need a word in common.
        var service = HybridSearchTests.Service(index, "LuceneSuite.Hybrid", new FakeEmbeddings(_ => [1, 0, 0]));

        var response = await service.SearchAsync(new SuiteSearchRequest { IndexName = HybridSearchTests.Index, Query = "stove", TrackAnalytics = false });

        Assert.Equal(expected, string.Join("|", response.Hits.Select(hit => hit.Fields["Title"][0]).Order(StringComparer.Ordinal)));
    }

    /// <summary>Writes the document the rules are about.</summary>
    private static Task<Document> Write(SuiteDocumentEmbeddings embeddings) => new SuiteDocumentWriter<GuideDocument> { Embeddings = embeddings, IncludeContentTypeFacet = true }.WriteAsync(
        new GuideDocument { Title = "Sharpening a gouge", Region = "EU", Tags = ["steel", "stone"], Published = Today }, Item(), TestAccess.For(IndexName));

    private static IIndexEventItemModel Item() => new IndexEventReusableItemModel(1, ItemGuid, "en", "Shop.Guide", "item", false, 1, 1);

    private static FakeEmbeddings Generator() => new(_ => [1f, 0f]);

    private static IServiceCollection Box(Action<SuiteAccessFilterBuilder, SuiteAccessContext> rule) => new ServiceCollection().AddSingleton(new RuleBox(rule));

    /// <summary>Hides the European guide.</summary>
    private sealed class AmericanOnly : ISuiteAccessFilter
    {
        /// <inheritdoc/>
        public void Build(SuiteAccessFilterBuilder access, SuiteAccessContext context) => access.Field("Region", "US");
    }

    /// <summary>A guide with every kind of field a rule can test.</summary>
    public sealed class GuideDocument : SuiteDocument
    {
        [SuiteTextField(Semantic = true)]
        public string? Title { get; init; }

        [SuiteKeywordField(Facet = true)]
        public string? Region { get; init; }

        [SuiteKeywordField]
        public string[] Tags { get; init; } = [];

        [SuiteKeywordField]
        public string? Tenant { get; init; }

        [SuiteNumberField]
        public DateTime? Published { get; init; }
    }
}
