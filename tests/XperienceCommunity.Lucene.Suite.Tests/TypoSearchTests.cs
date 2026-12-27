using Kentico.Xperience.Lucene.Core;

using Lucene.Net.Analysis;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Facet;
using Lucene.Net.Facet.Taxonomy.Directory;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;
using Lucene.Net.Util.Automaton;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class TypoSearchTests
{
    private const string Index = "typos-test";
    private static readonly Analyzer Analyzer = new StandardAnalyzer(LuceneVersion.LUCENE_48);
    private static readonly Guid Running = Guid.Parse("dddddddd-0000-0000-0000-000000000001");
    private static readonly Guid Runnig = Guid.Parse("dddddddd-0000-0000-0000-000000000002");
    private static readonly Guid Cheap = Guid.Parse("dddddddd-0000-0000-0000-000000000003");
    private static readonly Guid Budget = Guid.Parse("dddddddd-0000-0000-0000-000000000004");

    // "runnig" is indexed as typed (so it is an exact match and never corrected); "shoees" is in no document and is corrected to "shoes".
    // "runnig" and "shoes" are each in one document of equal length, so only the variant weight separates the two scores.
    [Fact]
    public void ExactMatch_RanksAboveADocumentFoundOnlyThroughACorrection_WhichIsAbsentWithTyposOff()
    {
        var on = Search(Request("runnig shoees"), Settings());
        var off = Search(Request("runnig shoees"), Settings(enabled: false));

        Assert.Equal(Runnig, on.Hits[0].ItemGuid);
        Assert.InRange(on.Hits.Single(hit => hit.ItemGuid == Running).Score / on.Hits[0].Score, 0.49f, 0.51f);
        Assert.Equal([new SuiteAppliedCorrection("shoees", "shoes")], on.AppliedCorrections);
        Assert.False(on.TypoToleranceFailed);
        Assert.Equal([Runnig], off.Hits.Select(hit => hit.ItemGuid!.Value));
        Assert.Empty(off.AppliedCorrections);
    }

    [Fact]
    public void DocumentMatchingTheTextAndTheCorrectedVariant_ScoresByTheBetterOne_NotTheSum()
    {
        var on = Search(Request("runnig shoees"), Settings());
        var off = Search(Request("runnig shoees"), Settings(enabled: false));

        // "runnig socks" matches "runnig" in both the text and the variant "runnig shoes"; a sum would raise its score.
        Assert.Equal(off.Hits.Single().Score, on.Hits.Single(hit => hit.ItemGuid == Runnig).Score, 5);
    }

    [Fact]
    public void SynonymsMatchTheTypedText_StopwordsGoNext_AndOnlyTheStopwordFreeTextGetsACorrectedVariant()
    {
        var factory = new RecordingFactory();
        var request = Request("buy cheap shoees");
        RuleDefinition[] rules = [new(1, Index, 1, Publication.Always, [new RuleQueryCondition(RuleAnchoring.Is, "buy cheap shoees", [], null)], new RuleActions([], [], [], null))];

        var response = Search(request, Settings(), factory, ["buy"], [new SynonymDefinition(3, Index, SynonymKind.OneWay, "cheap", ["budget"])], rules);

        Assert.Equal(["cheap shoees", "budget shoees", "cheap shoes"], factory.Texts);
        Assert.Equal([new SuiteAppliedCorrection("shoees", "shoes")], response.AppliedCorrections);
        Assert.Equal(["buy"], response.RemovedStopwords);
        Assert.Equal(new SuiteAppliedSynonym(3, "cheap", "budget"), Assert.Single(response.AppliedSynonyms));
        Assert.Equal([1], response.FiredRuleIds);
        Assert.Equal("buy cheap shoees", request.Query);
        Assert.Equal(Cheap, response.Hits[0].ItemGuid);
    }

    [Fact]
    public void AllStopwordText_IsSearchedUnchanged_AndStillCorrected()
    {
        var factory = new RecordingFactory();

        var response = Search(Request("buy cheep"), Settings(), factory, ["buy", "cheep"]);

        Assert.Equal(["buy cheep", "buy cheap"], factory.Texts);
        Assert.Empty(response.RemovedStopwords);
        Assert.Equal([new SuiteAppliedCorrection("cheep", "cheap")], response.AppliedCorrections);
        Assert.Contains(Cheap, response.Hits.Select(hit => hit.ItemGuid!.Value));
    }

    [Fact]
    public void ApplyTypoToleranceOff_SearchesWithoutAVariant_AndReadsNoDictionary()
    {
        var factory = new RecordingFactory();
        var reader = new CountingReader(BuildIndex());

        var response = Search(Request("runnig shoees") with { ApplyTypoTolerance = false }, Settings(), factory, searcher: new IndexSearcher(reader));

        Assert.Equal(["runnig shoees"], factory.Texts);
        Assert.Empty(response.AppliedCorrections);
        Assert.Equal([Runnig], response.Hits.Select(hit => hit.ItemGuid!.Value));
        Assert.Equal(0, reader.Intersections);
    }

    [Fact]
    public void IndexWithTyposOff_GetsNoVariant_AndBlankTextDoesNoCorrectionWork()
    {
        var factory = new RecordingFactory();
        var reader = new CountingReader(BuildIndex());

        var off = Search(Request("runnig shoees"), Settings(enabled: false), factory, searcher: new IndexSearcher(reader));
        var blank = Search(Request("   "), Settings(), factory, searcher: new IndexSearcher(reader));

        Assert.Equal(["runnig shoees"], factory.Texts);
        Assert.Empty(off.AppliedCorrections);
        Assert.Equal(4, blank.TotalHits);
        Assert.Empty(blank.AppliedCorrections);
        Assert.Equal(0, reader.Intersections);
    }

    [Fact]
    public void DictionaryFailure_SearchesTheOriginalText_SetsTheFlag_AndWarnsAtMostOnceAMinute()
    {
        var logger = new RecordingLogger<SuiteSearchService>();
        var searcher = new IndexSearcher(new CountingReader(BuildIndex(), fail: true));

        var service = Service(Settings(), logger: logger);

        var first = Run(service, Request("runnig shoees"), searcher);
        var second = Run(service, Request("runnig shoees"), searcher);

        Assert.True(first.TypoToleranceFailed);
        Assert.True(second.TypoToleranceFailed);
        Assert.Empty(first.AppliedCorrections);
        Assert.Equal([Runnig], first.Hits.Select(hit => hit.ItemGuid!.Value));
        Assert.False(first.RulesFailed || first.SynonymsFailed || first.StopwordsFailed);
        var warning = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("typo corrections", warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FailureWhileSearchingTheCorrectedVariant_RerunsPlain_AndClearsTheCorrections()
    {
        var factory = new RecordingFactory(failOn: "runnig shoes");

        var response = Search(Request("runnig shoees"), Settings(), factory);

        Assert.True(response.TypoToleranceFailed);
        Assert.Empty(response.AppliedCorrections);
        Assert.Equal(["runnig shoees", "runnig shoes", "runnig shoees"], factory.Texts);
        Assert.Equal([Runnig], response.Hits.Select(hit => hit.ItemGuid!.Value));
    }

    [Fact]
    public void TheDictionaryIsReadOncePerSearch_NotPerVariantOrPage()
    {
        var reader = new CountingReader(BuildIndex());
        SynonymDefinition[] synonyms = [new(5, Index, SynonymKind.OneWay, "runnig", ["jogging", "trail"])];

        var response = Search(Request("runnig shoees") with { Page = 2, PageSize = 1 }, Settings(), synonyms: synonyms, searcher: new IndexSearcher(reader));

        Assert.Equal(2, response.AppliedSynonyms.Count);
        Assert.Single(response.AppliedCorrections);

        // One misspelled word, one searched field, found within one edit: exactly one fuzzy lookup.
        Assert.Equal(1, reader.Intersections);
    }

    [Fact]
    public void FacetedSearch_IsCorrectedToo_AndTypoMatchesCountInTotalsAndFacets()
    {
        var config = new FacetsConfig();
        var directory = new RAMDirectory();
        var taxonomyDirectory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, Analyzer)))
        using (var taxonomyWriter = new DirectoryTaxonomyWriter(taxonomyDirectory))
        {
            foreach (var (guid, title, category) in new[] { (Running, "running shoes", "Shoes"), (Runnig, "runnig socks", "Socks") })
            {
                var document = Document(guid, title);
                document.Add(new FacetField("Category", category));
                writer.AddDocument(config.Build(taxonomyWriter, document));
            }
        }

        var searcher = new IndexSearcher(DirectoryReader.Open(directory));
        var drillSideways = new DrillSideways(searcher, config, new DirectoryTaxonomyReader(taxonomyDirectory));
        var request = Request("runnig shoees");

        var on = Service(Settings()).SearchWithRules(request, executor => executor.Search(request, Analyzer, searcher, drillSideways, config));
        var off = Service(Settings(enabled: false)).SearchWithRules(request, executor => executor.Search(request, Analyzer, searcher, drillSideways, config));

        Assert.Equal([new SuiteAppliedCorrection("shoees", "shoes")], on.AppliedCorrections);
        Assert.Equal((2, 1), (on.TotalHits, off.TotalHits));
        Assert.Equal(["Shoes", "Socks"], on.Facets.Single().Values.Select(value => value.Label).Order(StringComparer.Ordinal));
        Assert.Equal(["Socks"], off.Facets.Single().Values.Select(value => value.Label));
    }

    [Fact]
    public void ForcedOn_FindsTheMisspelledDocument_OnAnIndexWithTyposOff_OnlyInsideTheScopeAndOnlyForThatIndex()
    {
        var (provider, service) = SavedSettings();
        Assert.Equal([Runnig], Run(service, Request("runnig shoees")).Hits.Select(hit => hit.ItemGuid!.Value));

        using (IndexSettingsProvider.UseDraft(Index.ToUpperInvariant(), typoEnabled: true))
        {
            var forced = Run(service, Request("runnig shoees"));

            Assert.Equal([new SuiteAppliedCorrection("shoees", "shoes")], forced.AppliedCorrections);
            Assert.Contains(Running, forced.Hits.Select(hit => hit.ItemGuid!.Value));

            // Only the switch is forced: the lengths, weight and field weights stay as saved (here the appsettings defaults).
            SettingsAssert.Same(EffectiveIndexSettings.Defaults(SearchOptions(), Index) with { Typos = new TypoSettings(true, 4, 8, 0.5, 50) }, provider.GetOrDefaults(Index));
            SettingsAssert.Same(EffectiveIndexSettings.Defaults(SearchOptions(), "other-index"), provider.GetOrDefaults("other-index"));
        }

        var after = Run(service, Request("runnig shoees"));
        Assert.Empty(after.AppliedCorrections);
        Assert.False(provider.GetOrDefaults(Index).Typos.Enabled);
    }

    [Fact]
    public void ForcedOff_SearchesWithoutCorrections_AndNestedScopesRestoreTheEnclosingDraft()
    {
        var options = SearchOptions();
        options.Typos.Enabled = true;
        var (provider, service) = SavedSettings(options);

        using (IndexSettingsProvider.UseDraft(Index, [new("Title", 2f)], typoEnabled: false))
        {
            Assert.Empty(Run(service, Request("runnig shoees")).AppliedCorrections);

            using (IndexSettingsProvider.UseDraft(Index, typoEnabled: true))
            {
                Assert.NotEmpty(Run(service, Request("runnig shoees")).AppliedCorrections);
                Assert.Equal(EffectiveIndexSettings.Defaults(options, Index).FieldWeights, provider.GetOrDefaults(Index).FieldWeights);
            }

            // Back to the enclosing draft: its weights and its forced-off switch, together.
            Assert.False(provider.GetOrDefaults(Index).Typos.Enabled);
            Assert.Equal([new("Title", 2f)], provider.GetOrDefaults(Index).FieldWeights);
        }

        Assert.True(provider.GetOrDefaults(Index).Typos.Enabled);
        Assert.NotEmpty(Run(service, Request("runnig shoees")).AppliedCorrections);
    }

    [Fact]
    public void ForcedTypos_CombineWithDraftWeights_AndApplyToTheFallbackDefaults()
    {
        var (provider, service) = SavedSettings();
        var failing = new FailingIndexSettings(SearchOptions(), Microsoft.Extensions.Logging.Abstractions.NullLogger<IndexSettingsProvider>.Instance);

        using (IndexSettingsProvider.UseDraft(Index, [new("Title", 3f)], typoEnabled: true))
        {
            var forced = Run(service, Request("runnig shoees"));

            Assert.Single(forced.AppliedCorrections);
            foreach (var settings in new[] { provider.GetOrDefaults(Index), failing.GetOrDefaults(Index) })
            {
                Assert.Equal([new("Title", 3f)], settings.FieldWeights);
                Assert.True(settings.Typos.Enabled);
            }
        }
    }

    [Fact]
    public async Task ForcedTypos_AreNotSeenByAnotherFlow_RunningAtTheSameTime()
    {
        var (provider, _) = SavedSettings();
        using var draftActive = new ManualResetEventSlim();

        // Started before the scope, so it is a separate flow, as a concurrent request is.
        var other = Task.Run(() =>
        {
            draftActive.Wait(TimeSpan.FromSeconds(10));
            return provider.GetOrDefaults(Index).Typos.Enabled;
        });

        using (IndexSettingsProvider.UseDraft(Index, typoEnabled: true))
        {
            draftActive.Set();

            Assert.False(await other);
            Assert.True(provider.GetOrDefaults(Index).Typos.Enabled);
        }
    }

    /// <summary>A real settings provider over the appsettings-only cache (so drafts apply), and a search service reading it.</summary>
    private static (IndexSettingsProvider Provider, SuiteSearchService Service) SavedSettings(SuiteSearchOptions? options = null)
    {
        options ??= SearchOptions();
        var provider = new IndexSettingsProvider(null!, new SavedSettingsCache(options), Options.Create(options), TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<IndexSettingsProvider>.Instance);
        var service = new SuiteSearchService(
            null!,
            null!,
            null!,
            new DefaultSearchQueryFactory(Options.Create(options), provider),
            provider,
            new FixedRules([]),
            FixedSynonyms.None,
            FixedStopwords.None,
            FixedSuggestionLists.None,
            new Microsoft.AspNetCore.Http.HttpContextAccessor(),
            TimeProvider.System,
            new RecordingLogger<SuiteSearchService>());
        return (provider, service);
    }

    private static TypoSettings Settings(bool enabled = true) => new(enabled, 4, 8, 0.5, 50);

    private static SuiteSearchRequest Request(string? query) => new() { IndexName = Index, Query = query, TrackAnalytics = false };

    private static SuiteSearchResponse Search(
        SuiteSearchRequest request,
        TypoSettings typos,
        ISearchQueryFactory? factory = null,
        string[]? stopwords = null,
        SynonymDefinition[]? synonyms = null,
        RuleDefinition[]? rules = null,
        IndexSearcher? searcher = null) =>
        Run(Service(typos, factory, stopwords, synonyms, rules), request, searcher);

    private static SuiteSearchResponse Run(SuiteSearchService service, SuiteSearchRequest request, IndexSearcher? searcher = null)
    {
        var target = searcher ?? new IndexSearcher(BuildIndex());
        return service.SearchWithRules(request, executor => executor.Search(request, Analyzer, target));
    }

    private static SuiteSearchService Service(
        TypoSettings typos,
        ISearchQueryFactory? factory = null,
        string[]? stopwords = null,
        SynonymDefinition[]? synonyms = null,
        RuleDefinition[]? rules = null,
        ILogger<SuiteSearchService>? logger = null)
    {
        var options = SearchOptions();
        var settings = EffectiveIndexSettings.Defaults(options, Index) with { Typos = typos };
        return new SuiteSearchService(
            null!,
            null!,
            null!,
            factory ?? new DefaultSearchQueryFactory(Options.Create(options)),
            new FixedIndexSettings(options, settings),
            new FixedRules(rules ?? []),
            new FixedSynonyms(synonyms ?? []),
            new FixedStopwords(stopwords ?? []),
            FixedSuggestionLists.None,
            new Microsoft.AspNetCore.Http.HttpContextAccessor(),
            TimeProvider.System,
            logger ?? new RecordingLogger<SuiteSearchService>());
    }

    private static SuiteSearchOptions SearchOptions()
    {
        var options = new SuiteSearchOptions();
        options.SearchFields[Index] = new() { ["Title"] = 1f };
        return options;
    }

    private static DirectoryReader BuildIndex()
    {
        var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, Analyzer)))
        {
            writer.AddDocument(Document(Running, "running shoes"));
            writer.AddDocument(Document(Runnig, "runnig socks"));
            writer.AddDocument(Document(Cheap, "cheap trainers"));
            writer.AddDocument(Document(Budget, "budget boots"));
        }

        return DirectoryReader.Open(directory);
    }

    private static Document Document(Guid guid, string title) =>
    [
        new StringField(BaseDocumentProperties.ITEM_GUID, guid.ToString(), Field.Store.YES),
        new TextField("Title", title, Field.Store.YES),
    ];

    /// <summary>Builds the default query and records every text it is given; throws on a text equal to <paramref name="failOn"/>.</summary>
    private sealed class RecordingFactory(string? failOn = null) : ISearchQueryFactory
    {
        private readonly DefaultSearchQueryFactory inner = new(Options.Create(SearchOptions()));

        public List<string> Texts { get; } = [];

        public Query Create(string indexName, string queryText, Analyzer analyzer)
        {
            Texts.Add(queryText);
            if (queryText == failOn)
            {
                throw new InvalidOperationException("bad text");
            }

            return inner.Create(indexName, queryText, analyzer);
        }
    }

    /// <summary>
    /// The index's single segment, counting the automaton intersections of its term dictionaries (the fuzzy lookups; plain term queries
    /// seek instead) and optionally failing them.
    /// </summary>
    private sealed class CountingReader(DirectoryReader reader, bool fail = false) : FilterAtomicReader(reader.Leaves.Single().AtomicReader)
    {
        public int Intersections { get; private set; }

        private bool Fail { get; } = fail;

        public override Fields Fields => new CountingFields(base.Fields, this);

        private sealed class CountingFields(Fields fields, CountingReader owner) : FilterFields(fields)
        {
            public override Terms GetTerms(string field) => base.GetTerms(field) is { } terms ? new CountingTerms(terms, owner) : null!;
        }

        private sealed class CountingTerms(Terms terms, CountingReader owner) : FilterTerms(terms)
        {
            public override TermsEnum Intersect(CompiledAutomaton compiled, BytesRef startTerm)
            {
                owner.Intersections++;
                if (owner.Fail)
                {
                    throw new IOException("term dictionary unreadable");
                }

                return base.Intersect(compiled, startTerm);
            }
        }
    }
}
