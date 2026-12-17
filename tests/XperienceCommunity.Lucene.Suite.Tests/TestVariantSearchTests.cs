using Kentico.Xperience.Lucene.Core;

using Lucene.Net.Analysis;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;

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

    /// <summary>A search service over the appsettings-only settings (Title and Content searched) and the given rules.</summary>
    private static SuiteSearchService Service(IReadOnlyList<RuleDefinition>? rules = null)
    {
        var options = new SuiteSearchOptions();
        options.SearchFields[Index] = new() { ["Title"] = 1f, ["Content"] = 1f };
        var provider = new IndexSettingsProvider(null!, new SavedSettingsCache(options), Options.Create(options), TimeProvider.System, NullLogger<IndexSettingsProvider>.Instance);
        return new(
            null!,
            null!,
            null!,
            new DefaultSearchQueryFactory(Options.Create(options), provider),
            provider,
            new FixedRules(rules ?? []),
            FixedSynonyms.None,
            FixedStopwords.None,
            FixedSuggestionLists.None,
            new Microsoft.AspNetCore.Http.HttpContextAccessor(),
            TimeProvider.System,
            NullLogger<SuiteSearchService>.Instance);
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
