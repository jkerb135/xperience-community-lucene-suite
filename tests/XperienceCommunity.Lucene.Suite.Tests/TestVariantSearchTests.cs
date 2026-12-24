using System.Reflection;
using System.Reflection.Emit;

using Kentico.Xperience.Lucene.Core;

using Lucene.Net.Analysis;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Ranking;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;

[assembly: XperienceCommunity.Lucene.Suite.Ranking.RegisterRankingMethod<XperienceCommunity.Lucene.Suite.Tests.TestVariantSearchTests.SummaryRanking>("Tests.Summary", "Summary only")]
[assembly: XperienceCommunity.Lucene.Suite.Ranking.RegisterRankingMethod<XperienceCommunity.Lucene.Suite.Tests.TestVariantSearchTests.ThrowingRanking>("Tests.Throwing", "Throwing")]

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class TestVariantSearchTests
{
    private const string Index = "variant-search";
    private static readonly Analyzer Analyzer = new StandardAnalyzer(LuceneVersion.LUCENE_48);
    private static readonly Guid Test = Guid.Parse("eeeeeeee-0000-0000-0000-000000000001");
    private static readonly Guid Machine = Guid.Parse("eeeeeeee-0000-0000-0000-000000000011");
    private static readonly Guid Grinder = Guid.Parse("eeeeeeee-0000-0000-0000-000000000012");
    private static readonly Guid Decaf = Guid.Parse("eeeeeeee-0000-0000-0000-000000000013");

    // Bug: the variant's settings are ignored, leak into the control's or the next search, or replace the index's settings it does not set.
    [Fact]
    public void VariantSettings_ChangeTheVariantsRanking_AndKeepEveryOtherSettingOfTheIndex()
    {
        var service = Service();

        Assert.Equal([Machine], Hits(service, "espresso", Control()));
        Assert.Equal([Grinder, Machine], Hits(service, "espresso", Variant("""{"settings":{"fieldWeights":{"Summary":5,"Title":1}}}""")));

        // Content is searched only through the index's own field weights, which a variant changing another setting keeps.
        Assert.Equal([Decaf], Hits(service, "decaf", Variant("""{"settings":{"synonymWeight":0.2}}""")));
        Assert.Equal([Machine], Hits(service, "espresso", null));
    }

    // Bug: the variant's ranking method is never called, gets the wrong search, or replaces the control's ranking too.
    [Fact]
    public void RegisteredRankingMethod_RanksTheVariantsSearch_AndTheControlKeepsTheStandardRanking()
    {
        var service = Service();

        var ranked = Run(service, "espresso", Variant("""{"rankingMethod":"tests.summary"}"""));

        Assert.Equal([Grinder], ranked.Hits.Select(hit => hit.ItemGuid!.Value));
        Assert.True(ranked.TestVariant!.Included);
        Assert.Equal([Machine], Hits(service, "espresso", Control()));
        Assert.Equal([Machine], Hits(service, "espresso", Variant("""{"rankingMethod":"LuceneSuite.Standard"}""")));
    }

    // Bug: a broken or removed ranking method fails the visitor's search, or its standard-ranked results are counted as the variant's,
    // or the warning writes the visitor's text to the log, in its message or in the method's exception (whose message quotes the text).
    [Theory]
    [InlineData("Tests.Throwing")]
    [InlineData("Acme.Removed")]
    public void FailingOrUnregisteredRankingMethod_SearchesWithTheStandardRanking_ExcludedAndWarnedWithoutTheText(string method)
    {
        var logger = new RecordingLogger<SuiteSearchService>();
        var service = Service(logger: logger);

        var response = Run(service, "espresso", Variant($$"""{"rankingMethod":"{{method}}"}"""));

        Assert.Equal([Machine], response.Hits.Select(hit => hit.ItemGuid!.Value));
        Assert.Equal((false, true), (response.TestVariant!.Included, response.TestRankingFailed));
        var warning = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning).Message;
        Assert.Contains(method, warning);
        Assert.Contains(nameof(InvalidOperationException), warning);
        Assert.DoesNotContain("espresso", warning);
        Assert.Empty(logger.Exceptions);
    }

    // Bug: the index's ranking method is ignored, is lost when a variant changes only settings, or wins over the variant's own method.
    [Fact]
    public void IndexRankingMethod_RanksEverySearchOfTheIndex_AndAVariantsMethodOverridesIt()
    {
        var service = Service(saved: new IndexSettingsValues(RankingMethod: "Tests.Summary"));

        Assert.Equal([Grinder], Hits(service, "espresso", null));
        Assert.Equal([Grinder], Hits(service, "espresso", Control()));
        Assert.Equal([Grinder], Hits(service, "espresso", Variant("""{"settings":{"synonymWeight":0.2}}""")));
        Assert.Equal([Machine], Hits(service, "espresso", Variant("""{"rankingMethod":"LuceneSuite.Standard"}""")));
    }

    // Bug: a removed index method fails the search, or excludes the test's visitors although every variant searched the same way.
    [Fact]
    public void UnregisteredIndexRankingMethod_SearchesWithTheStandardRanking_WarnedAndStillCounted()
    {
        var logger = new RecordingLogger<SuiteSearchService>();
        var service = Service(logger: logger, saved: new IndexSettingsValues(RankingMethod: "Acme.Removed"));

        var response = Run(service, "espresso", Variant("""{"settings":{"synonymWeight":0.2}}"""));

        Assert.Equal([Machine], response.Hits.Select(hit => hit.ItemGuid!.Value));
        Assert.Equal((true, false), (response.TestVariant!.Included, response.TestRankingFailed));
        Assert.Contains("Acme.Removed", Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning).Message);
    }

    // Bug: two methods share an identifier and one silently wins, or an abstract or empty registration fails only on a visitor's search.
    [Fact]
    public void RankingRegistry_ListsEveryRegistrationMistake_InOneException()
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("RankingRegistrations"), AssemblyBuilderAccess.Run);
        assembly.SetCustomAttribute(Registration<SummaryRanking>("Acme.Same"));
        assembly.SetCustomAttribute(Registration<ThrowingRanking>("acme.same"));
        assembly.SetCustomAttribute(Registration<RankingMethod>("Acme.Abstract"));
        assembly.SetCustomAttribute(Registration<SummaryRanking>(" "));

        var error = Assert.Throws<InvalidOperationException>(() => new RankingMethodRegistry([assembly])).Message;

        // Attributes come back in no set order, so either registration may be the one reported.
        Assert.Contains("Ranking method acme.same: registered for both", error, StringComparison.OrdinalIgnoreCase);
        Assert.Contains($"Ranking method Acme.Abstract: {typeof(RankingMethod).FullName} is abstract.", error);
        Assert.Contains($"Ranking method {typeof(SummaryRanking).FullName}: the identifier is empty.", error);
    }

    /// <summary>Scores only the query's words in the Summary field; public so a dynamic assembly may register it.</summary>
    public sealed class SummaryRanking : RankingMethod
    {
        public override Query Rank(RankingContext context, CancellationToken cancellationToken) =>
            new TermQuery(new Term("Summary", context.Query.ToLowerInvariant()));
    }

    /// <summary>Always fails, quoting the visitor's text as a query parser's error does.</summary>
    public sealed class ThrowingRanking : RankingMethod
    {
        public override Query Rank(RankingContext context, CancellationToken cancellationToken) =>
            throw new InvalidOperationException($"Cannot parse '{context.Query}': model offline");
    }

    /// <summary>A ranking method registration attribute for a dynamic assembly.</summary>
    private static CustomAttributeBuilder Registration<T>(string identifier)
        where T : RankingMethod =>
        new(typeof(RegisterRankingMethodAttribute<T>).GetConstructor([typeof(string), typeof(string)])!, [identifier, "Name"]);

    // Bug: a variant's rule changes reach the control (or the cached rules), a turned-off rule still fires, or a turned-on draft or unpublished
    // rule stays off.
    [Fact]
    public void VariantRules_TurnPublishedRulesOff_AndOtherRulesOn_ForTheVariantOnly()
    {
        var hideMachine = Guid.Parse("eeeeeeee-0000-0000-0000-000000000021");
        var pinDecaf = Guid.Parse("eeeeeeee-0000-0000-0000-000000000022");
        var expired = Guid.Parse("eeeeeeee-0000-0000-0000-000000000023");
        RuleDefinition[] rules =
        [
            Rule(1, Publication.Always, new RuleActions([], [Machine], [], null)) with { Guid = hideMachine },
            Rule(2, Publication.Draft, new RuleActions([new RulePin(Decaf, 1)], [], [], null)) with { Guid = pinDecaf },
            Rule(3, new Publication(DateTime.UtcNow.AddDays(-7), DateTime.UtcNow.AddDays(-1)), new RuleActions([new RulePin(Grinder, 2)], [], [], null)) with { Guid = expired },
        ];
        var service = Service(rules);

        Assert.Empty(Hits(service, "espresso", Control()));
        Assert.Equal([Machine], Hits(service, "espresso", Variant($$"""{"rulesOff":["{{hideMachine}}"]}""")));
        Assert.Equal([Decaf, Grinder], Hits(service, "espresso", Variant($$"""{"rulesOn":["{{pinDecaf}}","{{expired}}"]}""")));
        Assert.Empty(Hits(service, "espresso", Control()));
        Assert.Equal(Publication.Draft, rules[1].Publication);
    }

    /// <summary>A rule on the test index without conditions (fires on every search).</summary>
    private static RuleDefinition Rule(int id, Publication publication, RuleActions actions) =>
        new(id, Index, id, publication, [], actions);

    /// <summary>A visitor in the test's control.</summary>
    private static SuiteTestVariant Control() => new(Test, TestValidator.Control, Included: true);

    /// <summary>A visitor in variant b with the given changes JSON (valid).</summary>
    private static SuiteTestVariant Variant(string changes) =>
        new(Test, "b", Included: true) { Changes = TestVariantChanges.Parse(changes, "changes").Changes! };

    /// <summary>The hits of a search for <paramref name="query"/> as the given variant (or outside a test), best first.</summary>
    private static Guid[] Hits(SuiteSearchService service, string query, SuiteTestVariant? variant) =>
        [.. Run(service, query, variant).Hits.Select(hit => hit.ItemGuid!.Value)];

    /// <summary>Searches the test index as the given variant (or outside a test).</summary>
    private static SuiteSearchResponse Run(SuiteSearchService service, string query, SuiteTestVariant? variant)
    {
        var request = new SuiteSearchRequest { IndexName = Index, Query = query, TrackAnalytics = false };
        return service.SearchWithRules(request, variant, executor => executor.Search(request, Analyzer, BuildIndex()));
    }

    /// <summary>
    /// A search service over the appsettings settings (Title and Content searched) with the given saved values over them, the given rules and
    /// this assembly's ranking methods.
    /// </summary>
    private static SuiteSearchService Service(IReadOnlyList<RuleDefinition>? rules = null, ILogger<SuiteSearchService>? logger = null, IndexSettingsValues? saved = null)
    {
        var services = new ServiceCollection()
            .AddSingleton(new RankingMethodRegistry([typeof(TestVariantSearchTests).Assembly, typeof(RankingMethodRegistry).Assembly]))
            .BuildServiceProvider();
        var options = new SuiteSearchOptions();
        options.SearchFields[Index] = new() { ["Title"] = 1f, ["Content"] = 1f };
        var provider = new IndexSettingsProvider(null!, new SavedSettingsCache(options, saved), Options.Create(options), TimeProvider.System, NullLogger<IndexSettingsProvider>.Instance);
        return new(
            null!,
            null!,
            services,
            new DefaultSearchQueryFactory(Options.Create(options), provider),
            provider,
            new FixedRules(rules ?? []),
            FixedSynonyms.None,
            FixedStopwords.None,
            FixedSuggestionLists.None,
            new Microsoft.AspNetCore.Http.HttpContextAccessor(),
            TimeProvider.System,
            logger ?? NullLogger<SuiteSearchService>.Instance);
    }

    /// <summary>Three documents: "espresso" is in the machine's title and the grinder's summary; "decaf" only in the decaf's content.</summary>
    private static IndexSearcher BuildIndex()
    {
        var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, Analyzer)))
        {
            writer.AddDocument(Document(Machine, "espresso machine", "grinder", "x"));
            writer.AddDocument(Document(Grinder, "grinder", "espresso", "x"));
            writer.AddDocument(Document(Decaf, "tea", "tea", "decaf x"));
        }

        return new IndexSearcher(DirectoryReader.Open(directory));
    }

    /// <summary>A document with an item GUID and three text fields.</summary>
    private static Document Document(Guid guid, string title, string summary, string content) =>
    [
        new StringField(BaseDocumentProperties.ITEM_GUID, guid.ToString(), Field.Store.YES),
        new TextField("Title", title, Field.Store.YES),
        new TextField("Summary", summary, Field.Store.YES),
        new TextField("Content", content, Field.Store.YES),
    ];
}
